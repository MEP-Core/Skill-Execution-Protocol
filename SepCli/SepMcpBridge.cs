using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitSep.Protocol;

namespace SepCli
{
    /// <summary>
    /// Thin 5-tool SEP (Skill-Execution Protocol) stdio JSON-RPC 2.0 bridge.
    /// Compatible with Antigravity, Claude Code, Claude Desktop, Cursor, and any MCP host.
    /// Tools: sep_instances, sep_exec, sep_docs, sep_api, sep_skills.
    /// </summary>
    public static class SepMcpBridge
    {
        private static int? _selectedPid;

        public static async Task RunStdioLoopAsync()
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);

            string line;
            while ((line = await Console.In.ReadLineAsync()) != null)
            {
                line = line.TrimStart('\uFEFF').Trim();
                if (string.IsNullOrWhiteSpace(line)) continue;
                JObject req = null;
                try
                {
                    req = JObject.Parse(line);
                    var id = req["id"];
                    string method = req["method"]?.ToString() ?? "";

                    // Notifications have no id -> no response
                    if (id == null || id.Type == JTokenType.Null)
                    {
                        continue;
                    }

                    JToken result = await HandleRpcMethodAsync(method, req["params"] as JObject ?? new JObject());
                    var resp = new JObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = id,
                        ["result"] = result
                    };
                    await Console.Out.WriteLineAsync(resp.ToString(Formatting.None));
                    await Console.Out.FlushAsync();
                }
                catch (Exception ex)
                {
                    var errResp = new JObject
                    {
                        ["jsonrpc"] = "2.0",
                        ["id"] = req?["id"],
                        ["error"] = new JObject
                        {
                            ["code"] = -32000,
                            ["message"] = ex.Message
                        }
                    };
                    await Console.Out.WriteLineAsync(errResp.ToString(Formatting.None));
                    await Console.Out.FlushAsync();
                }
            }
        }

        private static async Task<JToken> HandleRpcMethodAsync(string method, JObject p)
        {
            switch (method)
            {
                case "initialize":
                {
                    var activeSkillNames = SepSkillStore.ListSkills(includeDisabled: false).Select(s => s.Name).ToList();
                    return new JObject
                    {
                        ["protocolVersion"] = "2024-11-05",
                        ["capabilities"] = new JObject { ["tools"] = new JObject() },
                        ["serverInfo"] = new JObject
                        {
                            ["name"] = "revit-sep",
                            ["version"] = SepConstants.ProtocolVersion
                        },
                        ["instructions"] =
                            $"Connected to Autodesk Revit via SEP (Skill-Execution Protocol) v{SepConstants.ProtocolVersion}. " +
                            "MANDATORY FIRST STEP before calling sep_exec or sep_docs: call sep_skills(action='read', skillName='revit-sep') " +
                            "to load the protocol guide, SDK Sep.* helpers, and Revit API rules. " +
                            $"User-enabled domain skills: [{string.Join(", ", activeSkillNames)}]. Read any relevant domain skill via sep_skills(action='read', skillName='...')."
                    };
                }

                case "ping":
                    return new JObject();

                case "tools/list":
                    return new JObject { ["tools"] = BuildToolSchemas() };

                case "tools/call":
                {
                    string toolName = p["name"]?.ToString() ?? "";
                    var args = p["arguments"] as JObject ?? new JObject();
                    try
                    {
                        object toolRes = await CallToolAsync(toolName, args);
                        string text = toolRes is string s ? s : JsonConvert.SerializeObject(toolRes, Formatting.Indented);
                        return new JObject
                        {
                            ["content"] = new JArray
                            {
                                new JObject { ["type"] = "text", ["text"] = text }
                            },
                            ["isError"] = false
                        };
                    }
                    catch (Exception ex)
                    {
                        return new JObject
                        {
                            ["content"] = new JArray
                            {
                                new JObject { ["type"] = "text", ["text"] = $"SEP Error: {ex.Message}" }
                            },
                            ["isError"] = true
                        };
                    }
                }

                default:
                    throw new InvalidOperationException($"Unknown JSON-RPC method: {method}");
            }
        }

        private static async Task<object> CallToolAsync(string name, JObject args)
        {
            switch (name)
            {
                case "sep_instances":
                {
                    string action = (args["action"]?.ToString() ?? "list").ToLowerInvariant();
                    if (action == "list")
                    {
                        var enabled = SepSkillStore.ListSkills(includeDisabled: false).Select(s => s.Name).ToList();
                        return new
                        {
                            selectedPid = _selectedPid,
                            instances = SepTransport.DiscoverInstances(),
                            requiredSkill = "revit-sep",
                            enabledSkills = enabled,
                            onboardingHint = "Call sep_skills(action='read', skillName='revit-sep') if not loaded yet."
                        };
                    }

                    if (action == "select")
                    {
                        int pid = args["processId"]?.Value<int>() ?? throw new ArgumentException("processId is required for select.");
                        var inst = SepTransport.DiscoverInstances().FirstOrDefault(i => i.ProcessId == pid)
                                   ?? throw new InvalidOperationException($"Revit SEP instance PID {pid} not found.");
                        _selectedPid = inst.ProcessId;
                        return new { selectedPid = _selectedPid, instance = inst };
                    }

                    if (action == "launch")
                    {
                        string ver = args["version"]?.ToString() ?? throw new ArgumentException("version is required (e.g. '2023', '2025').");
                        int timeout = args["timeoutSeconds"]?.Value<int>() ?? 120;
                        var inst = await SepLauncher.LaunchAndWaitAsync(ver, timeout);
                        _selectedPid = inst.ProcessId;
                        return inst;
                    }

                    throw new ArgumentException($"Unsupported sep_instances action '{action}'.");
                }

                case "sep_exec":
                {
                    var inst = ResolveInstance(args["processId"]?.Value<int?>(), args["revitVersion"]?.ToString());
                    var execReq = new SepExecRequest
                    {
                        Code = args["code"]?.ToString(),
                        Summary = args["summary"]?.ToString(),
                        DryRun = args["dryRun"]?.Value<bool>() ?? false,
                        DocumentTitle = args["documentTitle"]?.ToString(),
                        TimeoutSeconds = args["timeoutSeconds"]?.Value<int>() ?? 120
                    };
                    var resp = await SepTransport.SendRequestAsync(
                        inst.PipeName,
                        new SepRequest { Method = "exec", Params = JObject.FromObject(execReq) },
                        execReq.TimeoutSeconds * 1000);
                    if (!resp.Success) throw new InvalidOperationException($"[{resp.Error?.Code}] {resp.Error?.Message}");
                    return resp.Result;
                }

                case "sep_docs":
                {
                    var inst = ResolveInstance(args["processId"]?.Value<int?>(), args["revitVersion"]?.ToString());
                    var docReq = args.ToObject<SepDocRequest>();
                    var resp = await SepTransport.SendRequestAsync(
                        inst.PipeName,
                        new SepRequest { Method = "docs", Params = JObject.FromObject(docReq) });
                    if (!resp.Success) throw new InvalidOperationException($"[{resp.Error?.Code}] {resp.Error?.Message}");
                    return resp.Result;
                }

                case "sep_api":
                {
                    var inst = ResolveInstance(args["processId"]?.Value<int?>(), args["revitVersion"]?.ToString());
                    var apiReq = new SepApiLookupRequest
                    {
                        Query = args["query"]?.ToString(),
                        MaxResults = args["maxResults"]?.Value<int>() ?? 30
                    };
                    var resp = await SepTransport.SendRequestAsync(
                        inst.PipeName,
                        new SepRequest { Method = "api_lookup", Params = JObject.FromObject(apiReq) },
                        30000);
                    if (!resp.Success) throw new InvalidOperationException($"[{resp.Error?.Code}] {resp.Error?.Message}");
                    return resp.Result;
                }

                case "sep_skills":
                {
                    string action = (args["action"]?.ToString() ?? "list").ToLowerInvariant();
                    if (action == "list") return SepSkillStore.ListSkills();
                    if (action == "read")
                    {
                        string skill = args["skillName"]?.ToString() ?? throw new ArgumentException("skillName is required.");
                        string rel = args["relativePath"]?.ToString();
                        return SepSkillStore.ReadSkillFile(skill, rel);
                    }
                    throw new ArgumentException($"Unsupported sep_skills action '{action}'.");
                }

                default:
                    throw new InvalidOperationException($"Unknown SEP tool: {name}");
            }
        }

        public static SepInstanceInfo ResolveInstance(int? pid, string version = null)
        {
            var instances = SepTransport.DiscoverInstances();
            if (instances.Count == 0)
                throw new InvalidOperationException("No running Revit instances with SEP addin found. Launch Revit or call sep_instances(action='launch').");

            int? targetPid = pid ?? _selectedPid;
            if (targetPid.HasValue)
            {
                var byPid = instances.FirstOrDefault(i => i.ProcessId == targetPid.Value);
                if (byPid != null) return byPid;
            }
            if (!string.IsNullOrWhiteSpace(version))
            {
                var byVer = instances.FirstOrDefault(i => i.RevitVersion == version);
                if (byVer != null) return byVer;
            }
            return instances.First();
        }

        private static JArray BuildToolSchemas()
        {
            return new JArray
            {
                ToolSchema("sep_instances", "List, select, or launch Revit instances running the SEP (Skill-Execution Protocol) runner.",
                    new JObject
                    {
                        ["action"] = new JObject { ["type"] = "string", ["enum"] = new JArray("list", "select", "launch"), ["description"] = "Action to perform." },
                        ["processId"] = new JObject { ["type"] = "integer", ["description"] = "PID for action='select'." },
                        ["version"] = new JObject { ["type"] = "string", ["description"] = "Revit year for action='launch' (e.g. '2021', '2023', '2025')." },
                        ["timeoutSeconds"] = new JObject { ["type"] = "integer", ["description"] = "Wait timeout for launch (default 120)." }
                    }, "action"),

                ToolSchema("sep_exec", "Execute C# code directly inside Revit via Roslyn with globals Doc, UiDoc, UiApp, App, and built-in SDK helpers Sep.* (MM, ToMM, Log, GetLinks, RayCastLinks, Capture3DPreview, ParseDwg, InspectApi). Automatically captures Revit Failures and supports dryRun rollback.",
                    new JObject
                    {
                        ["code"] = new JObject { ["type"] = "string", ["description"] = "C# script body (no top-level using/class needed; return a value or use Sep.Log)." },
                        ["summary"] = new JObject { ["type"] = "string", ["description"] = "Brief human-readable description in user's language (3-8 words) shown in the Revit SEP Activity Panel." },
                        ["dryRun"] = new JObject { ["type"] = "boolean", ["description"] = "If true, wraps execution in a TransactionGroup and rolls back all changes automatically." },
                        ["documentTitle"] = new JObject { ["type"] = "string", ["description"] = "Optional non-active open document title." },
                        ["processId"] = new JObject { ["type"] = "integer", ["description"] = "Optional Revit PID." },
                        ["timeoutSeconds"] = new JObject { ["type"] = "integer", ["description"] = "Execution timeout in seconds (default 120)." }
                    }, "code"),

                ToolSchema("sep_docs", "Manage Revit documents (works even on the Revit Home screen): list, open, new_project, new_family, save, save_as, close.",
                    new JObject
                    {
                        ["action"] = new JObject { ["type"] = "string", ["enum"] = new JArray("list", "open", "new_project", "new_family", "save", "save_as", "close") },
                        ["filePath"] = new JObject { ["type"] = "string" },
                        ["documentTitle"] = new JObject { ["type"] = "string" },
                        ["templatePath"] = new JObject { ["type"] = "string" },
                        ["activate"] = new JObject { ["type"] = "boolean" },
                        ["save"] = new JObject { ["type"] = "boolean" },
                        ["processId"] = new JObject { ["type"] = "integer" }
                    }, "action"),

                ToolSchema("sep_api", "Fast live reflection lookup against the loaded RevitAPI.dll & RevitAPIUI.dll of the running Revit release (e.g. 'FamilyItemFactory.NewBlend', 'BuiltInParameter.EXTRUSION').",
                    new JObject
                    {
                        ["query"] = new JObject { ["type"] = "string", ["description"] = "Type name or Type.Member substring." },
                        ["maxResults"] = new JObject { ["type"] = "integer" },
                        ["processId"] = new JObject { ["type"] = "integer" }
                    }, "query"),

                ToolSchema("sep_skills", "Discover and read domain Markdown skills (SKILL.md and references/*.md) for Skill-Execution Protocol workflows.",
                    new JObject
                    {
                        ["action"] = new JObject { ["type"] = "string", ["enum"] = new JArray("list", "read") },
                        ["skillName"] = new JObject { ["type"] = "string", ["description"] = "Skill folder name for action='read'." },
                        ["relativePath"] = new JObject { ["type"] = "string", ["description"] = "Optional relative file inside skill (default 'SKILL.md')." }
                    }, "action")
            };
        }

        private static JObject ToolSchema(string name, string desc, JObject props, params string[] required)
        {
            return new JObject
            {
                ["name"] = name,
                ["description"] = desc,
                ["inputSchema"] = new JObject
                {
                    ["type"] = "object",
                    ["properties"] = props,
                    ["required"] = new JArray(required)
                }
            };
        }
    }

    public static class SepLauncher
    {
        public static async Task<SepInstanceInfo> LaunchAndWaitAsync(string version, int timeoutSeconds = 300)
        {
            var list = await SepProcessMonitor.LaunchOrWaitAsync(new[] { version }, timeoutSeconds, launchMissing: true);
            return list.First();
        }
    }
}

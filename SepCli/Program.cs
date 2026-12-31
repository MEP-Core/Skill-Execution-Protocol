using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitSep.Protocol;

namespace SepCli
{
    public static class Program
    {
        public static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);

            if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
            {
                PrintHelp();
                return 0;
            }

            string cmd = args[0].ToLowerInvariant();
            try
            {
                switch (cmd)
                {
                    case "mcp":
                        await SepMcpBridge.RunStdioLoopAsync();
                        return 0;

                    case "connect":
                    {
                        var instances = SepTransport.DiscoverInstances();
                        var dialogs = SepProcessMonitor.InspectRunningRevits();
                        var enabledSkills = SepSkillStore.ListSkills(includeDisabled: false);
                        string protocolSkillText = null;
                        try { protocolSkillText = SepSkillStore.ReadSkillFile("revit-sep"); } catch { }

                        var payload = new
                        {
                            protocol = SepConstants.ProtocolName,
                            version = SepConstants.ProtocolVersion,
                            revitInstances = instances,
                            revitProcesses = dialogs,
                            enabledSkills = enabledSkills.Select(s => new
                            {
                                s.Name,
                                s.DisplayTitle,
                                s.Version,
                                s.Description,
                                s.ReferenceFiles
                            }).ToList(),
                            protocolSkill = protocolSkillText,
                            nextStep = "Follow protocolSkill above. Before specialized tasks (MEP/AR/families/Teslabim), load the matching skill via: sep skills read <skillName>"
                        };
                        Console.WriteLine(JsonConvert.SerializeObject(payload, Formatting.Indented));
                        return 0;
                    }

                    case "setup-agent":
                    {
                        var cfg = SepConfig.Load();
                        bool offline = HasFlag(args, "--offline");
                        var res = await SepSkillManager.ApplySelectionAsync(
                            cfg,
                            downloadFromGitHub: !offline,
                            onProgress: msg => { Console.Error.WriteLine($"[SEP] {msg}"); Console.Error.Flush(); });
                        Console.WriteLine(JsonConvert.SerializeObject(res, Formatting.Indented));
                        return res.Errors.Count == 0 ? 0 : 1;
                    }

                    case "instances":
                    {
                        var list = SepTransport.DiscoverInstances();
                        var enabledNames = SepSkillStore.ListSkills(includeDisabled: false).Select(s => s.Name).ToList();
                        Console.Error.WriteLine($"[SEP] AI Onboarding: run 'sep connect' (or 'sep skills read revit-sep') before Revit API scripts. Active skills: {string.Join(", ", enabledNames)}");
                        Console.WriteLine(JsonConvert.SerializeObject(list, Formatting.Indented));
                        return 0;
                    }

                    case "launch":
                    {
                        if (args.Length < 2) throw new ArgumentException("Usage: sep launch <2021|2022|2023|2024|2025[,...]> [--timeout 600] [--no-wait] [--keep-alive]");
                        int timeout = GetIntFlag(args, "--timeout") ?? 600;
                        bool keepAlive = HasFlag(args, "--keep-alive");
                        var versionsArg = args[1].Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                        if (HasFlag(args, "--no-wait"))
                        {
                            var started = new System.Collections.Generic.List<object>();
                            var running = SepProcessMonitor.InspectRunningRevits();
                            foreach (var v in versionsArg)
                            {
                                string yr = new string(v.Where(char.IsDigit).ToArray());
                                var ex = running.FirstOrDefault(r => r.RevitVersion == yr);
                                if (ex != null)
                                {
                                    started.Add(new { revitVersion = yr, processId = ex.ProcessId, status = "already_running" });
                                    continue;
                                }
                                string exe = SepProcessMonitor.FindRevitExe(yr) ?? throw new FileNotFoundException($"Revit {yr} executable not found.");
                                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = exe, UseShellExecute = true });
                                started.Add(new { revitVersion = yr, processId = p?.Id, status = "launched" });
                            }
                            Console.WriteLine(JsonConvert.SerializeObject(started, Formatting.Indented));
                            return 0;
                        }
                        var list = await SepProcessMonitor.LaunchOrWaitAsync(versionsArg, timeout, launchMissing: true);
                        object output = list.Count == 1 ? (object)list[0] : list;
                        Console.WriteLine(JsonConvert.SerializeObject(output, Formatting.Indented));
                        Console.Out.Flush();
                        if (keepAlive)
                        {
                            var pids = list.Select(i => i.ProcessId).Distinct().ToList();
                            Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} [KEEP_ALIVE] Holding Revit session open for PIDs: {string.Join(", ", pids)}");
                            Console.Error.Flush();
                            while (pids.Any(pid => { try { var pr = System.Diagnostics.Process.GetProcessById(pid); return !pr.HasExited; } catch { return false; } }))
                            {
                                await Task.Delay(2000);
                            }
                        }
                        return 0;
                    }

                    case "wait":
                    {
                        if (args.Length < 2) throw new ArgumentException("Usage: sep wait <2021|2022|2023|2024|2025[,...]> [--timeout 600]");
                        int timeout = GetIntFlag(args, "--timeout") ?? 600;
                        var versionsArg = args[1].Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                        var list = await SepProcessMonitor.LaunchOrWaitAsync(versionsArg, timeout, launchMissing: false);
                        Console.WriteLine(JsonConvert.SerializeObject(list, Formatting.Indented));
                        return 0;
                    }

                    case "dialogs":
                    {
                        var list = SepProcessMonitor.InspectRunningRevits();
                        Console.WriteLine(JsonConvert.SerializeObject(list, Formatting.Indented));
                        return 0;
                    }

                    case "exec":
                    {
                        int? pid = GetIntFlag(args, "--pid");
                        string ver = GetStrFlag(args, "--version");
                        bool dryRun = HasFlag(args, "--dry-run");
                        string summary = GetStrFlag(args, "--summary");
                        string docTitle = GetStrFlag(args, "--doc");
                        int timeout = GetIntFlag(args, "--timeout") ?? 120;

                        string code = GetStrFlag(args, "--code");
                        string file = GetStrFlag(args, "--file");
                        if (!string.IsNullOrEmpty(file)) code = File.ReadAllText(file, Encoding.UTF8);
                        else if (HasFlag(args, "--stdin")) code = await Console.In.ReadToEndAsync();

                        if (string.IsNullOrWhiteSpace(code))
                            throw new ArgumentException("Provide --code \"...\", --file <path.cs>, or --stdin.");

                        var inst = SepMcpBridge.ResolveInstance(pid, ver);
                        var req = new SepRequest
                        {
                            Method = "exec",
                            Params = JObject.FromObject(new SepExecRequest
                            {
                                Code = code,
                                Summary = summary,
                                DryRun = dryRun,
                                DocumentTitle = docTitle,
                                TimeoutSeconds = timeout
                            })
                        };
                        var resp = await SepTransport.SendRequestAsync(inst.PipeName, req, timeout * 1000);
                        Console.WriteLine(JsonConvert.SerializeObject(resp, Formatting.Indented));
                        return resp.Success ? 0 : 1;
                    }

                    case "docs":
                    {
                        if (args.Length < 2) throw new ArgumentException("Usage: sep docs <list|open|new_project|new_family|save|save_as|close> [--pid N] [--path ...] [--title ...]");
                        var inst = SepMcpBridge.ResolveInstance(GetIntFlag(args, "--pid"), GetStrFlag(args, "--version"));
                        var docReq = new SepDocRequest
                        {
                            Action = args[1],
                            FilePath = GetStrFlag(args, "--path"),
                            DocumentTitle = GetStrFlag(args, "--title"),
                            TemplatePath = GetStrFlag(args, "--template"),
                            Activate = !HasFlag(args, "--no-activate"),
                            Save = HasFlag(args, "--save")
                        };
                        var resp = await SepTransport.SendRequestAsync(inst.PipeName, new SepRequest { Method = "docs", Params = JObject.FromObject(docReq) });
                        Console.WriteLine(JsonConvert.SerializeObject(resp, Formatting.Indented));
                        return resp.Success ? 0 : 1;
                    }

                    case "api":
                    {
                        if (args.Length < 2) throw new ArgumentException("Usage: sep api <query> [--pid N] [--max 30]");
                        var inst = SepMcpBridge.ResolveInstance(GetIntFlag(args, "--pid"), GetStrFlag(args, "--version"));
                        var apiReq = new SepApiLookupRequest
                        {
                            Query = args[1],
                            MaxResults = GetIntFlag(args, "--max") ?? 30
                        };
                        var resp = await SepTransport.SendRequestAsync(inst.PipeName, new SepRequest { Method = "api_lookup", Params = JObject.FromObject(apiReq) }, 30000);
                        Console.WriteLine(JsonConvert.SerializeObject(resp, Formatting.Indented));
                        return resp.Success ? 0 : 1;
                    }

                    case "integration":
                    {
                        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "status";
                        var cfg = SepConfig.Load();
                        string revitYr = GetStrFlag(args, "--revit");

                        if (sub == "on" || sub == "enable")
                        {
                            if (!string.IsNullOrWhiteSpace(revitYr))
                                cfg.DisabledRevitVersions.RemoveAll(v => string.Equals(v, revitYr, StringComparison.OrdinalIgnoreCase));
                            else
                                cfg.RevitIntegrationEnabled = true;
                            cfg.Save();
                            await SepSkillManager.ApplySelectionAsync(cfg, downloadFromGitHub: false);
                            SepMcpManager.SyncMcpPolicyRules(cfg);
                        }
                        else if (sub == "off" || sub == "disable")
                        {
                            if (!string.IsNullOrWhiteSpace(revitYr))
                            {
                                if (!cfg.DisabledRevitVersions.Any(v => string.Equals(v, revitYr, StringComparison.OrdinalIgnoreCase)))
                                    cfg.DisabledRevitVersions.Add(revitYr);
                            }
                            else
                            {
                                cfg.RevitIntegrationEnabled = false;
                            }
                            cfg.Save();
                            await SepSkillManager.ApplySelectionAsync(cfg, downloadFromGitHub: false);
                            SepMcpManager.ApplyMcpConfigs(cfg, new System.Collections.Generic.HashSet<string>());
                        }

                        var payload = new
                        {
                            revitIntegrationEnabled = cfg.RevitIntegrationEnabled,
                            disabledRevitVersions = cfg.DisabledRevitVersions,
                            revitVersions = SepMcpManager.DetectRevitVersions(cfg),
                            thirdPartyAddins = SepMcpManager.DetectThirdPartyMcpAddins()
                        };
                        Console.WriteLine(JsonConvert.SerializeObject(payload, Formatting.Indented));
                        return 0;
                    }

                    case "mcp-config":
                    {
                        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "list";
                        var cfg = SepConfig.Load();
                        var servers = SepMcpManager.DiscoverAndMergeServers(cfg);
                        cfg.McpServers = servers;

                        if (sub == "enable" && args.Length >= 3)
                        {
                            var srv = servers.FirstOrDefault(s => string.Equals(s.Id, args[2], StringComparison.OrdinalIgnoreCase))
                                      ?? throw new ArgumentException($"MCP server '{args[2]}' not found.");
                            srv.Enabled = true;
                            var toggled = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { srv.Id };
                            var res = SepMcpManager.ApplyMcpConfigs(cfg, toggled);
                            Console.WriteLine(JsonConvert.SerializeObject(res, Formatting.Indented));
                            return res.Errors.Count == 0 ? 0 : 1;
                        }
                        if (sub == "disable" && args.Length >= 3)
                        {
                            var srv = servers.FirstOrDefault(s => string.Equals(s.Id, args[2], StringComparison.OrdinalIgnoreCase))
                                      ?? throw new ArgumentException($"MCP server '{args[2]}' not found.");
                            srv.Enabled = false;
                            var toggled = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase) { srv.Id };
                            var res = SepMcpManager.ApplyMcpConfigs(cfg, toggled);
                            Console.WriteLine(JsonConvert.SerializeObject(res, Formatting.Indented));
                            return res.Errors.Count == 0 ? 0 : 1;
                        }
                        if (sub == "sync")
                        {
                            var res = SepMcpManager.ApplyMcpConfigs(cfg, new System.Collections.Generic.HashSet<string>());
                            Console.WriteLine(JsonConvert.SerializeObject(res, Formatting.Indented));
                            return res.Errors.Count == 0 ? 0 : 1;
                        }

                        Console.WriteLine(JsonConvert.SerializeObject(new
                        {
                            servers,
                            clients = SepMcpManager.DetectMcpClientTargets(cfg)
                        }, Formatting.Indented));
                        return 0;
                    }

                    case "skills":
                    {
                        string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "list";
                        if (sub == "list")
                        {
                            bool all = HasFlag(args, "--all");
                            Console.WriteLine(JsonConvert.SerializeObject(SepSkillStore.ListSkills(includeDisabled: all), Formatting.Indented));
                            return 0;
                        }
                        if (sub == "read" && args.Length >= 3)
                        {
                            string rel = args.Length >= 4 ? args[3] : null;
                            Console.WriteLine(SepSkillStore.ReadSkillFile(args[2], rel));
                            return 0;
                        }
                        if (sub == "update")
                        {
                            var cfg = SepConfig.Load();
                            await SepSkillManager.RefreshRemoteCatalogAsync(cfg);
                            var upds = await SepSkillManager.CheckSkillUpdatesAsync(cfg);
                            if (upds.Count == 0)
                            {
                                Console.WriteLine(JsonConvert.SerializeObject(new { updated = 0, message = "All GitHub-linked skills are up to date." }, Formatting.Indented));
                                return 0;
                            }
                            var res = await SepSkillManager.UpdateOutdatedSkillsAsync(upds, cfg, msg => { Console.Error.WriteLine($"[SEP] {msg}"); Console.Error.Flush(); });
                            Console.WriteLine(JsonConvert.SerializeObject(new { updated = res.DownloadedSkills, deployedAgents = res.DeployedAgents, errors = res.Errors }, Formatting.Indented));
                            return res.Errors.Count == 0 ? 0 : 1;
                        }
                        throw new ArgumentException("Usage: sep skills list [--all] | sep skills read <skillName> [relativePath] | sep skills update");
                    }

                    default:
                        Console.Error.WriteLine($"Unknown command '{cmd}'. Run 'sep --help'.");
                        return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(JsonConvert.SerializeObject(new { success = false, error = ex.Message }, Formatting.Indented));
                return 1;
            }
        }

        private static bool HasFlag(string[] args, string flag)
            => args.Any(a => string.Equals(a, flag, StringComparison.OrdinalIgnoreCase));

        private static string GetStrFlag(string[] args, string flag)
        {
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            return null;
        }

        private static int? GetIntFlag(string[] args, string flag)
        {
            string s = GetStrFlag(args, flag);
            return int.TryParse(s, out int v) ? v : (int?)null;
        }

        private static void PrintHelp()
        {
            Console.WriteLine($@"SEP (Skill-Execution Protocol) CLI & Thin Bridge v{SepConstants.ProtocolVersion}
AI AGENTS: Run 'sep connect' first to load protocol skill instructions, active Revit instances, and enabled domain skills!

Commands:
  sep connect                                           Self-onboarding handshake: instances + protocol skill + active skills
  sep setup-agent                                       Deploy enabled skills to all detected local AI agents
  sep instances                                         List running Revit instances with SEP addin
  sep dialogs                                           Inspect running Revit processes and blocking startup dialogs
  sep launch <2021|2022|2023|2024|2025[,...]> [--timeout N]  Launch 1+ Revit versions and wait (monitors sequential dialogs)
  sep wait <2021|2022|2023|2024|2025[,...]> [--timeout N]    Wait for running Revit version(s) to clear dialogs and connect SEP
  sep exec --code ""..."" [--pid N] [--dry-run]      Execute C# code in Revit via Roslyn
  sep exec --file script.cs [--pid N] [--dry-run]  Execute C# script file in Revit
  sep docs <list|open|new_project|new_family|save|close> [--pid N] [--path ...]
  sep api <Type.Member> [--pid N] [--max 30]       Live reflection lookup in loaded RevitAPI.dll
  sep skills list [--all] | read <name> | update   Discover, read, or auto-update GitHub-linked skills
  sep integration [status|on|off] [--revit YYYY]   Enable or disable SEP integration in Revit (global or per-version)
  sep mcp-config [list|enable <id>|disable <id>|sync]  Manage multiple MCP servers across detected AI clients
  sep mcp                                          Start thin 5-tool stdio MCP bridge for external AI clients");
        }
    }
}

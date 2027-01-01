using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitSep.Protocol
{
    public class SepRevitVersionStatus
    {
        [JsonProperty("year")] public string Year { get; set; }
        [JsonProperty("isInstalled")] public bool IsInstalled { get; set; }
        [JsonProperty("hasSepAddin")] public bool HasSepAddin { get; set; }
        [JsonProperty("isSelected")] public bool IsSelected { get; set; }
        [JsonProperty("isSepEnabled")] public bool IsSepEnabled { get; set; }
        [JsonProperty("isRunning")] public bool IsRunning { get; set; }
    }

    public class SepThirdPartyAddinInfo
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("displayName")] public string DisplayName { get; set; }
        [JsonProperty("vendorDescription")] public string VendorDescription { get; set; }
        [JsonProperty("assemblyPath")] public string AssemblyPath { get; set; }
        [JsonProperty("baseFileName")] public string BaseFileName { get; set; } // e.g. "RevitMCP.addin"
        [JsonProperty("years")] public List<string> Years { get; set; } = new List<string>();
        [JsonProperty("isEnabled")] public bool IsEnabled { get; set; }
        [JsonProperty("isUserWritable")] public bool IsUserWritable { get; set; }
    }

    public class SepMcpClientTarget
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("configPath")] public string ConfigPath { get; set; }
        [JsonProperty("format")] public string Format { get; set; } = "json"; // "json" | "toml"
        [JsonProperty("rootKey")] public string RootKey { get; set; } = "mcpServers"; // "mcpServers" or "servers" (VS Code)
        [JsonProperty("isEnabled")] public bool IsEnabled { get; set; } = true;
    }

    public class SepMcpApplyResult
    {
        [JsonProperty("enabledServers")] public List<string> EnabledServers { get; set; } = new List<string>();
        [JsonProperty("updatedClients")] public List<string> UpdatedClients { get; set; } = new List<string>();
        [JsonProperty("toggledAddins")] public List<string> ToggledAddins { get; set; } = new List<string>();
        [JsonProperty("policyFilesUpdated")] public List<string> PolicyFilesUpdated { get; set; } = new List<string>();
        [JsonProperty("warnings")] public List<string> Warnings { get; set; } = new List<string>();
        [JsonProperty("errors")] public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>
    /// Manages:
    /// 1. Revit SEP integration state (global & per-version 2021-2025, zero-UAC via config.json)
    /// 2. Universal XML discovery of ANY installed third-party MCP addin in Revit (*.addin / *.addin.disabled)
    /// 3. Flexible multi-MCP server registry (auto-detected local Revit MCPs, auto-imported from all AI clients,
    ///    and custom user servers) with atomic backup-safe sync across all detected AI clients.
    /// </summary>
    public static class SepMcpManager
    {
        public static readonly string[] SupportedRevitYears = new[] { "2021", "2022", "2023", "2024", "2025" };
        private static readonly string[] AllRevitScanYears = new[] { "2019", "2020", "2021", "2022", "2023", "2024", "2025", "2026", "2027" };

        // ─────────────────────────────────────────────────────────────────────
        // 1. Revit Integration Status & Universal XML MCP Addin Scanner
        // ─────────────────────────────────────────────────────────────────────

        public static List<SepRevitVersionStatus> DetectRevitVersions(SepConfig cfg = null)
        {
            cfg = cfg ?? SepConfig.Load();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            HashSet<string> runningYears = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var inst in SepTransport.DiscoverInstances())
                {
                    if (!string.IsNullOrWhiteSpace(inst.RevitVersion))
                        runningYears.Add(inst.RevitVersion);
                }
            }
            catch { }

            var list = new List<SepRevitVersionStatus>();
            foreach (string yr in SupportedRevitYears)
            {
                bool hasExe = File.Exists(Path.Combine(progFiles, "Autodesk", $"Revit {yr}", "Revit.exe"));
                bool hasSep = File.Exists(Path.Combine(progData, "Autodesk", "Revit", "Addins", yr, "RevitSep.addin"))
                           || File.Exists(Path.Combine(appData, "Autodesk", "Revit", "Addins", yr, "RevitSep.addin"));

                list.Add(new SepRevitVersionStatus
                {
                    Year = yr,
                    IsInstalled = hasExe,
                    HasSepAddin = hasSep,
                    IsSelected = cfg.IsVersionSelected(yr),
                    IsSepEnabled = cfg.IsRevitVersionEnabled(yr),
                    IsRunning = runningYears.Contains(yr)
                });
            }
            return list;
        }

        /// <summary>
        /// Universal XML scanner: inspects ALL *.addin and *.addin.disabled files in
        /// %AppData%\Autodesk\Revit\Addins\<Year> (user-writable, zero-UAC) and
        /// C:\ProgramData\Autodesk\Revit\Addins\<Year> (machine-wide).
        /// Any addin (other than RevitSep.addin) whose filename or XML <Name>/<VendorDescription>/<FullClassName>
        /// contains "MCP" is automatically discovered and grouped across Revit versions.
        /// </summary>
        public static List<SepThirdPartyAddinInfo> DetectThirdPartyMcpAddins()
        {
            var byBaseFile = new Dictionary<string, SepThirdPartyAddinInfo>(StringComparer.OrdinalIgnoreCase);
            var enabledCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

            void ScanRoot(string rootBase, bool isUserWritable)
            {
                if (string.IsNullOrWhiteSpace(rootBase)) return;
                foreach (string yr in AllRevitScanYears)
                {
                    string dir = Path.Combine(rootBase, "Autodesk", "Revit", "Addins", yr);
                    if (!Directory.Exists(dir)) continue;

                    IEnumerable<string> files;
                    try { files = Directory.EnumerateFiles(dir, "*.addin*"); }
                    catch { continue; }

                    foreach (string file in files)
                    {
                        string fileName = Path.GetFileName(file);
                        bool isActive = fileName.EndsWith(".addin", StringComparison.OrdinalIgnoreCase);
                        bool isDisabled = fileName.EndsWith(".addin.disabled", StringComparison.OrdinalIgnoreCase);
                        if (!isActive && !isDisabled) continue;

                        string baseFile = isDisabled
                            ? fileName.Substring(0, fileName.Length - ".disabled".Length)
                            : fileName;

                        // Never list our own SEP addin as a third-party MCP
                        if (string.Equals(baseFile, "RevitSep.addin", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var parsed = TryParseAddinXml(file);
                        if (!IsMcpAddin(baseFile, parsed.Name, parsed.VendorDescription, parsed.FullClassName))
                            continue;

                        if (!byBaseFile.TryGetValue(baseFile, out var info))
                        {
                            string id = Path.GetFileNameWithoutExtension(baseFile);
                            string display = !string.IsNullOrWhiteSpace(parsed.Name) ? parsed.Name.Trim() : id;
                            info = new SepThirdPartyAddinInfo
                            {
                                Id = id,
                                DisplayName = display,
                                VendorDescription = parsed.VendorDescription,
                                AssemblyPath = parsed.AssemblyPath,
                                BaseFileName = baseFile,
                                IsUserWritable = isUserWritable
                            };
                            byBaseFile[baseFile] = info;
                            enabledCounts[baseFile] = 0;
                        }

                        if (!info.Years.Contains(yr))
                            info.Years.Add(yr);
                        if (isUserWritable)
                            info.IsUserWritable = true;
                        if (isActive)
                            enabledCounts[baseFile]++;
                    }
                }
            }

            ScanRoot(appData, isUserWritable: true);
            ScanRoot(progData, isUserWritable: false);

            var result = new List<SepThirdPartyAddinInfo>();
            foreach (var kv in byBaseFile)
            {
                kv.Value.Years = kv.Value.Years.OrderBy(y => y).ToList();
                kv.Value.IsEnabled = enabledCounts[kv.Key] > 0;
                result.Add(kv.Value);
            }
            return result.OrderBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static bool IsMcpAddin(string baseFileName, string name, string vendorDesc, string fullClass)
        {
            static bool HasMcp(string s) => !string.IsNullOrWhiteSpace(s) && s.IndexOf("mcp", StringComparison.OrdinalIgnoreCase) >= 0;
            return HasMcp(baseFileName) || HasMcp(name) || HasMcp(vendorDesc) || HasMcp(fullClass);
        }

        private static (string Name, string VendorDescription, string FullClassName, string AssemblyPath) TryParseAddinXml(string filePath)
        {
            try
            {
                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                var doc = XDocument.Parse(raw);
                var addin = doc.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "AddIn", StringComparison.OrdinalIgnoreCase));
                if (addin != null)
                {
                    string GetTag(string tag) => addin.Elements()
                        .FirstOrDefault(e => string.Equals(e.Name.LocalName, tag, StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
                    return (GetTag("Name"), GetTag("VendorDescription"), GetTag("FullClassName"), GetTag("Assembly"));
                }
            }
            catch
            {
                // Fallback regex for slightly malformed XML
                try
                {
                    string raw = File.ReadAllText(filePath, Encoding.UTF8);
                    string Rx(string tag)
                    {
                        var m = Regex.Match(raw, $@"<{tag}>\s*([^<]+?)\s*</{tag}>", RegexOptions.IgnoreCase);
                        return m.Success ? m.Groups[1].Value.Trim() : null;
                    }
                    return (Rx("Name"), Rx("VendorDescription"), Rx("FullClassName"), Rx("Assembly"));
                }
                catch { }
            }
            return (null, null, null, null);
        }

        public static int SetThirdPartyAddinEnabled(string baseFileName, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(baseFileName)) return 0;
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            int changed = 0;

            foreach (string yr in AllRevitScanYears)
            {
                string dir = Path.Combine(appData, "Autodesk", "Revit", "Addins", yr);
                string activePath = Path.Combine(dir, baseFileName);
                string disabledPath = Path.Combine(dir, baseFileName + ".disabled");

                try
                {
                    if (enabled && File.Exists(disabledPath) && !File.Exists(activePath))
                    {
                        File.Move(disabledPath, activePath);
                        changed++;
                    }
                    else if (!enabled && File.Exists(activePath))
                    {
                        if (File.Exists(disabledPath)) File.Delete(disabledPath);
                        File.Move(activePath, disabledPath);
                        changed++;
                    }
                }
                catch { }
            }
            return changed;
        }

        // ─────────────────────────────────────────────────────────────────────
        // 2. AI Client Config Targets Detection
        // ─────────────────────────────────────────────────────────────────────

        public static List<SepMcpClientTarget> DetectMcpClientTargets(SepConfig cfg = null)
        {
            cfg = cfg ?? SepConfig.Load();
            var disabled = new HashSet<string>(cfg.DisabledMcpClients ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var list = new List<SepMcpClientTarget>();

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(home)) return list;

            void AddClient(string name, string probePath, bool probeIsFile, string configPath, string format = "json", string rootKey = "mcpServers")
            {
                bool exists = probeIsFile ? File.Exists(probePath) : Directory.Exists(probePath);
                if (!exists) return;
                if (list.Any(c => string.Equals(c.ConfigPath, configPath, StringComparison.OrdinalIgnoreCase))) return;
                list.Add(new SepMcpClientTarget
                {
                    Name = name,
                    ConfigPath = configPath,
                    Format = format,
                    RootKey = rootKey,
                    IsEnabled = !disabled.Contains(name)
                });
            }

            // Antigravity 2.x (~/.gemini/config/mcp_config.json)
            string agy2Dir = Path.Combine(home, ".gemini", "config");
            AddClient("Antigravity", agy2Dir, false, Path.Combine(agy2Dir, "mcp_config.json"));

            // Legacy Antigravity 1.x (only if file already exists)
            string agy1Cfg = Path.Combine(home, ".gemini", "antigravity", "mcp_config.json");
            if (File.Exists(agy1Cfg))
                AddClient("Antigravity (1.x)", agy1Cfg, true, agy1Cfg);

            // Claude Code (~/.claude.json)
            string claudeCodeCfg = Path.Combine(home, ".claude.json");
            if (File.Exists(claudeCodeCfg) || Directory.Exists(Path.Combine(home, ".claude")))
                AddClient("Claude Code", File.Exists(claudeCodeCfg) ? claudeCodeCfg : Path.Combine(home, ".claude"), File.Exists(claudeCodeCfg), claudeCodeCfg);

            // Claude Desktop (%AppData%\Claude\claude_desktop_config.json)
            if (!string.IsNullOrWhiteSpace(appData))
            {
                string cdDir = Path.Combine(appData, "Claude");
                AddClient("Claude Desktop", cdDir, false, Path.Combine(cdDir, "claude_desktop_config.json"));

                // VS Code (GitHub Copilot / MCP: %AppData%\Code\User\mcp.json uses root key "servers")
                string vsCodeUserDir = Path.Combine(appData, "Code", "User");
                AddClient("VS Code", vsCodeUserDir, false, Path.Combine(vsCodeUserDir, "mcp.json"), "json", "servers");
            }

            // Cursor (~/.cursor/mcp.json)
            string cursorDir = Path.Combine(home, ".cursor");
            AddClient("Cursor", cursorDir, false, Path.Combine(cursorDir, "mcp.json"));

            // Windsurf (~/.codeium/windsurf/mcp_config.json)
            string windsurfDir = Path.Combine(home, ".codeium", "windsurf");
            AddClient("Windsurf", windsurfDir, false, Path.Combine(windsurfDir, "mcp_config.json"));

            // Gemini CLI (~/.gemini/settings.json)
            string geminiCliCfg = Path.Combine(home, ".gemini", "settings.json");
            AddClient("Gemini CLI", geminiCliCfg, true, geminiCliCfg);

            // Codex (~/.codex/config.toml)
            string codexDir = Path.Combine(home, ".codex");
            AddClient("Codex", codexDir, false, Path.Combine(codexDir, "config.toml"), "toml");

            return list;
        }

        // ─────────────────────────────────────────────────────────────────────
        // 3. Auto-Discovery & Merging of MCP Servers (Vault + Clients + Revit Addins)
        // ─────────────────────────────────────────────────────────────────────

        public static (string ExePath, string Version) DetectDraftCodeRevitMcp()
        {
            var roots = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RevitMCP"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "RevitMCP")
            };

            foreach (string root in roots)
            {
                string cli = Path.Combine(root, "bin", "cli", "RevitMCP.Cli.exe");
                if (!File.Exists(cli)) continue;

                string ver = null;
                string updCfg = Path.Combine(root, "bin", "app", "update-config.json");
                if (File.Exists(updCfg))
                {
                    try
                    {
                        var jo = JObject.Parse(File.ReadAllText(updCfg, Encoding.UTF8));
                        ver = jo["version"]?.ToString();
                    }
                    catch { }
                }
                return (cli, ver);
            }

            return (null, null);
        }

        /// <summary>
        /// Returns unified list of MCP servers (NO redundant SEP MCP entry — SEP is controlled directly via
        /// the single Revit integration switch!):
        /// - Auto-detected local Revit MCPs (e.g. DraftCode RevitMCP) linked to their .addin
        /// - All servers saved in SepConfig vault
        /// - Any active servers discovered in AI client configs (auto-imported)
        /// - Any standalone third-party *MCP*.addin found in Revit Addins (universal XML scanner!)
        /// </summary>
        public static List<SepMcpServerDef> DiscoverAndMergeServers(SepConfig cfg = null)
        {
            cfg = cfg ?? SepConfig.Load();
            var byId = new Dictionary<string, SepMcpServerDef>(StringComparer.OrdinalIgnoreCase);

            // 1. Seed from saved SEP vault (skip legacy builtin revit-sep entry so UI has no redundant SEP MCP item)
            foreach (var saved in cfg.McpServers ?? new List<SepMcpServerDef>())
            {
                if (saved == null || string.IsNullOrWhiteSpace(saved.Id)) continue;
                if (string.Equals(saved.Id, "revit-sep", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(saved.Source, "builtin", StringComparison.OrdinalIgnoreCase))
                    continue;
                byId[saved.Id] = CloneServer(saved);
            }

            // 2. Scan currently active MCP servers in all detected AI client configs
            var activeInClients = new Dictionary<string, SepMcpServerDef>(StringComparer.OrdinalIgnoreCase);
            foreach (var client in DetectMcpClientTargets(cfg))
            {
                foreach (var kv in ReadServersFromClient(client))
                {
                    if (string.Equals(kv.Key, "revit-sep", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!activeInClients.ContainsKey(kv.Key))
                        activeInClients[kv.Key] = kv.Value;
                }
            }

            bool isFirstMcpInit = (byId.Count == 0);

            // 3. Auto-detect installed DraftCode RevitMCP CLI
            var (draftExe, draftVer) = DetectDraftCodeRevitMcp();
            if (!string.IsNullOrWhiteSpace(draftExe))
            {
                string matchKey = byId.Keys.FirstOrDefault(k =>
                    string.Equals(k, "RevitMCP", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(k, "revit-mcp", StringComparison.OrdinalIgnoreCase));

                bool activeNow = activeInClients.ContainsKey("RevitMCP") || activeInClients.ContainsKey("revit-mcp");
                if (matchKey != null)
                {
                    var d = byId[matchKey];
                    d.Command = draftExe;
                    d.Version = draftVer ?? d.Version;
                    if (string.IsNullOrWhiteSpace(d.DisplayName)) d.DisplayName = "DraftCode Revit MCP";
                    d.Description = "RevitMCP.Cli.exe · локальный Revit MCP";
                    d.Source = "detected";
                    if (isFirstMcpInit && activeNow) d.Enabled = true;
                }
                else
                {
                    byId["RevitMCP"] = new SepMcpServerDef
                    {
                        Id = "RevitMCP",
                        DisplayName = "DraftCode Revit MCP",
                        Description = "RevitMCP.Cli.exe · локальный Revit MCP",
                        Transport = "stdio",
                        Command = draftExe,
                        Args = new List<string>(),
                        Source = "detected",
                        Version = draftVer,
                        Enabled = activeNow
                    };
                }
            }

            // 4. Auto-import any other active MCP servers already present in user's AI clients!
            foreach (var kv in activeInClients)
            {
                if (byId.ContainsKey(kv.Key)) continue;
                var imp = CloneServer(kv.Value);
                imp.Source = "imported";
                imp.Enabled = true;
                byId[imp.Id] = imp;
            }

            // 5. Universal XML scanner: link discovered third-party *MCP*.addin files to matching MCP servers,
            //    OR surface standalone Revit MCP addins as single-toggle entries!
            var thirdPartyAddins = DetectThirdPartyMcpAddins();
            foreach (var addin in thirdPartyAddins)
            {
                var linked = FindMatchingServerForAddin(byId.Values, addin);
                if (linked != null)
                {
                    linked.LinkedAddinFile = addin.BaseFileName;
                    linked.LinkedAddinYears = addin.Years;
                    linked.LinkedAddinWritable = addin.IsUserWritable;
                    string yrs = FormatYearsRange(addin.Years);
                    string cliShort = !string.IsNullOrWhiteSpace(linked.Command) ? Path.GetFileName(linked.Command) : linked.Id;
                    linked.Description = $"{cliShort} · плагин Revit {yrs}";
                }
                else
                {
                    // Standalone third-party MCP Revit addin (not yet configured in any AI client!)
                    string addinId = addin.Id;
                    string yrs = FormatYearsRange(addin.Years);
                    string desc = addin.IsUserWritable
                        ? $"Плагин Revit {yrs} · добавьте команду через «+ MCP», если ещё не подключён к ИИ"
                        : $"Плагин Revit {yrs} (ProgramData)";

                    byId[addinId] = new SepMcpServerDef
                    {
                        Id = addinId,
                        DisplayName = addin.DisplayName,
                        Description = desc,
                        Source = "addin",
                        Enabled = addin.IsEnabled,
                        LinkedAddinFile = addin.BaseFileName,
                        LinkedAddinYears = addin.Years,
                        LinkedAddinWritable = addin.IsUserWritable
                    };
                }
            }

            return byId.Values
                .OrderBy(s => s.Source == "detected" ? 0 : s.Source == "addin" ? 1 : 2)
                .ThenBy(s => s.DisplayName ?? s.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static SepMcpServerDef FindMatchingServerForAddin(IEnumerable<SepMcpServerDef> servers, SepThirdPartyAddinInfo addin)
        {
            string normAddinId = NormalizeMatchKey(addin.Id);
            string normAddinName = NormalizeMatchKey(addin.DisplayName);

            foreach (var s in servers)
            {
                string normSrvId = NormalizeMatchKey(s.Id);
                string normSrvName = NormalizeMatchKey(s.DisplayName);
                if (normSrvId == normAddinId || (!string.IsNullOrEmpty(normAddinName) && normSrvName.Contains(normAddinId)))
                    return s;

                // Match by shared install directory (e.g. %LocalAppData%\RevitMCP\bin\... for both plugin & CLI)
                if (!string.IsNullOrWhiteSpace(s.Command) && !string.IsNullOrWhiteSpace(addin.AssemblyPath))
                {
                    string cmdRoot = GetParentFolderTwoLevelsUp(s.Command);
                    string asmRoot = GetParentFolderTwoLevelsUp(addin.AssemblyPath);
                    if (!string.IsNullOrEmpty(cmdRoot) && string.Equals(cmdRoot, asmRoot, StringComparison.OrdinalIgnoreCase))
                        return s;
                }
            }
            return null;
        }

        private static string NormalizeMatchKey(string s) =>
            Regex.Replace((s ?? "").ToLowerInvariant(), @"[^a-z0-9]", "");

        private static string GetParentFolderTwoLevelsUp(string filePath)
        {
            try
            {
                var d = Directory.GetParent(filePath)?.Parent?.Parent;
                return d?.FullName;
            }
            catch { return null; }
        }

        public static string FormatYearsRange(List<string> years)
        {
            if (years == null || years.Count == 0) return "";
            return years.Count > 1 ? $"{years.First()}–{years.Last()}" : years[0];
        }

        // ─────────────────────────────────────────────────────────────────────
        // 4. Parsing User-Pasted JSON / Command Line to Add Custom MCP Servers
        // ─────────────────────────────────────────────────────────────────────

        public static List<SepMcpServerDef> ParseMcpJsonSnippet(string rawJson, string fallbackId = null)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
                throw new ArgumentException("Вставьте JSON-конфигурацию MCP-сервера.");

            string trimmed = rawJson.Trim();
            if (!trimmed.StartsWith("{") && trimmed.StartsWith("\"") && trimmed.Contains(":"))
                trimmed = "{" + trimmed + "}";

            JObject root;
            try
            {
                root = JObject.Parse(trimmed);
            }
            catch (Exception ex)
            {
                throw new ArgumentException($"Некорректный JSON: {ex.Message}");
            }

            var serversObj = root["mcpServers"] as JObject
                          ?? root["mcp_servers"] as JObject
                          ?? root["servers"] as JObject;
            if (serversObj != null)
                root = serversObj;

            var parsed = new List<SepMcpServerDef>();

            if (root["command"] != null || root["url"] != null || root["serverUrl"] != null)
            {
                string id = SanitizeServerId(fallbackId);
                if (string.IsNullOrWhiteSpace(id))
                    throw new ArgumentException("Укажите имя (ID) MCP-сервера или вставьте JSON с ключом вида { \"my-mcp\": { \"command\": ... } }.");
                parsed.Add(ParseSingleServerObject(id, root));
                return parsed;
            }

            foreach (var prop in root.Properties())
            {
                if (prop.Value is JObject srvObj &&
                    (srvObj["command"] != null || srvObj["url"] != null || srvObj["serverUrl"] != null))
                {
                    parsed.Add(ParseSingleServerObject(prop.Name, srvObj));
                }
            }

            if (parsed.Count == 0)
                throw new ArgumentException("В JSON не найдено ни одного MCP-сервера (ожидается поле \"command\" или \"url\").");

            return parsed;
        }

        public static SepMcpServerDef CreateManualServer(string id, string commandOrUrl, string argsLine = null)
        {
            string cleanId = SanitizeServerId(id);
            if (string.IsNullOrWhiteSpace(cleanId))
                throw new ArgumentException("Укажите имя (ID) MCP-сервера (например, my-revit-mcp).");

            string target = (commandOrUrl ?? "").Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(target))
                throw new ArgumentException("Укажите путь к исполняемому файлу, команду (npx/uvx/node) или URL.");

            bool isUrl = target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                      || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

            var def = new SepMcpServerDef
            {
                Id = cleanId,
                DisplayName = cleanId,
                Transport = isUrl ? "http" : "stdio",
                Source = "custom",
                Enabled = true
            };

            if (isUrl)
            {
                def.Url = target;
                def.Description = $"HTTP · {target}";
            }
            else
            {
                def.Command = target;
                def.Args = SplitCommandArgs(argsLine);
                string argPreview = def.Args.Count > 0 ? " " + string.Join(" ", def.Args) : "";
                def.Description = $"{Path.GetFileName(target)}{argPreview}";
            }
            return def;
        }

        public static List<string> SplitCommandArgs(string argsLine)
        {
            var res = new List<string>();
            if (string.IsNullOrWhiteSpace(argsLine)) return res;

            var sb = new StringBuilder();
            bool inQuotes = false;
            char quoteChar = '"';

            foreach (char c in argsLine)
            {
                if (inQuotes)
                {
                    if (c == quoteChar) inQuotes = false;
                    else sb.Append(c);
                }
                else
                {
                    if (c == '"' || c == '\'') { inQuotes = true; quoteChar = c; }
                    else if (char.IsWhiteSpace(c))
                    {
                        if (sb.Length > 0) { res.Add(sb.ToString()); sb.Clear(); }
                    }
                    else sb.Append(c);
                }
            }
            if (sb.Length > 0) res.Add(sb.ToString());
            return res;
        }

        // ─────────────────────────────────────────────────────────────────────
        // 5. Atomic Backup-Safe Sync to All Selected AI Clients & Linked Addins
        // ─────────────────────────────────────────────────────────────────────

        public static SepMcpApplyResult ApplyMcpConfigs(SepConfig cfg, ISet<string> toggledServerIds = null)
        {
            cfg = cfg ?? SepConfig.Load();
            var result = new SepMcpApplyResult();

            var servers = (cfg.McpServers != null && cfg.McpServers.Count > 0)
                ? cfg.McpServers.Where(s => s != null && !string.IsNullOrWhiteSpace(s.Id)).ToList()
                : DiscoverAndMergeServers(cfg);

            // Clean any legacy builtin revit-sep entry
            servers.RemoveAll(s => string.Equals(s.Id, "revit-sep", StringComparison.OrdinalIgnoreCase) &&
                                   string.Equals(s.Source, "builtin", StringComparison.OrdinalIgnoreCase));

            cfg.McpServers = servers;
            cfg.Save();

            result.EnabledServers = servers.Where(s => s.Enabled).Select(s => s.Id).ToList();

            // 1. Toggle linked user-writable Revit .addin files for servers explicitly toggled (or addin-only entries)
            foreach (var srv in servers.Where(s => !string.IsNullOrWhiteSpace(s.LinkedAddinFile) && s.LinkedAddinWritable))
            {
                bool shouldTouchAddin = srv.IsAddinOnly
                    || toggledServerIds == null
                    || toggledServerIds.Contains(srv.Id);
                if (!shouldTouchAddin) continue;

                int changed = SetThirdPartyAddinEnabled(srv.LinkedAddinFile, srv.Enabled);
                if (changed > 0)
                    result.ToggledAddins.Add($"{srv.LinkedAddinFile} ({(srv.Enabled ? "ВКЛ" : "ВЫКЛ")})");
            }

            // 2. Sync AI client MCP configs (skip addin-only entries that have no command/url)
            var clientServers = servers.Where(s => !s.IsAddinOnly).ToList();
            var clients = DetectMcpClientTargets(cfg);
            foreach (var client in clients.Where(c => c.IsEnabled))
            {
                try
                {
                    if (string.Equals(client.Format, "toml", StringComparison.OrdinalIgnoreCase))
                        ApplyToTomlClient(client.ConfigPath, clientServers);
                    else
                        ApplyToJsonClient(client.ConfigPath, client.RootKey ?? "mcpServers", clientServers);

                    result.UpdatedClients.Add(client.Name);
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{client.Name}: {ex.Message}");
                }
            }

            // 3. Sync lightweight AI agent policy rules so even already-open chat sessions stop calling disabled MCPs!
            try
            {
                result.PolicyFilesUpdated = SyncMcpPolicyRules(cfg, servers);
            }
            catch (Exception ex)
            {
                result.Warnings.Add($"Policy rules sync: {ex.Message}");
            }

            return result;
        }

        // ─────────────────────────────────────────────────────────────────────
        // 6. Lightweight AI Agent Policy Rules (blocks calls to disabled MCPs in active chats)
        // ─────────────────────────────────────────────────────────────────────

        private const string PolicyStartMarker = "<!-- SEP-MCP-POLICY:START -->";
        private const string PolicyEndMarker   = "<!-- SEP-MCP-POLICY:END -->";

        public static List<string> SyncMcpPolicyRules(SepConfig cfg, List<SepMcpServerDef> servers = null)
        {
            var touched = new List<string>();
            cfg = cfg ?? SepConfig.Load();
            servers = servers ?? DiscoverAndMergeServers(cfg);

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home)) return touched;

            var disabledClients = new HashSet<string>(cfg.DisabledMcpClients ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            var disabledMcps = servers
                .Where(s => s != null && !s.Enabled && !string.IsNullOrWhiteSpace(s.Id))
                .Select(s => string.IsNullOrWhiteSpace(s.DisplayName) || string.Equals(s.DisplayName, s.Id, StringComparison.OrdinalIgnoreCase)
                    ? $"`{s.Id}`"
                    : $"`{s.Id}` ({s.DisplayName})")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var enabledMcps = servers
                .Where(s => s != null && s.Enabled && !string.IsNullOrWhiteSpace(s.Id))
                .Select(s => $"`{s.Id}`")
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            bool hasRestrictions = disabledMcps.Count > 0 || !cfg.RevitIntegrationEnabled;
            string policyBlock = hasRestrictions ? BuildPolicyMarkdownBlock(cfg, enabledMcps, disabledMcps) : null;

            // 1. Antigravity: dedicated always_on rule in ~/.gemini/config/rules/sep-mcp-policy.md + ~/.gemini/GEMINI.md
            string agyCfgDir = Path.Combine(home, ".gemini", "config");
            if (Directory.Exists(agyCfgDir) && !disabledClients.Contains("Antigravity"))
            {
                string agyRuleFile = Path.Combine(agyCfgDir, "rules", "sep-mcp-policy.md");
                if (WriteOrDeleteDedicatedRule(
                    agyRuleFile,
                    hasRestrictions
                        ? "---\ntrigger: always_on\ndescription: Enforces user-disabled MCP servers and SEP integration settings from SEP Tray.\n---\n\n" + policyBlock
                        : null))
                {
                    touched.Add("Antigravity");
                }
            }

            // 2. Gemini CLI / Antigravity global ~/.gemini/GEMINI.md (only if ~/.gemini exists)
            string geminiRoot = Path.Combine(home, ".gemini");
            if (Directory.Exists(geminiRoot) && (!disabledClients.Contains("Antigravity") || !disabledClients.Contains("Gemini CLI")))
            {
                string geminiMd = Path.Combine(geminiRoot, "GEMINI.md");
                if (UpsertOrRemoveMarkerBlock(geminiMd, policyBlock))
                    touched.Add("GEMINI.md");
            }

            // 3. Claude Code: ~/.claude/CLAUDE.md
            string claudeDir = Path.Combine(home, ".claude");
            if (Directory.Exists(claudeDir) && !disabledClients.Contains("Claude Code"))
            {
                string claudeMd = Path.Combine(claudeDir, "CLAUDE.md");
                if (UpsertOrRemoveMarkerBlock(claudeMd, policyBlock))
                    touched.Add("Claude Code");
            }

            // 4. Cursor: ~/.cursor/rules/sep-mcp-policy.mdc
            string cursorDir = Path.Combine(home, ".cursor");
            if (Directory.Exists(cursorDir) && !disabledClients.Contains("Cursor"))
            {
                string cursorRule = Path.Combine(cursorDir, "rules", "sep-mcp-policy.mdc");
                if (WriteOrDeleteDedicatedRule(
                    cursorRule,
                    hasRestrictions
                        ? "---\ndescription: Enforces user-disabled MCP servers and SEP integration settings from SEP Tray.\nalwaysApply: true\n---\n\n" + policyBlock
                        : null))
                {
                    touched.Add("Cursor");
                }
            }

            // 5. Codex: ~/.codex/AGENTS.md
            string codexDir = Path.Combine(home, ".codex");
            if (Directory.Exists(codexDir) && !disabledClients.Contains("Codex"))
            {
                string codexMd = Path.Combine(codexDir, "AGENTS.md");
                if (UpsertOrRemoveMarkerBlock(codexMd, policyBlock))
                    touched.Add("Codex");
            }

            // 6. Windsurf: ~/.codeium/windsurf/memories/global_rules.md
            string windsurfDir = Path.Combine(home, ".codeium", "windsurf");
            if (Directory.Exists(windsurfDir) && !disabledClients.Contains("Windsurf"))
            {
                string windsurfMd = Path.Combine(windsurfDir, "memories", "global_rules.md");
                if (UpsertOrRemoveMarkerBlock(windsurfMd, policyBlock))
                    touched.Add("Windsurf");
            }

            return touched;
        }

        private static string BuildPolicyMarkdownBlock(SepConfig cfg, List<string> enabledMcps, List<string> disabledMcps)
        {
            var sb = new StringBuilder();
            sb.AppendLine(PolicyStartMarker);
            sb.AppendLine("## SEP Active Tool & MCP Policy (Auto-managed)");
            sb.AppendLine();
            sb.AppendLine("Follow the user's current toggle state configured in SEP Tray — **DO NOT invoke tools from any disabled MCP server or disabled integration**, even if those tools remain cached in the current conversation session:");
            if (disabledMcps.Count > 0)
                sb.AppendLine($"- **Disabled MCP servers (STRICTLY DO NOT CALL):** {string.Join(", ", disabledMcps)}");
            if (enabledMcps.Count > 0)
                sb.AppendLine($"- **Enabled MCP servers (allowed):** {string.Join(", ", enabledMcps)}");
            if (!cfg.RevitIntegrationEnabled)
                sb.AppendLine("- **Built-in SEP integration (`sep.exe` / `revit-sep`):** DISABLED — do NOT execute `sep` commands; use only the enabled MCP server(s) above.");
            else
                sb.AppendLine("- **Built-in SEP integration (`sep.exe` / `revit-sep`):** ENABLED (available for direct tasks and token savings).");
            sb.Append(PolicyEndMarker);
            return sb.ToString();
        }

        private static bool WriteOrDeleteDedicatedRule(string filePath, string content)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(content))
                {
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                        return true;
                    }
                    return false;
                }

                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                WriteFileAtomic(filePath, content.TrimEnd() + Environment.NewLine);
                return true;
            }
            catch { return false; }
        }

        private static bool UpsertOrRemoveMarkerBlock(string filePath, string blockContent)
        {
            try
            {
                bool exists = File.Exists(filePath);
                if (!exists && string.IsNullOrWhiteSpace(blockContent))
                    return false;

                string existing = exists ? File.ReadAllText(filePath, Encoding.UTF8) : "";
                string stripped = StripPolicyBlock(existing);

                if (string.IsNullOrWhiteSpace(blockContent))
                {
                    if (!exists) return false;
                    if (string.Equals(existing, stripped, StringComparison.Ordinal)) return false;

                    if (string.IsNullOrWhiteSpace(stripped))
                        File.Delete(filePath);
                    else
                        WriteFileAtomic(filePath, stripped.TrimEnd() + Environment.NewLine);
                    return true;
                }

                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

                string combined = string.IsNullOrWhiteSpace(stripped)
                    ? blockContent + Environment.NewLine
                    : stripped.TrimEnd() + Environment.NewLine + Environment.NewLine + blockContent + Environment.NewLine;

                WriteFileAtomic(filePath, combined);
                return true;
            }
            catch { return false; }
        }

        private static string StripPolicyBlock(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var rx = new Regex(
                @"\r?\n?" + Regex.Escape(PolicyStartMarker) + @"[\s\S]*?" + Regex.Escape(PolicyEndMarker) + @"\r?\n?",
                RegexOptions.Compiled);
            return rx.Replace(text, "\n").Trim();
        }

        public static void RemoveServerFromAllClients(string serverId, SepConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(serverId)) return;
            cfg = cfg ?? SepConfig.Load();
            var stub = new List<SepMcpServerDef>
            {
                new SepMcpServerDef { Id = serverId, Enabled = false }
            };
            foreach (var client in DetectMcpClientTargets(cfg))
            {
                try
                {
                    if (!File.Exists(client.ConfigPath)) continue;
                    if (string.Equals(client.Format, "toml", StringComparison.OrdinalIgnoreCase))
                        ApplyToTomlClient(client.ConfigPath, stub);
                    else
                        ApplyToJsonClient(client.ConfigPath, client.RootKey ?? "mcpServers", stub);
                }
                catch { }
            }
            cfg.McpServers?.RemoveAll(s => string.Equals(s.Id, serverId, StringComparison.OrdinalIgnoreCase));
            cfg.Save();
        }

        private static void ApplyToJsonClient(string path, string rootKey, List<SepMcpServerDef> managedServers)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            JObject root = new JObject();
            if (File.Exists(path))
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    root = JObject.Parse(raw);
                    EnsureOneTimeBackup(path);
                }
            }

            var mcpObj = root[rootKey] as JObject;
            if (mcpObj == null)
            {
                mcpObj = new JObject();
                root[rootKey] = mcpObj;
            }

            foreach (var srv in managedServers)
            {
                var existingProps = mcpObj.Properties()
                    .Where(p => string.Equals(p.Name, srv.Id, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var p in existingProps)
                    p.Remove();

                if (!srv.Enabled) continue;

                var entry = new JObject();
                if (srv.IsHttp)
                {
                    entry["url"] = srv.Url;
                    if (srv.Headers != null && srv.Headers.Count > 0)
                        entry["headers"] = JObject.FromObject(srv.Headers);
                }
                else
                {
                    entry["command"] = srv.Command;
                    entry["args"] = new JArray((srv.Args ?? new List<string>()).ToArray());
                    if (srv.Env != null && srv.Env.Count > 0)
                        entry["env"] = JObject.FromObject(srv.Env);
                }

                mcpObj[srv.Id] = entry;
            }

            WriteFileAtomic(path, root.ToString(Formatting.Indented));
        }

        private static void ApplyToTomlClient(string path, List<SepMcpServerDef> managedServers)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);

            string existing = File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : "";
            if (!string.IsNullOrWhiteSpace(existing))
                EnsureOneTimeBackup(path);

            var managedIds = new HashSet<string>(managedServers.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
            var lines = existing.Replace("\r\n", "\n").Split('\n');
            var kept = new List<string>();
            bool skipping = false;

            foreach (string line in lines)
            {
                string tr = line.Trim();
                if (tr.StartsWith("[") && tr.EndsWith("]"))
                {
                    string header = tr.Trim('[', ']').Trim();
                    skipping = false;
                    if (header.StartsWith("mcp_servers.", StringComparison.OrdinalIgnoreCase))
                    {
                        string rest = header.Substring("mcp_servers.".Length);
                        string idPart = rest.Split('.')[0].Trim('"', '\'');
                        if (managedIds.Contains(idPart))
                            skipping = true;
                    }
                }
                if (!skipping) kept.Add(line);
            }

            string cleanBase = string.Join("\n", kept).TrimEnd();
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(cleanBase))
            {
                sb.AppendLine(cleanBase);
                sb.AppendLine();
            }

            foreach (var srv in managedServers.Where(s => s.Enabled))
            {
                string key = Regex.IsMatch(srv.Id, @"^[A-Za-z0-9_-]+$") ? srv.Id : $"\"{EscapeToml(srv.Id)}\"";
                sb.AppendLine($"[mcp_servers.{key}]");
                if (srv.IsHttp)
                {
                    sb.AppendLine($"url = \"{EscapeToml(srv.Url)}\"");
                }
                else
                {
                    sb.AppendLine($"command = \"{EscapeToml(srv.Command)}\"");
                    var argsJoined = string.Join(", ", (srv.Args ?? new List<string>()).Select(a => $"\"{EscapeToml(a)}\""));
                    sb.AppendLine($"args = [{argsJoined}]");
                    if (srv.Env != null && srv.Env.Count > 0)
                    {
                        sb.AppendLine($"[mcp_servers.{key}.env]");
                        foreach (var kv in srv.Env)
                            sb.AppendLine($"{kv.Key} = \"{EscapeToml(kv.Value)}\"");
                    }
                }
                sb.AppendLine();
            }

            WriteFileAtomic(path, sb.ToString().TrimEnd() + Environment.NewLine);
        }

        private static Dictionary<string, SepMcpServerDef> ReadServersFromClient(SepMcpClientTarget client)
        {
            var dict = new Dictionary<string, SepMcpServerDef>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(client.ConfigPath)) return dict;

            try
            {
                if (string.Equals(client.Format, "toml", StringComparison.OrdinalIgnoreCase))
                    return ReadServersFromToml(client.ConfigPath);

                string raw = File.ReadAllText(client.ConfigPath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return dict;
                var root = JObject.Parse(raw);
                var mcpObj = root[client.RootKey ?? "mcpServers"] as JObject;
                if (mcpObj == null) return dict;

                foreach (var prop in mcpObj.Properties())
                {
                    if (prop.Value is JObject srvObj)
                        dict[prop.Name] = ParseSingleServerObject(prop.Name, srvObj);
                }
            }
            catch { }

            return dict;
        }

        private static Dictionary<string, SepMcpServerDef> ReadServersFromToml(string path)
        {
            var dict = new Dictionary<string, SepMcpServerDef>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string currentId = null;
                foreach (string rawLine in File.ReadAllLines(path, Encoding.UTF8))
                {
                    string tr = rawLine.Trim();
                    if (tr.StartsWith("[") && tr.EndsWith("]"))
                    {
                        string hdr = tr.Trim('[', ']').Trim();
                        if (hdr.StartsWith("mcp_servers.", StringComparison.OrdinalIgnoreCase))
                        {
                            string rest = hdr.Substring("mcp_servers.".Length);
                            if (!rest.Contains("."))
                            {
                                currentId = rest.Trim('"', '\'');
                                if (!dict.ContainsKey(currentId))
                                    dict[currentId] = new SepMcpServerDef { Id = currentId, DisplayName = currentId, Enabled = true, Source = "imported" };
                                continue;
                            }
                        }
                        currentId = null;
                        continue;
                    }
                    if (currentId == null) continue;

                    var mCmd = Regex.Match(tr, @"^command\s*=\s*""(.*)""$");
                    if (mCmd.Success) dict[currentId].Command = UnescapeToml(mCmd.Groups[1].Value);

                    var mUrl = Regex.Match(tr, @"^url\s*=\s*""(.*)""$");
                    if (mUrl.Success)
                    {
                        dict[currentId].Url = UnescapeToml(mUrl.Groups[1].Value);
                        dict[currentId].Transport = "http";
                    }
                }
            }
            catch { }
            return dict;
        }

        private static SepMcpServerDef ParseSingleServerObject(string id, JObject obj)
        {
            string cmd = obj["command"]?.ToString();
            string url = obj["url"]?.ToString() ?? obj["serverUrl"]?.ToString();
            var args = obj["args"] is JArray arr
                ? arr.Select(a => a?.ToString() ?? "").ToList()
                : new List<string>();
            var env = new Dictionary<string, string>();
            if (obj["env"] is JObject envObj)
            {
                foreach (var p in envObj.Properties())
                    env[p.Name] = p.Value?.ToString() ?? "";
            }
            var headers = new Dictionary<string, string>();
            if (obj["headers"] is JObject hdrObj)
            {
                foreach (var p in hdrObj.Properties())
                    headers[p.Name] = p.Value?.ToString() ?? "";
            }

            bool isHttp = !string.IsNullOrWhiteSpace(url) && string.IsNullOrWhiteSpace(cmd);
            string desc = isHttp
                ? $"HTTP · {url}"
                : $"{Path.GetFileName(cmd ?? "")}{(args.Count > 0 ? " " + string.Join(" ", args) : "")}".Trim();

            return new SepMcpServerDef
            {
                Id = id.Trim(),
                DisplayName = id.Trim(),
                Description = desc,
                Transport = isHttp ? "http" : "stdio",
                Command = cmd,
                Args = args,
                Env = env,
                Url = url,
                Headers = headers,
                Enabled = true,
                Source = "custom"
            };
        }

        private static SepMcpServerDef CloneServer(SepMcpServerDef s) => new SepMcpServerDef
        {
            Id = s.Id,
            DisplayName = s.DisplayName,
            Description = s.Description,
            Transport = s.Transport ?? "stdio",
            Command = s.Command,
            Args = s.Args != null ? new List<string>(s.Args) : new List<string>(),
            Env = s.Env != null ? new Dictionary<string, string>(s.Env) : new Dictionary<string, string>(),
            Url = s.Url,
            Headers = s.Headers != null ? new Dictionary<string, string>(s.Headers) : new Dictionary<string, string>(),
            Enabled = s.Enabled,
            Source = s.Source ?? "custom",
            Version = s.Version,
            LinkedAddinFile = s.LinkedAddinFile,
            LinkedAddinYears = s.LinkedAddinYears != null ? new List<string>(s.LinkedAddinYears) : new List<string>(),
            LinkedAddinWritable = s.LinkedAddinWritable
        };

        private static string SanitizeServerId(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return "";
            return Regex.Replace(id.Trim(), @"[^A-Za-z0-9._-]", "-");
        }

        private static void EnsureOneTimeBackup(string path)
        {
            try
            {
                string bak = path + ".sep.bak";
                if (File.Exists(path) && !File.Exists(bak))
                    File.Copy(path, bak, overwrite: false);
            }
            catch { }
        }

        private static void WriteFileAtomic(string path, string content)
        {
            string tmp = path + ".sep.tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        private static string EscapeToml(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");
        private static string UnescapeToml(string s) => (s ?? "").Replace("\\\"", "\"").Replace("\\\\", "\\");
    }
}

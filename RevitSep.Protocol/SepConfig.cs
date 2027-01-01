using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitSep.Protocol
{
    public class SepMcpServerDef
    {
        [JsonProperty("id")] public string Id { get; set; }
        [JsonProperty("displayName")] public string DisplayName { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("transport")] public string Transport { get; set; } = "stdio"; // "stdio" | "http"
        [JsonProperty("command")] public string Command { get; set; }
        [JsonProperty("args")] public List<string> Args { get; set; } = new List<string>();
        [JsonProperty("env")] public Dictionary<string, string> Env { get; set; } = new Dictionary<string, string>();
        [JsonProperty("url")] public string Url { get; set; }
        [JsonProperty("headers")] public Dictionary<string, string> Headers { get; set; } = new Dictionary<string, string>();
        [JsonProperty("enabled")] public bool Enabled { get; set; }
        [JsonProperty("source")] public string Source { get; set; } = "custom"; // "detected" | "imported" | "custom" | "addin"
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("linkedAddinFile")] public string LinkedAddinFile { get; set; } // e.g. "RevitMCP.addin"
        [JsonProperty("linkedAddinYears")] public List<string> LinkedAddinYears { get; set; } = new List<string>();
        [JsonProperty("linkedAddinWritable")] public bool LinkedAddinWritable { get; set; }

        [JsonIgnore]
        public bool IsAddinOnly => string.IsNullOrWhiteSpace(Command) && string.IsNullOrWhiteSpace(Url) && !string.IsNullOrWhiteSpace(LinkedAddinFile);

        [JsonIgnore]
        public bool IsHttp => string.Equals(Transport, "http", StringComparison.OrdinalIgnoreCase)
                           || (!string.IsNullOrWhiteSpace(Url) && string.IsNullOrWhiteSpace(Command));
    }

    public class SepConfig
    {
        [JsonProperty("version")]
        public string Version { get; set; } = SepConstants.ProtocolVersion;

        [JsonProperty("revitIntegrationEnabled")]
        public bool RevitIntegrationEnabled { get; set; } = true;

        [JsonProperty("disabledRevitVersions")]
        public List<string> DisabledRevitVersions { get; set; } = new List<string>();

        [JsonProperty("enabledSkills")]
        public List<string> EnabledSkills { get; set; } = new List<string> { "revit-sep" };

        [JsonProperty("disabledSkills")]
        public List<string> DisabledSkills { get; set; } = new List<string>();

        [JsonProperty("customSkillPaths")]
        public List<string> CustomSkillPaths { get; set; } = new List<string>();

        [JsonProperty("customRemoteSkills")]
        public List<SepRemoteSkillDef> CustomRemoteSkills { get; set; } = new List<SepRemoteSkillDef>();

        [JsonProperty("mcpServers")]
        public List<SepMcpServerDef> McpServers { get; set; } = new List<SepMcpServerDef>();

        [JsonProperty("disabledMcpClients")]
        public List<string> DisabledMcpClients { get; set; } = new List<string>();

        [JsonProperty("skillsCatalogUrl")]
        public string SkillsCatalogUrl { get; set; } = "https://raw.githubusercontent.com/MEP-Core/Skill-Execution-Protocol/main/skills_catalog.json";

        [JsonProperty("checkUpdatesOnStartup")]
        public bool CheckUpdatesOnStartup { get; set; } = true;

        [JsonProperty("autoStartWithWindows")]
        public bool AutoStartWithWindows { get; set; } = true;

        [JsonProperty("updateManifestUrl")]
        public string UpdateManifestUrl { get; set; } = "https://api.github.com/repos/MEP-Core/Skill-Execution-Protocol/releases/latest";

        [JsonProperty("skippedUpdateVersion")]
        public string SkippedUpdateVersion { get; set; } = "";

        [JsonProperty("lastCheckedUtc")]
        public DateTime? LastCheckedUtc { get; set; }

        /// <summary>
        /// Saved per-version selection (independent of the master ON/OFF toggle so turning
        /// SEP OFF and back ON restores the exact previously selected Revit versions).
        /// </summary>
        public bool IsVersionSelected(string revitYear)
        {
            if (string.IsNullOrWhiteSpace(revitYear)) return true;
            if (DisabledRevitVersions == null) return true;
            return !DisabledRevitVersions.Any(v => string.Equals(v?.Trim(), revitYear.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Effective runtime state: true only when master integration is ON and this version is selected.
        /// </summary>
        public bool IsRevitVersionEnabled(string revitYear)
        {
            if (!RevitIntegrationEnabled) return false;
            return IsVersionSelected(revitYear);
        }

        public static string GetRootDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "RevitSEP");
        }

        public static string GetConfigPath() => Path.Combine(GetRootDir(), "config.json");

        public static string GetCanonicalSkillsDir() => Path.Combine(GetRootDir(), "skills");

        public static string GetCatalogCachePath() => Path.Combine(GetRootDir(), "skills_catalog.cache.json");

        public static SepConfig Load()
        {
            string path = GetConfigPath();
            SepConfig cfg = null;
            if (File.Exists(path))
            {
                try
                {
                    cfg = JsonConvert.DeserializeObject<SepConfig>(File.ReadAllText(path, Encoding.UTF8));
                }
                catch { }
            }
            if (cfg == null) cfg = new SepConfig();
            if (cfg.EnabledSkills == null) cfg.EnabledSkills = new List<string>();
            if (cfg.DisabledSkills == null) cfg.DisabledSkills = new List<string>();
            if (cfg.DisabledRevitVersions == null) cfg.DisabledRevitVersions = new List<string>();
            if (cfg.CustomSkillPaths == null) cfg.CustomSkillPaths = new List<string>();
            if (cfg.CustomRemoteSkills == null) cfg.CustomRemoteSkills = new List<SepRemoteSkillDef>();
            if (cfg.McpServers == null) cfg.McpServers = new List<SepMcpServerDef>();
            if (cfg.DisabledMcpClients == null) cfg.DisabledMcpClients = new List<string>();
            if (string.IsNullOrWhiteSpace(cfg.SkillsCatalogUrl))
                cfg.SkillsCatalogUrl = "https://raw.githubusercontent.com/MEP-Core/Skill-Execution-Protocol/main/skills_catalog.json";

            if (cfg.RevitIntegrationEnabled)
            {
                if (!cfg.EnabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                    cfg.EnabledSkills.Insert(0, "revit-sep");
                cfg.DisabledSkills.RemoveAll(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                cfg.EnabledSkills.RemoveAll(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase));
                if (!cfg.DisabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                    cfg.DisabledSkills.Add("revit-sep");
            }
            return cfg;
        }

        public void Save()
        {
            Version = SepConstants.ProtocolVersion;
            if (EnabledSkills == null) EnabledSkills = new List<string>();
            if (DisabledSkills == null) DisabledSkills = new List<string>();
            if (DisabledRevitVersions == null) DisabledRevitVersions = new List<string>();
            if (McpServers == null) McpServers = new List<SepMcpServerDef>();
            if (DisabledMcpClients == null) DisabledMcpClients = new List<string>();

            if (RevitIntegrationEnabled)
            {
                if (!EnabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                    EnabledSkills.Insert(0, "revit-sep");
                DisabledSkills.RemoveAll(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase));
            }
            else
            {
                EnabledSkills.RemoveAll(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase));
                if (!DisabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                    DisabledSkills.Add("revit-sep");
            }

            EnabledSkills = EnabledSkills.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            DisabledSkills = DisabledSkills
                .Where(s => !EnabledSkills.Any(e => string.Equals(e, s, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            DisabledRevitVersions = DisabledRevitVersions
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            DisabledMcpClients = DisabledMcpClients
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Select(c => c.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            string dir = GetRootDir();
            Directory.CreateDirectory(dir);
            string target = GetConfigPath();
            string tmp = target + ".tmp";
            File.WriteAllText(tmp, JsonConvert.SerializeObject(this, Formatting.Indented), new UTF8Encoding(false));
            if (File.Exists(target)) File.Delete(target);
            File.Move(tmp, target);
        }
    }

    public class SepUpdateManifest
    {
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("downloadUrl")] public string DownloadUrl { get; set; }
        [JsonProperty("releaseUrl")] public string ReleaseUrl { get; set; }
        [JsonProperty("notes")] public string Notes { get; set; }
        [JsonProperty("sha256")] public string Sha256 { get; set; }
        [JsonProperty("publishedAt")] public string PublishedAt { get; set; }
    }
}

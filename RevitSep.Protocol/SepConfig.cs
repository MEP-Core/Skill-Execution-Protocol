using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;

namespace RevitSep.Protocol
{
    public class SepConfig
    {
        [JsonProperty("version")]
        public string Version { get; set; } = SepConstants.ProtocolVersion;

        [JsonProperty("enabledSkills")]
        public List<string> EnabledSkills { get; set; } = new List<string> { "revit-sep" };

        [JsonProperty("customSkillPaths")]
        public List<string> CustomSkillPaths { get; set; } = new List<string>();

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

        public static string GetRootDir()
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(localAppData, "RevitSEP");
        }

        public static string GetConfigPath() => Path.Combine(GetRootDir(), "config.json");

        public static string GetCanonicalSkillsDir() => Path.Combine(GetRootDir(), "skills");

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
            if (cfg.CustomSkillPaths == null) cfg.CustomSkillPaths = new List<string>();
            if (!cfg.EnabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                cfg.EnabledSkills.Insert(0, "revit-sep");
            return cfg;
        }

        public void Save()
        {
            if (EnabledSkills == null) EnabledSkills = new List<string>();
            if (!EnabledSkills.Any(s => string.Equals(s, "revit-sep", StringComparison.OrdinalIgnoreCase)))
                EnabledSkills.Insert(0, "revit-sep");
            EnabledSkills = EnabledSkills.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

            string dir = GetRootDir();
            Directory.CreateDirectory(dir);
            File.WriteAllText(GetConfigPath(), JsonConvert.SerializeObject(this, Formatting.Indented), new UTF8Encoding(false));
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

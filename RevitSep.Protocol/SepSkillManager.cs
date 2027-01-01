using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RevitSep.Protocol
{
    public class SepRemoteSkillDef
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("displayTitle")] public string DisplayTitle { get; set; }
        [JsonProperty("category")] public string Category { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("repo")] public string Repo { get; set; }         // e.g. "MEP-Core/revit-ios-families"
        [JsonProperty("branch")] public string Branch { get; set; } = "main";
        [JsonProperty("subPath")] public string SubPath { get; set; }   // optional subfolder inside repo
        [JsonProperty("repoUrl")] public string RepoUrl { get; set; }
        [JsonProperty("zipUrl")] public string ZipUrl { get; set; }

        public void NormalizeUrls()
        {
            if (string.IsNullOrWhiteSpace(Branch)) Branch = "main";
            if (string.IsNullOrWhiteSpace(Repo) && !string.IsNullOrWhiteSpace(RepoUrl))
                Repo = SepSkillManager.ExtractGitHubOwnerRepo(RepoUrl);

            if (!string.IsNullOrWhiteSpace(Repo))
            {
                if (string.IsNullOrWhiteSpace(RepoUrl))
                    RepoUrl = $"https://github.com/{Repo}";
                if (string.IsNullOrWhiteSpace(ZipUrl))
                    ZipUrl = $"https://github.com/{Repo}/archive/refs/heads/{Branch}.zip";
            }
        }

        public string GetRawFileUrl(string relativeFile)
        {
            NormalizeUrls();
            if (string.IsNullOrWhiteSpace(Repo)) return null;
            string prefix = string.IsNullOrWhiteSpace(SubPath) ? "" : SubPath.Trim('/').Replace('\\', '/') + "/";
            return $"https://raw.githubusercontent.com/{Repo}/{Branch}/{prefix}{relativeFile.TrimStart('/')}";
        }
    }

    public class SepSkillUpdateInfo
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("displayTitle")] public string DisplayTitle { get; set; }
        [JsonProperty("localVersion")] public string LocalVersion { get; set; }
        [JsonProperty("remoteVersion")] public string RemoteVersion { get; set; }
        [JsonProperty("repoUrl")] public string RepoUrl { get; set; }
        [JsonIgnore] public SepRemoteSkillDef RemoteDef { get; set; }
    }

    public class SepSkillInfo
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("folderName")] public string FolderName { get; set; }
        [JsonProperty("displayTitle")] public string DisplayTitle { get; set; }
        [JsonProperty("category")] public string Category { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("remoteVersion")] public string RemoteVersion { get; set; }
        [JsonProperty("hasUpdate")] public bool HasUpdate { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("directory")] public string Directory { get; set; }
        [JsonProperty("repoUrl")] public string RepoUrl { get; set; }
        [JsonProperty("zipUrl")] public string ZipUrl { get; set; }
        [JsonProperty("branch")] public string Branch { get; set; }
        [JsonProperty("subPath")] public string SubPath { get; set; }
        [JsonProperty("isDownloaded")] public bool IsDownloaded { get; set; }
        [JsonProperty("isUserLocal")] public bool IsUserLocal { get; set; }
        [JsonProperty("isCatalogSkill")] public bool IsCatalogSkill { get; set; }
        [JsonProperty("sourceAgents")] public List<string> SourceAgents { get; set; } = new List<string>();
        [JsonProperty("referenceFiles")] public List<string> ReferenceFiles { get; set; } = new List<string>();
        [JsonProperty("isCore")] public bool IsCore { get; set; }
        [JsonProperty("isEnabled")] public bool IsEnabled { get; set; }
    }

    public class SepAgentTarget
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("skillsDirectory")] public string SkillsDirectory { get; set; }
    }

    public class SepApplyResult
    {
        [JsonProperty("enabledSkills")] public List<string> EnabledSkills { get; set; } = new List<string>();
        [JsonProperty("downloadedSkills")] public List<string> DownloadedSkills { get; set; } = new List<string>();
        [JsonProperty("deployedAgents")] public List<string> DeployedAgents { get; set; } = new List<string>();
        [JsonProperty("removedCount")] public int RemovedCount { get; set; }
        [JsonProperty("warnings")] public List<string> Warnings { get; set; } = new List<string>();
        [JsonProperty("errors")] public List<string> Errors { get; set; } = new List<string>();
    }

    /// <summary>
    /// Unified SEP skill store:
    /// - Dynamic cloud skills_catalog.json + cached offline fallback
    /// - Auto-discovery of ALL user local skills across all AI agents (safe vault + newest-wins)
    /// - Auto-detection of GitHub repo URLs (catalog, SKILL.md `repository:`, .git/config, or custom URL)
    /// - Rate-limit-free live skill update checks via raw.githubusercontent.com/VERSION and on-the-fly updates
    /// </summary>
    public static class SepSkillManager
    {
        private const string ManagedMarkerFile = ".sep-managed";

        private static readonly HttpClient Http = CreateHttpClient();
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Version, DateTime CheckedUtc)> RemoteVersionCache =
            new System.Collections.Concurrent.ConcurrentDictionary<string, (string, DateTime)>(StringComparer.OrdinalIgnoreCase);
        private static readonly TimeSpan VersionCacheTtl = TimeSpan.FromMinutes(10);

        private static HttpClient CreateHttpClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            try { c.DefaultRequestHeaders.UserAgent.ParseAdd($"RevitSEP/{SepConstants.ProtocolVersion}"); } catch { }
            return c;
        }

        // Built-in fallback catalog (extended dynamically by skills_catalog.json from GitHub + user CustomRemoteSkills)
        private static readonly List<SepRemoteSkillDef> BuiltinRemoteSkills = new List<SepRemoteSkillDef>
        {
            new SepRemoteSkillDef
            {
                Name = "revit-ios-families",
                DisplayTitle = "Семейства ИОС (ОВ / ВК / ЭОМ)",
                Category = "ИОС",
                Description = "Создание, параметризация и проверка инженерных семейств Revit (RFA): соединители, ADSK/ФОП, формулы, CSV size_lookup, каталоги TXT и светильники IES.",
                Repo = "MEP-Core/revit-ios-families",
                Branch = "main"
            },
            new SepRemoteSkillDef
            {
                Name = "revit-ios-modeling",
                DisplayTitle = "Моделирование и оформление ИОС",
                Category = "ИОС",
                Description = "Моделирование и оформление инженерных сетей (ОВ, ВК, ПТ, ТМ, ЭОМ, СС) в Revit по DWG/DXF: трассировка, аудит коннекторов/коллизий, листы, Форма 3 и спецификации ADSK.",
                Repo = "MEP-Core/revit-ios-modeling",
                Branch = "main"
            }
        };

        // Backwards-compatible alias
        public static Dictionary<string, SepRemoteSkillDef> RemoteCatalog => GetMergedRemoteCatalog(null);

        private static readonly Dictionary<string, (string Title, string Category)> KnownMeta =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["revit-sep"]                    = ("Ядро подключения Revit SEP", "Ядро"),
                ["revit-ios-families"]           = ("Семейства ИОС (ОВ / ВК / ЭОМ)", "ИОС"),
                ["revit-ios-modeling"]           = ("Моделирование и оформление ИОС", "ИОС"),
                ["revit-ar-families"]            = ("Архитектурные семейства АР", "АР"),
                ["teslabim-revit-panel-schemes"] = ("Teslabim — Схемы щитов", "Плагины"),
                ["teslabim-revit-cable-routes"]  = ("Teslabim — Кабельные трассы", "Плагины"),
            };

        private static readonly Regex GitHubOwnerRepoRegex = new Regex(
            @"(?:github\.com[:/]|api\.github\.com/repos/|raw\.githubusercontent\.com/)([A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ExtractGitHubOwnerRepo(string urlOrText)
        {
            if (string.IsNullOrWhiteSpace(urlOrText)) return null;
            var m = GitHubOwnerRepoRegex.Match(urlOrText);
            if (!m.Success) return null;
            string pair = m.Groups[1].Value.TrimEnd('/');
            if (pair.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                pair = pair.Substring(0, pair.Length - 4);
            // Exclude GitHub non-repo paths
            if (pair.StartsWith("login/", StringComparison.OrdinalIgnoreCase) ||
                pair.StartsWith("settings/", StringComparison.OrdinalIgnoreCase))
                return null;
            return pair;
        }

        /// <summary>
        /// Downloads the latest dynamic skills_catalog.json from GitHub and saves it to local cache.
        /// Silently preserves existing cache on network failure or while repository is private.
        /// </summary>
        public static async Task<int> RefreshRemoteCatalogAsync(SepConfig cfg = null)
        {
            cfg = cfg ?? SepConfig.Load();
            string url = cfg.SkillsCatalogUrl?.Trim();
            if (string.IsNullOrWhiteSpace(url)) return 0;

            try
            {
                string json;
                if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                    json = File.ReadAllText(new Uri(url).LocalPath, Encoding.UTF8);
                else if (File.Exists(url))
                    json = File.ReadAllText(url, Encoding.UTF8);
                else
                    json = await Http.GetStringAsync(url).ConfigureAwait(false);

                var parsed = ParseCatalogJson(json);
                if (parsed.Count > 0)
                {
                    Directory.CreateDirectory(SepConfig.GetRootDir());
                    File.WriteAllText(SepConfig.GetCatalogCachePath(), json, new UTF8Encoding(false));
                }
                return parsed.Count;
            }
            catch
            {
                return 0;
            }
        }

        public static Dictionary<string, SepRemoteSkillDef> GetMergedRemoteCatalog(SepConfig cfg)
        {
            var map = new Dictionary<string, SepRemoteSkillDef>(StringComparer.OrdinalIgnoreCase);

            // 1. Built-in defaults
            foreach (var d in BuiltinRemoteSkills)
            {
                var copy = CloneRemoteDef(d);
                copy.NormalizeUrls();
                map[copy.Name] = copy;
            }

            // 2. Cached cloud skills_catalog.json (overrides & adds newly published release skills!)
            string cachePath = SepConfig.GetCatalogCachePath();
            if (File.Exists(cachePath))
            {
                try
                {
                    foreach (var d in ParseCatalogJson(File.ReadAllText(cachePath, Encoding.UTF8)))
                    {
                        d.NormalizeUrls();
                        if (!string.IsNullOrWhiteSpace(d.Name)) map[d.Name] = d;
                    }
                }
                catch { }
            }

            // 3. User-added GitHub remote skills from config.json
            var activeCfg = cfg ?? SepConfig.Load();
            foreach (var d in (activeCfg.CustomRemoteSkills ?? new List<SepRemoteSkillDef>()))
            {
                if (d == null || string.IsNullOrWhiteSpace(d.Name)) continue;
                var copy = CloneRemoteDef(d);
                copy.NormalizeUrls();
                map[copy.Name] = copy;
            }

            return map;
        }

        private static List<SepRemoteSkillDef> ParseCatalogJson(string json)
        {
            var list = new List<SepRemoteSkillDef>();
            if (string.IsNullOrWhiteSpace(json)) return list;
            var obj = JObject.Parse(json);
            var arr = obj["skills"] as JArray;
            if (arr == null) return list;
            foreach (var item in arr)
            {
                var def = item.ToObject<SepRemoteSkillDef>();
                if (def != null && !string.IsNullOrWhiteSpace(def.Name))
                {
                    def.NormalizeUrls();
                    list.Add(def);
                }
            }
            return list;
        }

        private static SepRemoteSkillDef CloneRemoteDef(SepRemoteSkillDef d) => new SepRemoteSkillDef
        {
            Name = d.Name,
            DisplayTitle = d.DisplayTitle,
            Category = d.Category,
            Description = d.Description,
            Repo = d.Repo,
            Branch = d.Branch,
            SubPath = d.SubPath,
            RepoUrl = d.RepoUrl,
            ZipUrl = d.ZipUrl
        };

        public static List<SepAgentTarget> DetectAgentTargets()
        {
            var targets = new List<SepAgentTarget>();
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(home)) return targets;

            targets.Add(new SepAgentTarget
            {
                Name = ".agents",
                SkillsDirectory = Path.Combine(home, ".agents", "skills")
            });

            void AddIfRootExists(string agentName, string probeRel, string skillsRel)
            {
                string probe = Path.Combine(home, probeRel);
                if (Directory.Exists(probe))
                {
                    string skillsDir = Path.Combine(home, skillsRel);
                    if (!targets.Any(t => string.Equals(t.SkillsDirectory, skillsDir, StringComparison.OrdinalIgnoreCase)))
                        targets.Add(new SepAgentTarget { Name = agentName, SkillsDirectory = skillsDir });
                }
            }

            AddIfRootExists("Antigravity", Path.Combine(".gemini", "config"), Path.Combine(".gemini", "config", "skills"));
            AddIfRootExists("Gemini CLI",  Path.Combine(".gemini", "skills"), Path.Combine(".gemini", "skills"));
            AddIfRootExists("Claude Code", ".claude",                         Path.Combine(".claude", "skills"));
            AddIfRootExists("Codex",       ".codex",                          Path.Combine(".codex", "skills"));
            AddIfRootExists("Cursor",      ".cursor",                         Path.Combine(".cursor", "skills"));
            AddIfRootExists("Windsurf",    Path.Combine(".codeium", "windsurf"), Path.Combine(".codeium", "windsurf", "skills"));

            return targets;
        }

        public static void SeedCanonicalStoreIfNeeded()
        {
            string canonical = SepConfig.GetCanonicalSkillsDir();
            Directory.CreateDirectory(canonical);

            // 1. Seed from machine-wide ProgramData install folder (bundled SEP core & official cache)
            string commonSkills = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "RevitSEP", "skills");
            if (Directory.Exists(commonSkills))
            {
                foreach (string dir in Directory.GetDirectories(commonSkills))
                    MirrorIfNewer(dir, canonical);
            }

            // 2. Discover & vault ALL valid skills (with SKILL.md) from every installed AI agent on this PC
            foreach (var agent in DetectAgentTargets())
            {
                if (!Directory.Exists(agent.SkillsDirectory)) continue;
                foreach (string dir in Directory.GetDirectories(agent.SkillsDirectory))
                    MirrorIfNewer(dir, canonical);
            }
        }

        private static void MirrorIfNewer(string srcDir, string canonicalRoot)
        {
            string skillMd = Path.Combine(srcDir, "SKILL.md");
            if (!File.Exists(skillMd)) return;

            string folderName = Path.GetFileName(srcDir);
            if (string.IsNullOrWhiteSpace(folderName) || folderName.StartsWith(".")) return;

            string dstDir = Path.Combine(canonicalRoot, folderName);
            if (string.Equals(
                Path.GetFullPath(srcDir).TrimEnd('\\'),
                Path.GetFullPath(dstDir).TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase))
                return;

            try
            {
                if (!Directory.Exists(dstDir) || !File.Exists(Path.Combine(dstDir, "SKILL.md")))
                {
                    CopyDirectory(srcDir, dstDir);
                }
                else
                {
                    var srcNewest = GetLatestWriteTimeUtc(srcDir);
                    var dstNewest = GetLatestWriteTimeUtc(dstDir);
                    if (srcNewest > dstNewest.AddSeconds(2))
                        CopyDirectory(srcDir, dstDir);
                }
            }
            catch { }
        }

        public static List<SepSkillInfo> ListCatalogSkills(SepConfig config = null, bool onlyEnabled = false)
        {
            SeedCanonicalStoreIfNeeded();
            var cfg = config ?? SepConfig.Load();
            var remoteMap = GetMergedRemoteCatalog(cfg);

            var enabledSet = new HashSet<string>(cfg.EnabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var disabledSet = new HashSet<string>(cfg.DisabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            if (cfg.RevitIntegrationEnabled)
            {
                enabledSet.Add("revit-sep");
                disabledSet.Remove("revit-sep");
            }
            else
            {
                enabledSet.Remove("revit-sep");
                disabledSet.Add("revit-sep");
            }

            bool configExists = File.Exists(SepConfig.GetConfigPath());
            var builtinNames = new HashSet<string>(BuiltinRemoteSkills.Select(b => b.Name), StringComparer.OrdinalIgnoreCase);

            // Track which skills are currently active in at least one agent directory on disk
            var activeAgentsByKey = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var agent in DetectAgentTargets())
            {
                if (!Directory.Exists(agent.SkillsDirectory)) continue;
                foreach (string dir in Directory.GetDirectories(agent.SkillsDirectory))
                {
                    string mdPath = Path.Combine(dir, "SKILL.md");
                    if (!File.Exists(mdPath)) continue;
                    string folder = Path.GetFileName(dir);
                    string parsedName = ExtractYamlField(File.ReadAllText(mdPath, Encoding.UTF8), "name") ?? folder;
                    foreach (var key in new[] { folder, parsedName }.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!activeAgentsByKey.TryGetValue(key, out var set))
                        {
                            set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            activeAgentsByKey[key] = set;
                        }
                        set.Add(agent.Name);
                    }
                }
            }

            var byName = new Dictionary<string, SepSkillInfo>(StringComparer.OrdinalIgnoreCase);

            bool ComputeEnabled(SepSkillInfo info)
            {
                if (info.IsCore) return cfg.RevitIntegrationEnabled;
                if (disabledSet.Contains(info.Name) || disabledSet.Contains(info.FolderName)) return false;
                if (enabledSet.Contains(info.Name) || enabledSet.Contains(info.FolderName)) return true;
                // Any newly discovered local skill already present in user's agent folder defaults to ON
                if (info.SourceAgents != null && info.SourceAgents.Count > 0) return true;
                // On first launch (no config.json yet), only the 2 built-in release skills default to ON;
                // newly added cloud catalog skills appear unchecked until user opts in!
                return !configExists && builtinNames.Contains(info.Name);
            }

            void AttachRemoteMeta(SepSkillInfo info)
            {
                if (remoteMap.TryGetValue(info.Name, out var rem) || remoteMap.TryGetValue(info.FolderName, out rem))
                {
                    info.RepoUrl = rem.RepoUrl;
                    info.ZipUrl = rem.ZipUrl;
                    info.Branch = rem.Branch;
                    info.SubPath = rem.SubPath;
                    info.IsCatalogSkill = true;
                    info.IsUserLocal = false;
                }
                else if (!string.IsNullOrWhiteSpace(info.RepoUrl))
                {
                    // Auto-detected GitHub repository inside user's own SKILL.md or .git/config!
                    string pair = ExtractGitHubOwnerRepo(info.RepoUrl);
                    if (!string.IsNullOrWhiteSpace(pair))
                    {
                        info.RepoUrl = $"https://github.com/{pair}";
                        info.Branch = string.IsNullOrWhiteSpace(info.Branch) ? "main" : info.Branch;
                        info.ZipUrl = $"https://github.com/{pair}/archive/refs/heads/{info.Branch}.zip";
                    }
                    info.IsUserLocal = !info.IsCore;
                }
                else
                {
                    info.IsUserLocal = !info.IsCore;
                }
            }

            // 1. Canonical vault (%LocalAppData%\RevitSEP\skills)
            string canonical = SepConfig.GetCanonicalSkillsDir();
            if (Directory.Exists(canonical))
            {
                foreach (string dir in Directory.GetDirectories(canonical).OrderBy(d => d))
                {
                    var info = ParseSkillDirectory(dir);
                    if (info == null) continue;
                    info.IsCore = string.Equals(info.Name, "revit-sep", StringComparison.OrdinalIgnoreCase);
                    info.IsDownloaded = true;
                    AttachRemoteMeta(info);

                    if (activeAgentsByKey.TryGetValue(info.Name, out var ags) || activeAgentsByKey.TryGetValue(info.FolderName, out ags))
                        info.SourceAgents = ags.OrderBy(a => a).ToList();

                    info.IsEnabled = ComputeEnabled(info);
                    byName[info.Name] = info;
                }
            }

            // 2. Cloud + built-in remote catalog entries (shown even before user downloads them!)
            foreach (var rem in remoteMap.Values)
            {
                if (byName.ContainsKey(rem.Name)) continue;
                var info = new SepSkillInfo
                {
                    Name = rem.Name,
                    FolderName = rem.Name,
                    DisplayTitle = string.IsNullOrWhiteSpace(rem.DisplayTitle) ? rem.Name : rem.DisplayTitle,
                    Category = string.IsNullOrWhiteSpace(rem.Category) ? "Свои" : rem.Category,
                    Version = "",
                    Description = rem.Description ?? "",
                    Directory = Path.Combine(canonical, rem.Name),
                    RepoUrl = rem.RepoUrl,
                    ZipUrl = rem.ZipUrl,
                    Branch = rem.Branch,
                    SubPath = rem.SubPath,
                    IsDownloaded = false,
                    IsCatalogSkill = true,
                    IsUserLocal = false,
                    IsCore = false
                };
                info.IsEnabled = ComputeEnabled(info);
                byName[rem.Name] = info;
            }

            // 3. Custom user-added local folders
            foreach (string customPath in (cfg.CustomSkillPaths ?? new List<string>()))
            {
                if (string.IsNullOrWhiteSpace(customPath) || !Directory.Exists(customPath)) continue;
                var info = ParseSkillDirectory(customPath);
                if (info == null || byName.ContainsKey(info.Name)) continue;
                info.IsCore = string.Equals(info.Name, "revit-sep", StringComparison.OrdinalIgnoreCase);
                info.IsDownloaded = true;
                AttachRemoteMeta(info);
                info.IsEnabled = ComputeEnabled(info);
                byName[info.Name] = info;
            }

            // 4. Optional SEP_SKILLS_DIR override
            string envDir = Environment.GetEnvironmentVariable("SEP_SKILLS_DIR");
            if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
            {
                foreach (string dir in Directory.GetDirectories(envDir))
                {
                    var info = ParseSkillDirectory(dir);
                    if (info == null || byName.ContainsKey(info.Name)) continue;
                    info.IsCore = string.Equals(info.Name, "revit-sep", StringComparison.OrdinalIgnoreCase);
                    info.IsDownloaded = true;
                    AttachRemoteMeta(info);
                    info.IsEnabled = ComputeEnabled(info);
                    byName[info.Name] = info;
                }
            }

            int CategoryRank(string cat) => cat switch
            {
                "Ядро" => 0,
                "ИОС" => 1,
                "АР" => 2,
                "Плагины" => 3,
                _ => 4
            };

            var ordered = byName.Values
                .OrderByDescending(s => s.IsCore)
                .ThenBy(s => CategoryRank(s.Category))
                .ThenBy(s => s.Category)
                .ThenBy(s => s.DisplayTitle)
                .ToList();

            if (onlyEnabled)
                ordered = ordered.Where(s => s.IsEnabled).ToList();

            return ordered;
        }

        /// <summary>
        /// Checks remote GitHub versions (via fast, rate-limit-free raw.githubusercontent.com/VERSION or SKILL.md)
        /// for every enabled/installed skill that has a known GitHub repository (from catalog, SKILL.md `repository:`,
        /// .git/config, or custom URL).
        /// </summary>
        public static async Task<List<SepSkillUpdateInfo>> CheckSkillUpdatesAsync(SepConfig cfg = null, bool forceRefresh = false)
        {
            cfg = cfg ?? SepConfig.Load();
            var catalog = ListCatalogSkills(cfg, onlyEnabled: false);
            var candidates = catalog
                .Where(s => !s.IsCore && s.IsDownloaded && s.IsEnabled && !string.IsNullOrWhiteSpace(s.RepoUrl))
                .ToList();

            var tasks = candidates.Select(async skill =>
            {
                var def = ToRemoteDef(skill);
                if (def == null || string.IsNullOrWhiteSpace(def.Repo)) return null;

                string remoteVer = await FetchRemoteSkillVersionAsync(def, timeoutMs: 4000, forceRefresh: forceRefresh).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(remoteVer)) return null;

                string localVer = (skill.Version ?? "").Trim().TrimStart('v', 'V');
                if (string.IsNullOrWhiteSpace(localVer) || CompareSemVer(remoteVer, localVer) > 0)
                {
                    return new SepSkillUpdateInfo
                    {
                        Name = skill.Name,
                        DisplayTitle = skill.DisplayTitle,
                        LocalVersion = string.IsNullOrWhiteSpace(localVer) ? "0.0.0" : localVer,
                        RemoteVersion = remoteVer,
                        RepoUrl = def.RepoUrl,
                        RemoteDef = def
                    };
                }
                return null;
            });

            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return results.Where(r => r != null).ToList();
        }

        private static async Task<string> FetchRemoteSkillVersionAsync(SepRemoteSkillDef def, int timeoutMs = 2500, bool forceRefresh = false)
        {
            def?.NormalizeUrls();
            string cacheKey = $"{def?.Repo}|{def?.Branch}|{def?.SubPath}";
            if (!forceRefresh && RemoteVersionCache.TryGetValue(cacheKey, out var cached) &&
                (DateTime.UtcNow - cached.CheckedUtc) < VersionCacheTtl)
            {
                return cached.Version;
            }

            using var cts = new System.Threading.CancellationTokenSource(timeoutMs);

            // 1. Fast path: raw VERSION file (~20 bytes, no GitHub API rate limit!)
            try
            {
                string verUrl = def.GetRawFileUrl("VERSION");
                if (!string.IsNullOrWhiteSpace(verUrl))
                {
                    using var resp = await Http.GetAsync(verUrl, cts.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string raw = (await resp.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().TrimStart('v', 'V');
                        if (Regex.IsMatch(raw, @"^\d+\.\d+(\.\d+)?"))
                        {
                            RemoteVersionCache[cacheKey] = (raw, DateTime.UtcNow);
                            return raw;
                        }
                    }
                }
            }
            catch { }

            // 2. Fallback: parse `version:` from raw SKILL.md frontmatter
            try
            {
                string mdUrl = def.GetRawFileUrl("SKILL.md");
                if (!string.IsNullOrWhiteSpace(mdUrl))
                {
                    using var resp = await Http.GetAsync(mdUrl, cts.Token).ConfigureAwait(false);
                    if (resp.IsSuccessStatusCode)
                    {
                        string md = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        string ver = ExtractYamlField(md, "version")?.Trim().TrimStart('v', 'V');
                        if (!string.IsNullOrWhiteSpace(ver) && Regex.IsMatch(ver, @"^\d+\.\d+(\.\d+)?"))
                        {
                            RemoteVersionCache[cacheKey] = (ver, DateTime.UtcNow);
                            return ver;
                        }
                    }
                }
            }
            catch { }

            return null;
        }

        /// <summary>
        /// Downloads fresh versions of outdated skills from GitHub and deploys ONLY those updated skills
        /// across all detected AI agents (never disables or touches other skills). Works on the fly without closing Revit.
        /// </summary>
        public static async Task<SepApplyResult> UpdateOutdatedSkillsAsync(
            List<SepSkillUpdateInfo> updates,
            SepConfig cfg = null,
            Action<string> onProgress = null)
        {
            var result = new SepApplyResult();
            var agents = DetectAgentTargets();
            string canonicalRoot = SepConfig.GetCanonicalSkillsDir();

            foreach (var upd in updates ?? new List<SepSkillUpdateInfo>())
            {
                try
                {
                    onProgress?.Invoke($"Обновление {upd.Name} → v{upd.RemoteVersion}...");
                    bool ok = await DownloadRemoteSkillAsync(upd.RemoteDef, onProgress).ConfigureAwait(false);
                    if (ok) result.DownloadedSkills.Add(upd.Name);
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{upd.Name}: {ex.Message}");
                }
            }

            if (result.DownloadedSkills.Count > 0)
            {
                onProgress?.Invoke("Обновление файлов скиллов у ИИ-агентов...");
                foreach (var agent in agents)
                {
                    try
                    {
                        Directory.CreateDirectory(agent.SkillsDirectory);
                        foreach (var skillName in result.DownloadedSkills)
                        {
                            string srcDir = Path.Combine(canonicalRoot, skillName);
                            string dstDir = Path.Combine(agent.SkillsDirectory, skillName);
                            if (Directory.Exists(srcDir) && File.Exists(Path.Combine(srcDir, "SKILL.md")))
                                CopyDirectory(srcDir, dstDir);
                        }
                        result.DeployedAgents.Add(agent.Name);
                    }
                    catch (Exception ex)
                    {
                        result.Errors.Add($"{agent.Name}: {ex.Message}");
                    }
                }
            }

            result.EnabledSkills = ListCatalogSkills(cfg ?? SepConfig.Load(), onlyEnabled: true).Select(s => s.Name).ToList();
            return result;
        }

        /// <summary>
        /// Imports a skill directly from a GitHub repository URL (e.g. https://github.com/MEP-Core/revit-ar-families),
        /// downloads it into the canonical vault, registers it in config.json so it auto-updates in the future, and enables it.
        /// </summary>
        public static async Task<SepSkillInfo> ImportFromGitHubUrlAsync(string repoUrl, SepConfig cfg, Action<string> onProgress = null)
        {
            string pair = ExtractGitHubOwnerRepo(repoUrl);
            if (string.IsNullOrWhiteSpace(pair))
                throw new ArgumentException("Укажите корректную ссылку на репозиторий GitHub (например, https://github.com/MEP-Core/revit-ar-families).");

            string repoName = pair.Split('/')[1];
            var def = new SepRemoteSkillDef
            {
                Name = repoName,
                Repo = pair,
                Branch = "main"
            };
            def.NormalizeUrls();

            // Try main branch first, fallback to master
            try
            {
                await DownloadRemoteSkillAsync(def, onProgress).ConfigureAwait(false);
            }
            catch
            {
                def.Branch = "master";
                def.ZipUrl = null;
                def.NormalizeUrls();
                await DownloadRemoteSkillAsync(def, onProgress).ConfigureAwait(false);
            }

            string canonicalDir = Path.Combine(SepConfig.GetCanonicalSkillsDir(), def.Name);
            var parsed = ParseSkillDirectory(canonicalDir)
                ?? throw new FileNotFoundException($"В репозитории {def.RepoUrl} не найден файл SKILL.md.");

            // If YAML name differs from repo folder name, align folder & def name
            def.Name = parsed.Name;
            def.DisplayTitle = parsed.DisplayTitle;
            def.Category = parsed.Category;
            def.Description = parsed.Description;

            cfg.CustomRemoteSkills.RemoveAll(r => string.Equals(r.Name, def.Name, StringComparison.OrdinalIgnoreCase));
            cfg.CustomRemoteSkills.Add(def);
            if (!cfg.EnabledSkills.Any(s => string.Equals(s, def.Name, StringComparison.OrdinalIgnoreCase)))
                cfg.EnabledSkills.Add(def.Name);
            cfg.DisabledSkills.RemoveAll(s => string.Equals(s, def.Name, StringComparison.OrdinalIgnoreCase));
            cfg.Save();

            parsed.RepoUrl = def.RepoUrl;
            parsed.ZipUrl = def.ZipUrl;
            parsed.Branch = def.Branch;
            parsed.IsEnabled = true;
            return parsed;
        }

        public static async Task<bool> DownloadRemoteSkillAsync(SepRemoteSkillDef remote, Action<string> onProgress = null)
        {
            if (remote == null) return false;
            remote.NormalizeUrls();
            if (string.IsNullOrWhiteSpace(remote.ZipUrl)) return false;

            string tempRoot = Path.Combine(Path.GetTempPath(), "RevitSEP_SkillDL_" + Guid.NewGuid().ToString("N"));
            string zipPath = Path.Combine(tempRoot, remote.Name + ".zip");
            string extractDir = Path.Combine(tempRoot, "extract");

            try
            {
                Directory.CreateDirectory(tempRoot);
                onProgress?.Invoke($"Скачивание {remote.Name} с GitHub...");

                byte[] bytes = await Http.GetByteArrayAsync(remote.ZipUrl).ConfigureAwait(false);
                File.WriteAllBytes(zipPath, bytes);

                ZipFile.ExtractToDirectory(zipPath, extractDir);

                string skillSourceRoot = FindSkillMdRoot(extractDir, remote.SubPath);
                if (string.IsNullOrWhiteSpace(skillSourceRoot))
                    throw new FileNotFoundException($"В репозитории {remote.RepoUrl} не найден файл SKILL.md.");

                string canonicalDir = Path.Combine(SepConfig.GetCanonicalSkillsDir(), remote.Name);
                string stagingDir = canonicalDir + ".staging";
                if (Directory.Exists(stagingDir)) Directory.Delete(stagingDir, true);

                CopySkillFilesOnly(skillSourceRoot, stagingDir);

                if (Directory.Exists(canonicalDir)) Directory.Delete(canonicalDir, true);
                Directory.Move(stagingDir, canonicalDir);
                return true;
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
        }

        public static SepApplyResult ApplySelection(SepConfig cfg, bool downloadFromGitHub = true, Action<string> onProgress = null)
            => ApplySelectionAsync(cfg, downloadFromGitHub, onProgress).GetAwaiter().GetResult();

        public static async Task<SepApplyResult> ApplySelectionAsync(
            SepConfig cfg,
            bool downloadFromGitHub = true,
            Action<string> onProgress = null)
        {
            SeedCanonicalStoreIfNeeded();

            bool isFirstRun = !File.Exists(SepConfig.GetConfigPath());
            var preCatalog = ListCatalogSkills(cfg, onlyEnabled: false);

            var enabledSet = new HashSet<string>(cfg.EnabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            var disabledSet = new HashSet<string>(cfg.DisabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            if (isFirstRun && enabledSet.Count <= 1 && disabledSet.Count == 0)
            {
                foreach (var s in preCatalog.Where(s => s.IsEnabled))
                    enabledSet.Add(s.Name);
            }
            if (cfg.RevitIntegrationEnabled)
            {
                enabledSet.Add("revit-sep");
                disabledSet.Remove("revit-sep");
            }
            else
            {
                enabledSet.Remove("revit-sep");
                disabledSet.Add("revit-sep");
            }

            foreach (var s in preCatalog)
            {
                if (!enabledSet.Contains(s.Name))
                    disabledSet.Add(s.Name);
                else
                    disabledSet.Remove(s.Name);
            }

            cfg.EnabledSkills = enabledSet.OrderBy(s => s == "revit-sep" ? "" : s).ToList();
            cfg.DisabledSkills = disabledSet.OrderBy(s => s).ToList();
            cfg.Save();

            var result = new SepApplyResult();

            // 1. Fast version check first: ONLY download from GitHub if the skill is missing locally OR a newer version is available!
            if (downloadFromGitHub)
            {
                var remoteCandidates = preCatalog
                    .Where(s => !s.IsCore && enabledSet.Contains(s.Name) && !string.IsNullOrWhiteSpace(s.ZipUrl))
                    .ToList();

                if (remoteCandidates.Count > 0)
                {
                    onProgress?.Invoke("Проверка версий скиллов...");

                    var checkTasks = remoteCandidates.Select(async skill =>
                    {
                        var remote = ToRemoteDef(skill);
                        if (remote == null) return (Skill: skill, Remote: (SepRemoteSkillDef)null, NeedDownload: false, RemoteVer: (string)null);

                        string localCache = Path.Combine(SepConfig.GetCanonicalSkillsDir(), skill.FolderName ?? skill.Name, "SKILL.md");
                        bool hasLocal = skill.IsDownloaded && File.Exists(localCache);
                        if (!hasLocal)
                            return (Skill: skill, Remote: remote, NeedDownload: true, RemoteVer: (string)null);

                        string remoteVer = await FetchRemoteSkillVersionAsync(remote, timeoutMs: 2500, forceRefresh: false).ConfigureAwait(false);
                        if (string.IsNullOrWhiteSpace(remoteVer))
                            return (Skill: skill, Remote: remote, NeedDownload: false, RemoteVer: (string)null);

                        string localVer = (skill.Version ?? "").Trim().TrimStart('v', 'V');
                        bool isNewer = string.IsNullOrWhiteSpace(localVer) || CompareSemVer(remoteVer, localVer) > 0;
                        return (Skill: skill, Remote: remote, NeedDownload: isNewer, RemoteVer: remoteVer);
                    }).ToList();

                    var checks = await Task.WhenAll(checkTasks).ConfigureAwait(false);

                    foreach (var item in checks.Where(c => c.NeedDownload && c.Remote != null))
                    {
                        try
                        {
                            string verSuffix = string.IsNullOrWhiteSpace(item.RemoteVer) ? "" : $" v{item.RemoteVer}";
                            onProgress?.Invoke($"Обновление {item.Skill.Name}{verSuffix}...");
                            bool ok = await DownloadRemoteSkillAsync(item.Remote, onProgress).ConfigureAwait(false);
                            if (ok) result.DownloadedSkills.Add(item.Skill.Name);
                        }
                        catch (Exception ex)
                        {
                            string localCache = Path.Combine(SepConfig.GetCanonicalSkillsDir(), item.Skill.FolderName ?? item.Skill.Name, "SKILL.md");
                            if (File.Exists(localCache))
                                result.Warnings.Add($"{item.Skill.Name}: оффлайн-кэш ({ex.Message})");
                            else
                                result.Errors.Add($"Не удалось скачать {item.Skill.Name}: {ex.Message}");
                        }
                    }
                }
            }

            // 2. Reload catalog after downloads and deploy/clean across all detected AI agents
            onProgress?.Invoke("Раскладка скиллов по ИИ-агентам...");
            var catalog = ListCatalogSkills(cfg, onlyEnabled: false);
            var agents = DetectAgentTargets();
            result.EnabledSkills = catalog.Where(s => enabledSet.Contains(s.Name) && s.IsDownloaded).Select(s => s.Name).ToList();

            foreach (var agent in agents)
            {
                try
                {
                    Directory.CreateDirectory(agent.SkillsDirectory);
                    bool touched = false;

                    foreach (var skill in catalog)
                    {
                        string folderName = !string.IsNullOrWhiteSpace(skill.FolderName)
                            ? skill.FolderName
                            : Path.GetFileName(skill.Directory);
                        string targetDir = Path.Combine(agent.SkillsDirectory, folderName);

                        bool sameDir = string.Equals(
                            Path.GetFullPath(skill.Directory).TrimEnd('\\'),
                            Path.GetFullPath(targetDir).TrimEnd('\\'),
                            StringComparison.OrdinalIgnoreCase);
                        if (sameDir) continue;

                        if (enabledSet.Contains(skill.Name))
                        {
                            if (!Directory.Exists(skill.Directory) || !File.Exists(Path.Combine(skill.Directory, "SKILL.md")))
                                continue;
                            CopyDirectory(skill.Directory, targetDir);
                            string oldMarker = Path.Combine(targetDir, ManagedMarkerFile);
                            if (File.Exists(oldMarker)) try { File.Delete(oldMarker); } catch { }
                            touched = true;
                        }
                        else
                        {
                            if (Directory.Exists(targetDir))
                            {
                                string vaultBackup = Path.Combine(SepConfig.GetCanonicalSkillsDir(), folderName);
                                if (!File.Exists(Path.Combine(vaultBackup, "SKILL.md")) && File.Exists(Path.Combine(targetDir, "SKILL.md")))
                                    CopyDirectory(targetDir, vaultBackup);

                                if (File.Exists(Path.Combine(vaultBackup, "SKILL.md")) || !string.IsNullOrWhiteSpace(skill.ZipUrl))
                                {
                                    Directory.Delete(targetDir, true);
                                    result.RemovedCount++;
                                    touched = true;
                                }
                            }
                        }
                    }

                    if (touched || Directory.Exists(agent.SkillsDirectory))
                        result.DeployedAgents.Add(agent.Name);
                }
                catch (Exception ex)
                {
                    result.Errors.Add($"{agent.Name}: {ex.Message}");
                }
            }

            return result;
        }

        public static string ReadSkillFile(string skillName, string relativePath = null)
        {
            var all = ListCatalogSkills(onlyEnabled: false);
            var match = all.FirstOrDefault(s =>
                string.Equals(s.Name, skillName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s.FolderName, skillName, StringComparison.OrdinalIgnoreCase));

            if (match == null || !Directory.Exists(match.Directory))
                throw new DirectoryNotFoundException($"Skill '{skillName}' not found locally. Enable it in SEP Tray or run 'sep setup-agent'.");

            string rel = string.IsNullOrWhiteSpace(relativePath) ? "SKILL.md" : relativePath.Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(Path.Combine(match.Directory, rel));
            string fullDir = Path.GetFullPath(match.Directory);
            if (!fullPath.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                throw new UnauthorizedAccessException("Path traversal outside skill directory is not allowed.");
            if (!File.Exists(fullPath))
                throw new FileNotFoundException($"File '{rel}' not found in skill '{skillName}'.");

            return File.ReadAllText(fullPath, Encoding.UTF8);
        }

        public static SepSkillInfo ImportCustomSkill(string folderPath, SepConfig cfg)
        {
            if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
                throw new DirectoryNotFoundException("Указанная папка не существует.");

            var info = ParseSkillDirectory(folderPath);
            if (info == null)
                throw new FileNotFoundException("В выбранной папке не найден файл SKILL.md.");

            string canonicalTarget = Path.Combine(SepConfig.GetCanonicalSkillsDir(), Path.GetFileName(folderPath));
            if (!string.Equals(Path.GetFullPath(folderPath).TrimEnd('\\'), Path.GetFullPath(canonicalTarget).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                CopyDirectory(folderPath, canonicalTarget);
                info.Directory = canonicalTarget;
            }

            if (!cfg.EnabledSkills.Any(s => string.Equals(s, info.Name, StringComparison.OrdinalIgnoreCase)))
                cfg.EnabledSkills.Add(info.Name);
            cfg.DisabledSkills.RemoveAll(s => string.Equals(s, info.Name, StringComparison.OrdinalIgnoreCase));
            cfg.Save();
            info.IsEnabled = true;
            info.IsDownloaded = true;
            return info;
        }

        public static SepSkillInfo ParseSkillDirectory(string dir)
        {
            string skillMd = Path.Combine(dir, "SKILL.md");
            if (!File.Exists(skillMd)) return null;

            string text = File.ReadAllText(skillMd, Encoding.UTF8);
            string folder = Path.GetFileName(dir);
            string name = ExtractYamlField(text, "name") ?? folder;
            string version = ExtractYamlField(text, "version") ?? "";
            if (string.IsNullOrWhiteSpace(version))
            {
                string verFile = Path.Combine(dir, "VERSION");
                if (File.Exists(verFile)) version = File.ReadAllText(verFile, Encoding.UTF8).Trim().TrimStart('v', 'V');
            }
            string desc = ExtractYamlBlock(text, "description") ?? "";

            // Auto-detect GitHub repository from YAML frontmatter (`repository:` / `repo:` / `source:`) or `.git/config`
            string detectedRepo = ExtractYamlField(text, "repository")
                ?? ExtractYamlField(text, "repo")
                ?? ExtractYamlField(text, "source");
            string detectedBranch = ExtractYamlField(text, "branch") ?? "main";
            if (string.IsNullOrWhiteSpace(detectedRepo))
                detectedRepo = DetectGitRemoteUrl(dir);
            if (string.IsNullOrWhiteSpace(detectedRepo))
                detectedRepo = DetectGitHubUpdateUrlInBody(text);

            string pair = ExtractGitHubOwnerRepo(detectedRepo);

            var refs = new List<string>();
            string refsDir = Path.Combine(dir, "references");
            if (Directory.Exists(refsDir))
            {
                refs.AddRange(Directory.GetFiles(refsDir, "*.md")
                    .Select(f => "references/" + Path.GetFileName(f))
                    .OrderBy(x => x));
            }

            string title;
            string category;
            if (KnownMeta.TryGetValue(name, out var meta) || KnownMeta.TryGetValue(folder, out meta))
            {
                title = meta.Title;
                category = meta.Category;
            }
            else
            {
                title = ExtractMarkdownHeading(text) ?? name;
                if (name.IndexOf("ios", StringComparison.OrdinalIgnoreCase) >= 0) category = "ИОС";
                else if (name.IndexOf("-ar-", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("revit-ar", StringComparison.OrdinalIgnoreCase) >= 0) category = "АР";
                else if (name.IndexOf("teslabim", StringComparison.OrdinalIgnoreCase) >= 0) category = "Плагины";
                else category = "Свои";
            }

            return new SepSkillInfo
            {
                Name = name,
                FolderName = folder,
                DisplayTitle = title,
                Category = category,
                Version = version,
                Description = desc,
                Directory = dir,
                RepoUrl = pair != null ? $"https://github.com/{pair}" : null,
                ZipUrl = pair != null ? $"https://github.com/{pair}/archive/refs/heads/{detectedBranch}.zip" : null,
                Branch = detectedBranch,
                ReferenceFiles = refs,
                IsCore = string.Equals(name, "revit-sep", StringComparison.OrdinalIgnoreCase),
                IsDownloaded = true
            };
        }

        private static SepRemoteSkillDef ToRemoteDef(SepSkillInfo skill)
        {
            string pair = ExtractGitHubOwnerRepo(skill.RepoUrl ?? skill.ZipUrl);
            if (string.IsNullOrWhiteSpace(pair)) return null;
            var def = new SepRemoteSkillDef
            {
                Name = !string.IsNullOrWhiteSpace(skill.FolderName) ? skill.FolderName : skill.Name,
                DisplayTitle = skill.DisplayTitle,
                Category = skill.Category,
                Description = skill.Description,
                Repo = pair,
                Branch = string.IsNullOrWhiteSpace(skill.Branch) ? "main" : skill.Branch,
                SubPath = skill.SubPath,
                RepoUrl = skill.RepoUrl,
                ZipUrl = skill.ZipUrl
            };
            def.NormalizeUrls();
            return def;
        }

        private static string DetectGitRemoteUrl(string skillDir)
        {
            try
            {
                string gitCfg = Path.Combine(skillDir, ".git", "config");
                if (!File.Exists(gitCfg)) return null;
                string txt = File.ReadAllText(gitCfg, Encoding.UTF8);
                var m = Regex.Match(txt, @"(?m)^\s*url\s*=\s*(.+?)\s*$");
                return m.Success ? m.Groups[1].Value.Trim() : null;
            }
            catch { return null; }
        }

        private static string DetectGitHubUpdateUrlInBody(string skillMdText)
        {
            if (string.IsNullOrWhiteSpace(skillMdText)) return null;
            var m = Regex.Match(skillMdText, @"https://(?:api\.github\.com/repos|raw\.githubusercontent\.com)/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+/(?:releases/latest|main/VERSION)", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }

        public static int CompareSemVer(string a, string b)
        {
            int[] ParseParts(string v) => (v ?? "0")
                .TrimStart('v', 'V')
                .Split('.', '-', '+')
                .Take(3)
                .Select(p => int.TryParse(p, out int n) ? n : 0)
                .ToArray();

            var pa = ParseParts(a);
            var pb = ParseParts(b);
            for (int i = 0; i < 3; i++)
            {
                int va = i < pa.Length ? pa[i] : 0;
                int vb = i < pb.Length ? pb[i] : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        private static string ExtractMarkdownHeading(string md)
        {
            string body = Regex.Replace(md, @"\A---\s*\r?\n.*?\r?\n---\s*", "", RegexOptions.Singleline);
            var m = Regex.Match(body, @"(?m)^#\s+(.+?)\s*$");
            if (!m.Success) return null;
            string h = m.Groups[1].Value.Trim().Replace("`", "");
            if (h.Length > 48) h = h.Substring(0, 45).TrimEnd() + "...";
            return string.IsNullOrWhiteSpace(h) ? null : h;
        }

        private static DateTime GetLatestWriteTimeUtc(string dir)
        {
            DateTime max = DateTime.MinValue;
            try
            {
                foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                {
                    if (Path.GetFileName(f).StartsWith(".")) continue;
                    var t = File.GetLastWriteTimeUtc(f);
                    if (t > max) max = t;
                }
            }
            catch { }
            return max;
        }

        private static string FindSkillMdRoot(string extractDir, string subPath = null)
        {
            if (!string.IsNullOrWhiteSpace(subPath))
            {
                string subNorm = subPath.Trim('/', '\\').Replace('/', Path.DirectorySeparatorChar);
                foreach (string top in Directory.GetDirectories(extractDir))
                {
                    string cand = Path.Combine(top, subNorm);
                    if (File.Exists(Path.Combine(cand, "SKILL.md"))) return cand;
                }
            }
            if (File.Exists(Path.Combine(extractDir, "SKILL.md"))) return extractDir;
            foreach (string sub in Directory.GetDirectories(extractDir))
            {
                if (File.Exists(Path.Combine(sub, "SKILL.md"))) return sub;
            }
            var found = Directory.GetFiles(extractDir, "SKILL.md", SearchOption.AllDirectories).FirstOrDefault();
            return found != null ? Path.GetDirectoryName(found) : null;
        }

        private static void CopySkillFilesOnly(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string fn = Path.GetFileName(file);
                if (fn.StartsWith(".") || string.Equals(fn, "LICENSE", StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(file, Path.Combine(targetDir, fn), overwrite: true);
            }
            foreach (string sub in Directory.GetDirectories(sourceDir))
            {
                string subName = Path.GetFileName(sub);
                if (subName.StartsWith(".")) continue;
                CopyDirectory(sub, Path.Combine(targetDir, subName));
            }
        }

        private static void CopyDirectory(string sourceDir, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string fileName = Path.GetFileName(file);
                if (string.Equals(fileName, ManagedMarkerFile, StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(file, Path.Combine(targetDir, fileName), overwrite: true);
            }
            foreach (string sub in Directory.GetDirectories(sourceDir))
            {
                string subName = Path.GetFileName(sub);
                if (subName.StartsWith(".")) continue;
                CopyDirectory(sub, Path.Combine(targetDir, subName));
            }
        }

        private static string ExtractYamlField(string md, string key)
        {
            var m = Regex.Match(md, $@"(?m)^{Regex.Escape(key)}:\s*(.+?)\s*$");
            return m.Success ? m.Groups[1].Value.Trim().Trim('"', '\'') : null;
        }

        private static string ExtractYamlBlock(string md, string key)
        {
            var fm = Regex.Match(md, @"\A---\s*\r?\n(.*?)\r?\n---", RegexOptions.Singleline);
            if (!fm.Success) return null;
            string yaml = fm.Groups[1].Value;
            var lines = yaml.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].StartsWith(key + ":", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = lines[i].Substring(key.Length + 1).Trim();
                    if (rest != ">-" && rest != "|" && rest != ">" && !string.IsNullOrEmpty(rest))
                        return rest.Trim('"', '\'');
                    var sb = new StringBuilder();
                    for (int j = i + 1; j < lines.Length; j++)
                    {
                        if (lines[j].StartsWith("  ") || lines[j].StartsWith("\t"))
                            sb.Append(lines[j].Trim()).Append(' ');
                        else
                            break;
                    }
                    return sb.ToString().Trim();
                }
            }
            return null;
        }
    }
}

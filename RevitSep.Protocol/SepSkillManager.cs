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

namespace RevitSep.Protocol
{
    public class SepRemoteSkillDef
    {
        public string Name { get; set; }
        public string DisplayTitle { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string RepoUrl { get; set; }
        public string ZipUrl { get; set; }
    }

    public class SepSkillInfo
    {
        [JsonProperty("name")] public string Name { get; set; }
        [JsonProperty("displayTitle")] public string DisplayTitle { get; set; }
        [JsonProperty("category")] public string Category { get; set; }
        [JsonProperty("version")] public string Version { get; set; }
        [JsonProperty("description")] public string Description { get; set; }
        [JsonProperty("directory")] public string Directory { get; set; }
        [JsonProperty("repoUrl")] public string RepoUrl { get; set; }
        [JsonProperty("zipUrl")] public string ZipUrl { get; set; }
        [JsonProperty("isDownloaded")] public bool IsDownloaded { get; set; }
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
    /// Unified SEP skill store, GitHub repository downloader, and automatic multi-agent deployment engine.
    /// Shared by both sep.exe (CLI/MCP) and RevitSep.Tray.exe (Tray Hub).
    /// </summary>
    public static class SepSkillManager
    {
        private const string ManagedMarkerFile = ".sep-managed";

        private static readonly HttpClient Http = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            try { c.DefaultRequestHeaders.UserAgent.ParseAdd($"RevitSEP/{SepConstants.ProtocolVersion}"); } catch { }
            return c;
        }

        private static readonly HashSet<string> NonSepSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "shared-memory-gdrive",
            "sync-skills-gdrive"
        };

        private static readonly HashSet<string> ReleaseSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "revit-sep",
            "revit-ios-families",
            "revit-ios-modeling"
        };

        // Official GitHub repositories for release skills (downloaded fresh on "ОК" / sep setup-agent)
        public static readonly Dictionary<string, SepRemoteSkillDef> RemoteCatalog =
            new Dictionary<string, SepRemoteSkillDef>(StringComparer.OrdinalIgnoreCase)
            {
                ["revit-ios-families"] = new SepRemoteSkillDef
                {
                    Name = "revit-ios-families",
                    DisplayTitle = "Семейства ИОС (ОВ / ВК / ЭОМ)",
                    Category = "ИОС",
                    Description = "Создание, параметризация и проверка инженерных семейств Revit (RFA): соединители, ADSK/ФОП, формулы, CSV size_lookup, каталоги TXT и светильники IES.",
                    RepoUrl = "https://github.com/MEP-Core/revit-ios-families",
                    ZipUrl = "https://github.com/MEP-Core/revit-ios-families/archive/refs/heads/main.zip"
                },
                ["revit-ios-modeling"] = new SepRemoteSkillDef
                {
                    Name = "revit-ios-modeling",
                    DisplayTitle = "Моделирование и оформление ИОС",
                    Category = "ИОС",
                    Description = "Моделирование и оформление инженерных сетей (ОВ, ВК, ПТ, ТМ, ЭОМ, СС) в Revit по DWG/DXF: трассировка, аудит коннекторов/коллизий, листы, Форма 3 и спецификации ADSK.",
                    RepoUrl = "https://github.com/MEP-Core/revit-ios-modeling",
                    ZipUrl = "https://github.com/MEP-Core/revit-ios-modeling/archive/refs/heads/main.zip"
                }
            };

        private static readonly Dictionary<string, (string Title, string Category)> KnownMeta =
            new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["revit-sep"]          = ("Ядро подключения Revit SEP", "Ядро"),
                ["revit-ios-families"] = ("Семейства ИОС (ОВ / ВК / ЭОМ)", "ИОС"),
                ["revit-ios-modeling"] = ("Моделирование и оформление ИОС", "ИОС"),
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

            foreach (var agent in DetectAgentTargets())
            {
                if (!Directory.Exists(agent.SkillsDirectory)) continue;
                foreach (string dir in Directory.GetDirectories(agent.SkillsDirectory))
                {
                    string folderName = Path.GetFileName(dir);
                    if (NonSepSkills.Contains(folderName)) continue;
                    if (!ReleaseSkills.Contains(folderName)) continue;
                    if (!File.Exists(Path.Combine(dir, "SKILL.md"))) continue;

                    string dst = Path.Combine(canonical, folderName);
                    if (!Directory.Exists(dst))
                    {
                        try { CopyDirectory(dir, dst); } catch { }
                    }
                    else
                    {
                        try
                        {
                            var srcTime = File.GetLastWriteTimeUtc(Path.Combine(dir, "SKILL.md"));
                            var dstTime = File.Exists(Path.Combine(dst, "SKILL.md"))
                                ? File.GetLastWriteTimeUtc(Path.Combine(dst, "SKILL.md"))
                                : DateTime.MinValue;
                            if (srcTime > dstTime.AddSeconds(2))
                                CopyDirectory(dir, dst);
                        }
                        catch { }
                    }
                }
            }
        }

        public static List<SepSkillInfo> ListCatalogSkills(SepConfig config = null, bool onlyEnabled = false)
        {
            SeedCanonicalStoreIfNeeded();
            var cfg = config ?? SepConfig.Load();
            var enabledSet = new HashSet<string>(cfg.EnabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            enabledSet.Add("revit-sep");

            bool configExists = File.Exists(SepConfig.GetConfigPath());
            var byName = new Dictionary<string, SepSkillInfo>(StringComparer.OrdinalIgnoreCase);

            // 1. Local canonical skills (%LocalAppData%\RevitSEP\skills)
            string canonical = SepConfig.GetCanonicalSkillsDir();
            if (Directory.Exists(canonical))
            {
                foreach (string dir in Directory.GetDirectories(canonical).OrderBy(d => d))
                {
                    var info = ParseSkillDirectory(dir);
                    if (info == null) continue;
                    info.IsCore = string.Equals(info.Name, "revit-sep", StringComparison.OrdinalIgnoreCase);
                    info.IsDownloaded = true;
                    info.IsEnabled = info.IsCore || (configExists ? enabledSet.Contains(info.Name) : true);
                    if (RemoteCatalog.TryGetValue(info.Name, out var rem))
                    {
                        info.RepoUrl = rem.RepoUrl;
                        info.ZipUrl = rem.ZipUrl;
                    }
                    byName[info.Name] = info;
                }
            }

            // 2. Built-in GitHub remote catalog entries (shown even before first download!)
            foreach (var rem in RemoteCatalog.Values)
            {
                if (byName.ContainsKey(rem.Name)) continue;
                byName[rem.Name] = new SepSkillInfo
                {
                    Name = rem.Name,
                    DisplayTitle = rem.DisplayTitle,
                    Category = rem.Category,
                    Version = "",
                    Description = rem.Description,
                    Directory = Path.Combine(canonical, rem.Name),
                    RepoUrl = rem.RepoUrl,
                    ZipUrl = rem.ZipUrl,
                    IsDownloaded = false,
                    IsCore = false,
                    IsEnabled = configExists ? enabledSet.Contains(rem.Name) : true
                };
            }

            // 3. Custom user-added skill folders
            foreach (string customPath in (cfg.CustomSkillPaths ?? new List<string>()))
            {
                if (string.IsNullOrWhiteSpace(customPath) || !Directory.Exists(customPath)) continue;
                var info = ParseSkillDirectory(customPath);
                if (info == null || byName.ContainsKey(info.Name)) continue;
                info.IsCore = string.Equals(info.Name, "revit-sep", StringComparison.OrdinalIgnoreCase);
                info.IsDownloaded = true;
                info.IsEnabled = info.IsCore || enabledSet.Contains(info.Name);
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
                    info.IsEnabled = info.IsCore || enabledSet.Contains(info.Name);
                    byName[info.Name] = info;
                }
            }

            var ordered = byName.Values
                .OrderByDescending(s => s.IsCore)
                .ThenBy(s => s.Category)
                .ThenBy(s => s.DisplayTitle)
                .ToList();

            if (onlyEnabled)
                ordered = ordered.Where(s => s.IsEnabled).ToList();

            return ordered;
        }

        /// <summary>
        /// Downloads the latest skill files directly from its GitHub repository archive (main.zip)
        /// into %LocalAppData%\RevitSEP\skills\<skillName>.
        /// </summary>
        public static async Task<bool> DownloadRemoteSkillAsync(SepRemoteSkillDef remote, Action<string> onProgress = null)
        {
            if (remote == null || string.IsNullOrWhiteSpace(remote.ZipUrl)) return false;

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

                // GitHub zip extracts into a single top-level folder like "<repo>-main"
                string skillSourceRoot = FindSkillMdRoot(extractDir);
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

        /// <summary>
        /// Downloads checked remote skills from GitHub, saves config.json, and automatically distributes
        /// enabled skills (while cleaning disabled ones) across all detected local AI agents.
        /// </summary>
        public static async Task<SepApplyResult> ApplySelectionAsync(
            SepConfig cfg,
            bool downloadFromGitHub = true,
            Action<string> onProgress = null)
        {
            SeedCanonicalStoreIfNeeded();

            bool isFirstRun = !File.Exists(SepConfig.GetConfigPath());
            var enabledSet = new HashSet<string>(cfg.EnabledSkills ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            if (isFirstRun && enabledSet.Count <= 1)
            {
                foreach (var s in ListCatalogSkills(cfg, onlyEnabled: false))
                    enabledSet.Add(s.Name);
            }
            enabledSet.Add("revit-sep");
            cfg.EnabledSkills = enabledSet.OrderBy(s => s == "revit-sep" ? "" : s).ToList();
            cfg.Save();

            var result = new SepApplyResult();

            // 1. Download/refresh selected remote skills directly from GitHub repositories!
            if (downloadFromGitHub)
            {
                foreach (var skillName in cfg.EnabledSkills)
                {
                    if (!RemoteCatalog.TryGetValue(skillName, out var remote)) continue;
                    try
                    {
                        bool ok = await DownloadRemoteSkillAsync(remote, onProgress).ConfigureAwait(false);
                        if (ok) result.DownloadedSkills.Add(skillName);
                    }
                    catch (Exception ex)
                    {
                        string localCache = Path.Combine(SepConfig.GetCanonicalSkillsDir(), skillName, "SKILL.md");
                        if (File.Exists(localCache))
                            result.Warnings.Add($"{skillName}: оффлайн-кэш ({ex.Message})");
                        else
                            result.Errors.Add($"Не удалось скачать {skillName}: {ex.Message}");
                    }
                }
            }

            // 2. Reload catalog after downloads and deploy to all detected AI agents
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
                        string folderName = Path.GetFileName(skill.Directory);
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
                            if (Directory.Exists(targetDir) && !NonSepSkills.Contains(folderName))
                            {
                                bool hasCanonicalBackup = Directory.Exists(Path.Combine(SepConfig.GetCanonicalSkillsDir(), folderName));
                                if (hasCanonicalBackup || RemoteCatalog.ContainsKey(folderName))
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
                string.Equals(Path.GetFileName(s.Directory), skillName, StringComparison.OrdinalIgnoreCase));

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

            var refs = new List<string>();
            string refsDir = Path.Combine(dir, "references");
            if (Directory.Exists(refsDir))
            {
                refs.AddRange(Directory.GetFiles(refsDir, "*.md")
                    .Select(f => "references/" + Path.GetFileName(f))
                    .OrderBy(x => x));
            }

            string title = name;
            string category = "Другое";
            if (KnownMeta.TryGetValue(name, out var meta) || KnownMeta.TryGetValue(folder, out meta))
            {
                title = meta.Title;
                category = meta.Category;
            }
            else if (name.IndexOf("ios", StringComparison.OrdinalIgnoreCase) >= 0) category = "ИОС";
            else if (name.IndexOf("ar", StringComparison.OrdinalIgnoreCase) >= 0) category = "АР";

            return new SepSkillInfo
            {
                Name = name,
                DisplayTitle = title,
                Category = category,
                Version = version,
                Description = desc,
                Directory = dir,
                ReferenceFiles = refs,
                IsCore = string.Equals(name, "revit-sep", StringComparison.OrdinalIgnoreCase),
                IsDownloaded = true
            };
        }

        private static string FindSkillMdRoot(string extractDir)
        {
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

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using RevitSep.Protocol;

namespace RevitSep.Tray
{
    public class UpdateCheckResult
    {
        public bool IsUpdateAvailable { get; set; }
        public string CurrentVersion { get; set; }
        public string LatestVersion { get; set; }
        public string DownloadUrl { get; set; }
        public string ReleaseUrl { get; set; }
        public string Notes { get; set; }
        public string Sha256 { get; set; }
        public string StatusMessage { get; set; }
        public bool HasError { get; set; }
    }

    public static class UpdateService
    {
        private const string AutoStartRegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AutoStartValueName = "RevitSepTray";

        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(12)
        };

        static UpdateService()
        {
            try { Http.DefaultRequestHeaders.UserAgent.ParseAdd($"RevitSEP-Tray/{SepConstants.ProtocolVersion}"); } catch { }
        }

        public static bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, false))
                {
                    var val = key?.GetValue(AutoStartValueName) as string;
                    return !string.IsNullOrWhiteSpace(val);
                }
            }
            catch { return false; }
        }

        public static void SetAutoStart(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(AutoStartRegPath, true)
                    ?? Registry.CurrentUser.CreateSubKey(AutoStartRegPath))
                {
                    if (enabled)
                    {
                        string exe = Environment.ProcessPath;
                        if (!string.IsNullOrWhiteSpace(exe))
                            key.SetValue(AutoStartValueName, $"\"{exe}\" --minimized");
                    }
                    else
                    {
                        key.DeleteValue(AutoStartValueName, false);
                    }
                }
            }
            catch { }
        }

        public static async Task<UpdateCheckResult> CheckForUpdatesAsync(SepConfig cfg)
        {
            string current = SepConstants.ProtocolVersion;
            string url = cfg?.UpdateManifestUrl?.Trim();

            if (string.IsNullOrWhiteSpace(url))
            {
                return new UpdateCheckResult
                {
                    IsUpdateAvailable = false,
                    CurrentVersion = current,
                    LatestVersion = current,
                    StatusMessage = $"Установлена актуальная версия v{current}"
                };
            }

            try
            {
                string json;
                if (url.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                {
                    string localPath = new Uri(url).LocalPath;
                    json = File.ReadAllText(localPath, Encoding.UTF8);
                }
                else if (File.Exists(url))
                {
                    json = File.ReadAllText(url, Encoding.UTF8);
                }
                else
                {
                    json = await Http.GetStringAsync(url);
                }

                var manifest = ParseManifest(json);
                if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
                {
                    return new UpdateCheckResult
                    {
                        CurrentVersion = current,
                        HasError = true,
                        StatusMessage = "Некорректный формат манифеста обновлений"
                    };
                }

                string cleanLatest = manifest.Version.TrimStart('v', 'V').Trim();
                bool isNewer = CompareSemVer(cleanLatest, current) > 0;

                if (cfg != null)
                {
                    cfg.LastCheckedUtc = DateTime.UtcNow;
                    cfg.Save();
                }

                return new UpdateCheckResult
                {
                    IsUpdateAvailable = isNewer,
                    CurrentVersion = current,
                    LatestVersion = cleanLatest,
                    DownloadUrl = manifest.DownloadUrl,
                    ReleaseUrl = manifest.ReleaseUrl,
                    Notes = manifest.Notes,
                    Sha256 = manifest.Sha256,
                    StatusMessage = isNewer
                        ? $"Доступна новая версия v{cleanLatest}"
                        : $"Установлена актуальная версия v{current}"
                };
            }
            catch (Exception ex)
            {
                return new UpdateCheckResult
                {
                    CurrentVersion = current,
                    HasError = true,
                    StatusMessage = $"Не удалось проверить обновления: {ex.Message}"
                };
            }
        }

        public static int GetRunningRevitCount()
        {
            try { return Process.GetProcessesByName("Revit").Length; }
            catch { return 0; }
        }

        public static async Task<(bool Ok, string Message)> DownloadAndLaunchInstallerAsync(UpdateCheckResult update, Action<string> onProgress = null)
        {
            if (string.IsNullOrWhiteSpace(update.DownloadUrl))
            {
                if (!string.IsNullOrWhiteSpace(update.ReleaseUrl))
                {
                    Process.Start(new ProcessStartInfo { FileName = update.ReleaseUrl, UseShellExecute = true });
                    return (true, "Открыта страница загрузки релиза");
                }
                return (false, "В манифесте не указана ссылка на установщик.");
            }

            try
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "RevitSEP_Update");
                Directory.CreateDirectory(tempDir);
                string dstExe = Path.Combine(tempDir, $"RevitSEP_Setup_v{update.LatestVersion}.exe");

                onProgress?.Invoke($"Загрузка v{update.LatestVersion}...");
                if (File.Exists(update.DownloadUrl))
                {
                    File.Copy(update.DownloadUrl, dstExe, true);
                }
                else if (update.DownloadUrl.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(new Uri(update.DownloadUrl).LocalPath, dstExe, true);
                }
                else
                {
                    using var resp = await Http.GetAsync(update.DownloadUrl);
                    resp.EnsureSuccessStatusCode();
                    await using var fs = File.Create(dstExe);
                    await resp.Content.CopyToAsync(fs);
                }

                if (!string.IsNullOrWhiteSpace(update.Sha256))
                {
                    onProgress?.Invoke("Проверка SHA-256...");
                    string actual = ComputeSha256(dstExe);
                    if (!string.Equals(actual, update.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                        return (false, "Контрольная сумма SHA-256 установщика не совпала.");
                }

                onProgress?.Invoke("Запуск установщика...");
                Process.Start(new ProcessStartInfo
                {
                    FileName = dstExe,
                    Arguments = "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS",
                    UseShellExecute = true
                });
                return (true, "Установщик запущен");
            }
            catch (Exception ex)
            {
                return (false, $"Ошибка обновления: {ex.Message}");
            }
        }

        private static SepUpdateManifest ParseManifest(string json)
        {
            var obj = JObject.Parse(json);
            // Support GitHub Releases API format automatically
            if (obj["tag_name"] != null)
            {
                string tag = obj["tag_name"]?.ToString();
                string body = obj["body"]?.ToString();
                string htmlUrl = obj["html_url"]?.ToString();
                string exeUrl = obj["assets"]?
                    .FirstOrDefault(a => (a["name"]?.ToString() ?? "").EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    ?["browser_download_url"]?.ToString();

                return new SepUpdateManifest
                {
                    Version = tag,
                    DownloadUrl = exeUrl,
                    ReleaseUrl = htmlUrl,
                    Notes = body
                };
            }
            return obj.ToObject<SepUpdateManifest>();
        }

        public static int CompareSemVer(string a, string b)
        {
            int[] ParseParts(string v) => (v ?? "0")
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

        private static string ComputeSha256(string filePath)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(filePath);
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using RevitSep.Protocol;

namespace SepCli
{
    public sealed class RevitProcessStatus
    {
        public int ProcessId { get; set; }
        public string RevitVersion { get; set; }
        public string ExecutablePath { get; set; }
        public string MainWindowTitle { get; set; }
        public bool IsSepConnected { get; set; }
        public string UiState { get; set; }
        public string ActiveDocumentTitle { get; set; }
        public List<string> BlockingDialogs { get; set; } = new List<string>();
    }

    /// <summary>
    /// Monitors Revit processes, detects blocking startup/security dialogs (including sequential popups),
    /// and waits cleanly until all requested Revit instances register their SEP Named Pipe.
    /// </summary>
    public static class SepProcessMonitor
    {
        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        private static readonly Regex GuidMonitorRegex = new Regex(@"^[0-9a-fA-F-]{36}Monitor$", RegexOptions.Compiled);
        private static readonly Regex RevitYearRegex = new Regex(@"Revit\s+(20\d{2})", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<RevitProcessStatus> InspectRunningRevits()
        {
            var sepByPid = SepTransport.DiscoverInstances().ToDictionary(i => i.ProcessId, i => i);
            var procs = Process.GetProcessesByName("Revit");
            var pidSet = new HashSet<int>(procs.Select(p => p.Id));
            var dialogsByPid = CollectBlockingDialogs(pidSet);

            var result = new List<RevitProcessStatus>();
            foreach (var p in procs)
            {
                try
                {
                    string exePath = null;
                    try { exePath = p.MainModule?.FileName; } catch { }

                    sepByPid.TryGetValue(p.Id, out var sepInst);
                    string ver = sepInst?.RevitVersion ?? ExtractYear(exePath) ?? ExtractYear(p.MainWindowTitle) ?? "unknown";

                    dialogsByPid.TryGetValue(p.Id, out var dialogs);
                    result.Add(new RevitProcessStatus
                    {
                        ProcessId = p.Id,
                        RevitVersion = ver,
                        ExecutablePath = exePath,
                        MainWindowTitle = SafeTitle(p),
                        IsSepConnected = sepInst != null,
                        UiState = sepInst?.UiState ?? (dialogs != null && dialogs.Count > 0 ? "WaitingForDialog" : "Starting"),
                        ActiveDocumentTitle = sepInst?.ActiveDocumentTitle,
                        BlockingDialogs = dialogs ?? new List<string>()
                    });
                }
                catch { }
                finally { p.Dispose(); }
            }

            return result.OrderBy(r => r.RevitVersion).ThenBy(r => r.ProcessId).ToList();
        }

        public static async Task<List<SepInstanceInfo>> LaunchOrWaitAsync(
            IEnumerable<string> versions,
            int timeoutSeconds = 600,
            bool launchMissing = true)
        {
            var targetYears = versions
                .SelectMany(v => (v ?? "").Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(v => new string(v.Where(char.IsDigit).ToArray()))
                .Where(y => y.Length == 4)
                .Distinct()
                .ToList();

            if (targetYears.Count == 0)
                throw new ArgumentException("Specify at least one Revit version (e.g. 2023 or 2023,2024,2025).");

            if (launchMissing)
            {
                var running = InspectRunningRevits();
                foreach (var year in targetYears)
                {
                    bool alreadyRunning = running.Any(r => r.RevitVersion == year);
                    if (alreadyRunning)
                    {
                        LogProgress($"[EXISTS] Revit {year} already running (PID {running.First(r => r.RevitVersion == year).ProcessId})");
                        continue;
                    }

                    string exe = FindRevitExe(year)
                                 ?? throw new FileNotFoundException($"Revit {year} executable not found on this machine.");

                    var proc = Process.Start(new ProcessStartInfo
                    {
                        FileName = exe,
                        UseShellExecute = true
                    });
                    LogProgress($"[LAUNCHED] Revit {year} (PID {proc?.Id}) -> {exe}");
                }
            }

            var deadline = DateTime.UtcNow.AddSeconds(Math.Max(15, timeoutSeconds));
            var readyMap = new Dictionary<string, SepInstanceInfo>();
            var lastDialogsByPid = new Dictionary<int, string>();
            var lastDialogHeartbeat = DateTime.UtcNow;

            while (DateTime.UtcNow < deadline)
            {
                var sepInstances = SepTransport.DiscoverInstances();
                foreach (var year in targetYears)
                {
                    if (readyMap.ContainsKey(year)) continue;
                    var match = sepInstances.FirstOrDefault(i => i.RevitVersion == year && !string.Equals(i.UiState, "Busy", StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        readyMap[year] = match;
                        LogProgress($"[READY] Revit {year} (PID {match.ProcessId}) -> {match.PipeName} (uiState={match.UiState})");
                    }
                }

                if (readyMap.Count == targetYears.Count)
                {
                    return targetYears.Select(y => readyMap[y]).ToList();
                }

                // Inspect visible blocking dialogs for still-booting versions (handles sequential popups!)
                var running = InspectRunningRevits();
                var pendingYears = new HashSet<string>(targetYears.Where(y => !readyMap.ContainsKey(y)));
                bool anyDialogNow = false;

                foreach (var r in running.Where(r => pendingYears.Contains(r.RevitVersion) || r.RevitVersion == "unknown"))
                {
                    string sig = string.Join(" | ", r.BlockingDialogs);
                    lastDialogsByPid.TryGetValue(r.ProcessId, out string prevSig);

                    if (!string.IsNullOrEmpty(sig))
                    {
                        anyDialogNow = true;
                        if (sig != prevSig)
                        {
                            LogProgress($"[DIALOG] Revit {r.RevitVersion} (PID {r.ProcessId}): {sig}");
                            lastDialogsByPid[r.ProcessId] = sig;
                            lastDialogHeartbeat = DateTime.UtcNow;
                        }
                    }
                    else if (!string.IsNullOrEmpty(prevSig))
                    {
                        LogProgress($"[DIALOG_CLOSED] Revit {r.RevitVersion} (PID {r.ProcessId}): {prevSig}");
                        lastDialogsByPid[r.ProcessId] = "";
                    }
                }

                if (anyDialogNow && (DateTime.UtcNow - lastDialogHeartbeat).TotalSeconds >= 25)
                {
                    var active = running
                        .Where(r => pendingYears.Contains(r.RevitVersion) && r.BlockingDialogs.Count > 0)
                        .Select(r => $"Revit {r.RevitVersion} (PID {r.ProcessId}): {string.Join(", ", r.BlockingDialogs)}");
                    LogProgress($"[WAITING_DIALOG] Still waiting for user confirmation: {string.Join("; ", active)}");
                    lastDialogHeartbeat = DateTime.UtcNow;
                }

                await Task.Delay(1000);
            }

            var missing = targetYears.Where(y => !readyMap.ContainsKey(y)).ToList();
            var finalState = InspectRunningRevits().Where(r => missing.Contains(r.RevitVersion)).ToList();
            string diag = string.Join("; ", finalState.Select(r =>
                $"Revit {r.RevitVersion} (PID {r.ProcessId}, dialogs=[{string.Join(", ", r.BlockingDialogs)}])"));
            throw new TimeoutException($"Timed out after {timeoutSeconds}s waiting for Revit [{string.Join(", ", missing)}]. State: {diag}");
        }

        public static string FindRevitExe(string year)
        {
            foreach (var root in new[] { @"C:\Program Files\Autodesk", @"D:\Program Files\Autodesk", @"E:\Program Files\Autodesk" })
            {
                string candidate = Path.Combine(root, $"Revit {year}", "Revit.exe");
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        private static Dictionary<int, List<string>> CollectBlockingDialogs(HashSet<int> revitPids)
        {
            var map = new Dictionary<int, List<string>>();
            if (revitPids.Count == 0) return map;

            EnumWindows((hWnd, lParam) =>
            {
                try
                {
                    if (!IsWindowVisible(hWnd)) return true;
                    GetWindowThreadProcessId(hWnd, out uint pid);
                    if (!revitPids.Contains((int)pid)) return true;

                    var sbTitle = new StringBuilder(256);
                    GetWindowText(hWnd, sbTitle, sbTitle.Capacity);
                    string title = sbTitle.ToString().Trim();
                    if (string.IsNullOrEmpty(title)) return true;

                    // Ignore main Revit frame, splash screens, and internal Autodesk Monitor helper windows
                    if (title.StartsWith("Autodesk Revit", StringComparison.OrdinalIgnoreCase)) return true;
                    if (title.IndexOf("Splash", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (GuidMonitorRegex.IsMatch(title)) return true;
                    if (title.Equals("Default IME", StringComparison.OrdinalIgnoreCase) ||
                        title.Equals("MSCTFIME UI", StringComparison.OrdinalIgnoreCase) ||
                        title.Equals("GDI+ Window", StringComparison.OrdinalIgnoreCase)) return true;

                    var sbClass = new StringBuilder(128);
                    GetClassName(hWnd, sbClass, sbClass.Capacity);
                    string cls = sbClass.ToString();

                    // Filter out splash/tooltip/floating chrome unless it is a dialog or has a clear title
                    if (cls.Contains("Splash") || cls.Contains("Tooltip") || cls.Contains("tooltips_class")) return true;

                    if (!map.TryGetValue((int)pid, out var list))
                    {
                        list = new List<string>();
                        map[(int)pid] = list;
                    }
                    if (!list.Contains(title)) list.Add(title);
                }
                catch { }
                return true;
            }, IntPtr.Zero);

            return map;
        }

        private static string ExtractYear(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var m = RevitYearRegex.Match(text);
            return m.Success ? m.Groups[1].Value : null;
        }

        private static string SafeTitle(Process p)
        {
            try { return p.MainWindowTitle; } catch { return ""; }
        }

        private static void LogProgress(string msg)
        {
            Console.Error.WriteLine($"{DateTime.Now:HH:mm:ss} {msg}");
            Console.Error.Flush();
        }
    }
}

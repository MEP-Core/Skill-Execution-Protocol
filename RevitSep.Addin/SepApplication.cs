using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using Newtonsoft.Json;
using RevitSep.Protocol;

namespace RevitSep.Addin
{
    public class SepApplication : IExternalApplication
    {
        public static SepApplication Instance { get; private set; }
        public static SepPipeServer PipeServer { get; private set; }
        public static SepExternalEventHandler EventHandler { get; private set; }
        public static ExternalEvent ExternalEvent { get; private set; }
        public static DateTime StartTimeUtc { get; private set; }
        public static long ExecutedScriptsCount;

        private string _registryFilePath;
        private string _revitVersion;
        private string _revitBuild;
        private string _pipeName;
        private DateTime _lastHeartbeatWriteUtc = DateTime.MinValue;
        private DateTime _lastConfigWriteUtc = DateTime.MinValue;
        private volatile bool _integrationPaused;
        private Timer _fallbackTimer;
        private volatile string _lastDocTitle;
        private volatile string _lastDocPath;
        private volatile bool _lastIsFamily;
        private volatile bool _lastIsOpen;
        private volatile string _uiState = "Ready";

        private static bool _resolverInstalled;

        static SepApplication()
        {
            InstallAssemblyResolver();
        }

        public Result OnStartup(UIControlledApplication application)
        {
            try
            {
                return OnStartupCore(application);
            }
            catch (Exception ex)
            {
                LogStartupError(ex);
                throw;
            }
        }

        private Result OnStartupCore(UIControlledApplication application)
        {
            Instance = this;
            StartTimeUtc = DateTime.UtcNow;

            InstallAssemblyResolver();

            _revitVersion = application.ControlledApplication.VersionNumber;
            _revitBuild = application.ControlledApplication.VersionBuild;

            // Check user toggle in %LocalAppData%\RevitSEP\config.json (zero-UAC ON/OFF per Revit version)
            var startupCfg = SepConfig.Load();
            if (!startupCfg.IsRevitVersionEnabled(_revitVersion))
            {
                LogStartupInfo($"SEP integration is disabled for Revit {_revitVersion} in config.json — skipping load.");
                return Result.Succeeded;
            }
            try
            {
                string cfgPath = SepConfig.GetConfigPath();
                if (File.Exists(cfgPath)) _lastConfigWriteUtc = File.GetLastWriteTimeUtc(cfgPath);
            }
            catch { }

            int pid = Process.GetCurrentProcess().Id;
            _pipeName = SepConstants.GetPipeName(_revitVersion, pid);

            // Register native DockablePane (can be docked alongside Properties / Project Browser)
            try
            {
                application.RegisterDockablePane(SepDockablePane.PaneId, "SEP — Монитор ИИ", new SepDockablePane());
            }
            catch { }

            // Ribbon button that toggles the docked SEP Activity Pane
            try
            {
                string tabName = "SEP";
                try { application.CreateRibbonTab(tabName); } catch { }
                RibbonPanel panel = application.CreateRibbonPanel(tabName, "Skill-Execution Protocol");
                string asmPath = Assembly.GetExecutingAssembly().Location;
                var btnData = new PushButtonData("BtnSepPanel", "SEP\nПанель", asmPath, typeof(SepStatusCommand).FullName)
                {
                    ToolTip = $"Открыть панель мониторинга SEP v{SepConstants.ProtocolVersion}\nЖивой статус подключения модели и журнал действий ИИ."
                };
                try
                {
                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri("pack://application:,,,/RevitSep.Addin;component/Assets/sep_logo.jpg", UriKind.Absolute);
                    bmp.DecodePixelWidth = 32;
                    bmp.DecodePixelHeight = 32;
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    btnData.LargeImage = bmp;
                }
                catch { }
                panel.AddItem(btnData);
            }
            catch { }

            EventHandler = new SepExternalEventHandler(SetUiState);
            ExternalEvent = ExternalEvent.Create(EventHandler);

            PipeServer = new SepPipeServer(_pipeName, EventHandler, ExternalEvent);
            PipeServer.Start();

            // Pre-warm Roslyn compiler in background without blocking Revit startup
            SepRoslynEngine.WarmupInBackground();

            // Initialize live status bus
            PushBusStatus();
            SepActivityBus.AddInfo("Раннер SEP запущен", $"Revit {_revitVersion} готов к приёму команд от ИИ-агента.");

            // Write initial instance registry file
            string regDir = SepConstants.GetRegistryDirectory();
            Directory.CreateDirectory(regDir);
            _registryFilePath = Path.Combine(regDir, $"{pid}.json");
            WriteRegistryFile();

            application.Idling += OnIdling;
            _fallbackTimer = new Timer(_ => OnBackgroundTick(), null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));

            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            try { application.Idling -= OnIdling; } catch { }
            try { _fallbackTimer?.Dispose(); } catch { }
            try { PipeServer?.Stop(); } catch { }
            try
            {
                if (!string.IsNullOrEmpty(_registryFilePath) && File.Exists(_registryFilePath))
                    File.Delete(_registryFilePath);
            }
            catch { }
            return Result.Succeeded;
        }

        private void OnIdling(object sender, IdlingEventArgs e)
        {
            try
            {
                var uiapp = sender as UIApplication;
                var uidoc = uiapp?.ActiveUIDocument;
                var doc = uidoc?.Document;

                bool nowOpen = doc != null;
                string nowTitle = doc?.Title;
                string nowPath = doc?.PathName;
                bool nowFamily = doc?.IsFamilyDocument ?? false;

                bool changed = nowOpen != _lastIsOpen
                            || !string.Equals(nowTitle, _lastDocTitle, StringComparison.Ordinal)
                            || nowFamily != _lastIsFamily;

                _lastIsOpen = nowOpen;
                _lastDocTitle = nowTitle;
                _lastDocPath = nowPath;
                _lastIsFamily = nowFamily;

                if (changed)
                {
                    PushBusStatus();
                    WriteRegistryFile();
                }
                else if ((DateTime.UtcNow - _lastHeartbeatWriteUtc).TotalSeconds >= 3.0)
                {
                    WriteRegistryFile();
                }
            }
            catch { }
        }

        public void SetUiState(string state)
        {
            _uiState = state;
            PushBusStatus();
            WriteRegistryFile();
        }

        public void PushBusStatus()
        {
            SepActivityBus.UpdateStatus(s =>
            {
                s.IsRunning = !_integrationPaused;
                s.IsDocumentOpen = _lastIsOpen;
                s.IsFamilyDocument = _lastIsFamily;
                s.IsBusy = !_integrationPaused && string.Equals(_uiState, "Busy", StringComparison.OrdinalIgnoreCase);
                s.ActiveDocumentTitle = _lastDocTitle;
                s.RevitVersion = _revitVersion;
                s.ProcessId = Process.GetCurrentProcess().Id;
                s.PipeName = _integrationPaused ? null : _pipeName;
                s.CompletedCount = Interlocked.Read(ref ExecutedScriptsCount);
            });
        }

        private void OnBackgroundTick()
        {
            try
            {
                string cfgPath = SepConfig.GetConfigPath();
                if (File.Exists(cfgPath))
                {
                    DateTime mtime = File.GetLastWriteTimeUtc(cfgPath);
                    if (mtime != _lastConfigWriteUtc)
                    {
                        _lastConfigWriteUtc = mtime;
                        var cfg = SepConfig.Load();
                        bool shouldRun = cfg.IsRevitVersionEnabled(_revitVersion);
                        if (!shouldRun && !_integrationPaused)
                        {
                            _integrationPaused = true;
                            try { PipeServer?.Stop(); } catch { }
                            try { if (!string.IsNullOrEmpty(_registryFilePath) && File.Exists(_registryFilePath)) File.Delete(_registryFilePath); } catch { }
                            PushBusStatus();
                            SepActivityBus.AddInfo("Интеграция SEP отключена в трее", "Канал ИИ остановлен. После перезапуска Revit вкладка SEP скроется.");
                        }
                        else if (shouldRun && _integrationPaused)
                        {
                            _integrationPaused = false;
                            try { PipeServer?.Start(); } catch { }
                            WriteRegistryFile();
                            PushBusStatus();
                            SepActivityBus.AddInfo("Интеграция SEP включена", $"Revit {_revitVersion} снова готов к приёму команд от ИИ-агента.");
                        }
                    }
                }
            }
            catch { }

            if (!_integrationPaused && (DateTime.UtcNow - _lastHeartbeatWriteUtc).TotalSeconds >= 9.0)
                WriteRegistryFile();
        }

        public SepInstanceInfo GetCurrentInfo()
        {
            return new SepInstanceInfo
            {
                Protocol = SepConstants.ProtocolName,
                ProtocolVersion = SepConstants.ProtocolVersion,
                ProcessId = Process.GetCurrentProcess().Id,
                RevitVersion = _revitVersion,
                RevitBuild = _revitBuild,
                PipeName = _pipeName,
                ActiveDocumentTitle = _lastDocTitle,
                ActiveDocumentPath = _lastDocPath,
                IsFamilyDocument = _lastIsFamily,
                IsDocumentOpen = _lastIsOpen,
                UiState = _uiState,
                StartTimeUtc = StartTimeUtc,
                LastHeartbeatUtc = DateTime.UtcNow
            };
        }

        private void WriteRegistryFile()
        {
            try
            {
                if (_integrationPaused || string.IsNullOrEmpty(_registryFilePath)) return;
                _lastHeartbeatWriteUtc = DateTime.UtcNow;
                string json = JsonConvert.SerializeObject(GetCurrentInfo(), Formatting.Indented);
                string tmp = _registryFilePath + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(_registryFilePath)) File.Delete(_registryFilePath);
                File.Move(tmp, _registryFilePath);
            }
            catch { }
        }

        private static void LogStartupInfo(string message)
        {
            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RevitSEP", "logs");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "addin_startup.log");
                File.AppendAllText(logPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] INFO: {message}\r\n", new UTF8Encoding(false));
            }
            catch { }
        }

        private static void LogStartupError(Exception ex)
        {
            try
            {
                string logDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "RevitSEP", "logs");
                Directory.CreateDirectory(logDir);
                string logPath = Path.Combine(logDir, "addin_startup.log");
                string asmLoc = "";
                try { asmLoc = Assembly.GetExecutingAssembly().Location; } catch { }
                File.AppendAllText(logPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] Assembly={asmLoc}\r\n{ex}\r\n---\r\n",
                    new UTF8Encoding(false));
            }
            catch { }
        }

        private static void InstallAssemblyResolver()
        {
            if (_resolverInstalled) return;
            _resolverInstalled = true;
            string addinDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
            {
                try
                {
                    string shortName = new AssemblyName(args.Name).Name;
                    bool isOurs = shortName.StartsWith("RevitSep.", StringComparison.OrdinalIgnoreCase)
                               || shortName.StartsWith("Microsoft.CodeAnalysis", StringComparison.OrdinalIgnoreCase)
                               || shortName.StartsWith("ACadSharp", StringComparison.OrdinalIgnoreCase)
                               || shortName.StartsWith("CSUtilities", StringComparison.OrdinalIgnoreCase);
                    if (!isOurs) return null;

                    string candidate = Path.Combine(addinDir, shortName + ".dll");
                    if (File.Exists(candidate))
                        return Assembly.LoadFrom(candidate);
                }
                catch { }
                return null;
            };
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public class SepStatusCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            SepApplication.Instance?.PushBusStatus();
            var pane = commandData.Application.GetDockablePane(SepDockablePane.PaneId);
            if (pane != null)
            {
                if (pane.IsShown()) pane.Hide();
                else pane.Show();
            }
            return Result.Succeeded;
        }
    }
}

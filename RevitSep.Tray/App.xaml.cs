using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RevitSep.Protocol;
using Forms = System.Windows.Forms;

namespace RevitSep.Tray
{
    public partial class App : System.Windows.Application
    {
        private const string MutexName = "Local\\RevitSepTray_SingleInstance_v1";
        private const string ShowEventName = "Local\\RevitSepTray_ShowSignal_v1";

        private Mutex _instanceMutex;
        private EventWaitHandle _showSignal;
        private Forms.NotifyIcon _trayIcon;
        private Icon _normalIcon;
        private Icon _updateBadgeIcon;
        private TrayFlyoutWindow _flyout;
        private Forms.ToolStripMenuItem _autoStartItem;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Render-preview mode for automated visual QA (doesn't touch tray or mutex)
            int renderIdx = Array.FindIndex(e.Args, a => string.Equals(a, "--render-preview", StringComparison.OrdinalIgnoreCase));
            if (renderIdx >= 0 && renderIdx + 1 < e.Args.Length)
            {
                bool demoUpdate = e.Args.Any(a => a == "--demo-update");
                bool openMcpTab = e.Args.Any(a => string.Equals(a, "--tab-mcp", StringComparison.OrdinalIgnoreCase));
                bool demoBothMcp = e.Args.Any(a => string.Equals(a, "--demo-both-mcp", StringComparison.OrdinalIgnoreCase));
                RenderPreviewAndExit(e.Args[renderIdx + 1], demoUpdate, openMcpTab, demoBothMcp);
                return;
            }

            bool createdNew;
            _instanceMutex = new Mutex(true, MutexName, out createdNew);
            if (!createdNew)
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(ShowEventName);
                    evt.Set();
                }
                catch { }
                Shutdown();
                return;
            }

            _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
            StartShowSignalListener();

            bool startMinimized = e.Args.Any(a => string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

            _normalIcon = LoadEmbeddedIcon();
            _updateBadgeIcon = CreateBadgedIcon(_normalIcon);

            _flyout = new TrayFlyoutWindow();
            _flyout.BadgeStatusChanged += (hasUpdates, tipText) =>
            {
                if (_trayIcon != null)
                {
                    _trayIcon.Icon = hasUpdates ? _updateBadgeIcon : _normalIcon;
                    _trayIcon.Text = tipText.Length > 63 ? tipText.Substring(0, 63) : tipText;
                }
            };

            SetupTrayIcon();

            if (!startMinimized)
            {
                _flyout.ShowAtTray();
            }

            // Silent update check 3 seconds after launch
            var cfg = SepConfig.Load();
            if (cfg.CheckUpdatesOnStartup)
            {
                _ = CheckStartupUpdatesAsync();
            }
        }

        private void SetupTrayIcon()
        {
            var menu = new Forms.ContextMenuStrip();
            var openItem = new Forms.ToolStripMenuItem("Настроить SEP (скиллы и MCP)...");
            openItem.Font = new Font(openItem.Font, System.Drawing.FontStyle.Bold);
            openItem.Click += (_, _) => Dispatcher.Invoke(ToggleFlyout);

            var openMcpItem = new Forms.ToolStripMenuItem("Revit и MCP-серверы...");
            openMcpItem.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                _flyout.ShowAtTray();
                _flyout.SwitchTab("REVIT_MCP");
            });

            var updateItem = new Forms.ToolStripMenuItem("Проверить обновления");
            updateItem.Click += (_, _) => Dispatcher.Invoke(async () =>
            {
                _flyout.ShowAtTray();
                await _flyout.CheckUpdatesAsync(notifyIfUpToDate: true);
            });

            _autoStartItem = new Forms.ToolStripMenuItem("Запускать с Windows")
            {
                CheckOnClick = true,
                Checked = UpdateService.IsAutoStartEnabled()
            };
            _autoStartItem.Click += (_, _) =>
            {
                UpdateService.SetAutoStart(_autoStartItem.Checked);
                var cfg = SepConfig.Load();
                cfg.AutoStartWithWindows = _autoStartItem.Checked;
                cfg.Save();
            };

            var folderItem = new Forms.ToolStripMenuItem("Открыть папку скиллов");
            folderItem.Click += (_, _) =>
            {
                string dir = SepConfig.GetCanonicalSkillsDir();
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
            };

            var exitItem = new Forms.ToolStripMenuItem("Выход");
            exitItem.Click += (_, _) => Dispatcher.Invoke(Shutdown);

            menu.Items.Add(openItem);
            menu.Items.Add(openMcpItem);
            menu.Items.Add(updateItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(_autoStartItem);
            menu.Items.Add(folderItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            _trayIcon = new Forms.NotifyIcon
            {
                Icon = _normalIcon,
                Text = $"SEP v{SepConstants.ProtocolVersion} — Платформа скиллов",
                Visible = true,
                ContextMenuStrip = menu
            };

            _trayIcon.MouseClick += (_, args) =>
            {
                if (args.Button == Forms.MouseButtons.Left)
                    Dispatcher.Invoke(ToggleFlyout);
            };
            _trayIcon.BalloonTipClicked += (_, _) => Dispatcher.Invoke(() => _flyout.ShowAtTray());
        }

        private void ToggleFlyout()
        {
            if (_flyout.IsVisible)
            {
                _flyout.Hide();
            }
            else
            {
                if (_autoStartItem != null) _autoStartItem.Checked = UpdateService.IsAutoStartEnabled();
                _flyout.ShowAtTray();
            }
        }

        private async Task CheckStartupUpdatesAsync()
        {
            await Task.Delay(3000);
            var cfg = SepConfig.Load();
            await SepSkillManager.RefreshRemoteCatalogAsync(cfg);

            var platTask = UpdateService.CheckForUpdatesAsync(cfg);
            var skillTask = SepSkillManager.CheckSkillUpdatesAsync(cfg);
            await Task.WhenAll(platTask, skillTask);

            var platRes = platTask.Result;
            var skillUpds = skillTask.Result;

            Dispatcher.Invoke(() =>
            {
                if (platRes.IsUpdateAvailable) _flyout.ShowUpdateBanner(platRes);
                if (skillUpds.Count > 0) _flyout.ShowSkillUpdatesBanner(skillUpds);

                if (platRes.IsUpdateAvailable)
                {
                    _trayIcon?.ShowBalloonTip(
                        5000,
                        $"Доступна SEP v{platRes.LatestVersion}",
                        "Нажмите на уведомление, чтобы обновиться.",
                        Forms.ToolTipIcon.Info);
                }
                else if (skillUpds.Count > 0)
                {
                    string names = string.Join(", ", skillUpds.Select(u => $"{u.Name} v{u.RemoteVersion}"));
                    _trayIcon?.ShowBalloonTip(
                        5000,
                        "Доступны обновления скиллов SEP",
                        $"{names} — нажмите, чтобы обновить на лету.",
                        Forms.ToolTipIcon.Info);
                }
            });
        }

        private void StartShowSignalListener()
        {
            Task.Run(() =>
            {
                while (_showSignal != null)
                {
                    try
                    {
                        if (_showSignal.WaitOne())
                        {
                            Dispatcher.Invoke(() => _flyout?.ShowAtTray());
                        }
                    }
                    catch { break; }
                }
            });
        }

        private static Icon LoadEmbeddedIcon()
        {
            try
            {
                var asm = Assembly.GetExecutingAssembly();
                string resName = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("sep_logo.ico", StringComparison.OrdinalIgnoreCase));
                if (resName != null)
                {
                    using var stream = asm.GetManifestResourceStream(resName);
                    if (stream != null) return new Icon(stream);
                }
            }
            catch { }
            return SystemIcons.Application;
        }

        private static Icon CreateBadgedIcon(Icon baseIcon)
        {
            try
            {
                using var bmp = new Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawIcon(baseIcon, new Rectangle(0, 0, 32, 32));
                    using var border = new SolidBrush(System.Drawing.Color.FromArgb(14, 18, 25));
                    using var dot = new SolidBrush(System.Drawing.Color.FromArgb(242, 140, 40));
                    g.FillEllipse(border, 19, 1, 12, 12);
                    g.FillEllipse(dot, 21, 3, 8, 8);
                }
                IntPtr hIcon = bmp.GetHicon();
                return Icon.FromHandle(hIcon);
            }
            catch { return baseIcon; }
        }

        private void RenderPreviewAndExit(string outPath, bool demoUpdate, bool openMcpTab, bool demoBothMcp)
        {
            var win = new TrayFlyoutWindow();
            if (demoUpdate)
            {
                win.ShowUpdateBanner(new UpdateCheckResult
                {
                    IsUpdateAvailable = true,
                    CurrentVersion = SepConstants.ProtocolVersion,
                    LatestVersion = "1.1.0",
                    Notes = "Ускорен запуск Revit 2025, добавлен Revit 2022 и автообновление скиллов."
                });
                win.ShowSkillUpdatesBanner(new System.Collections.Generic.List<SepSkillUpdateInfo>
                {
                    new SepSkillUpdateInfo
                    {
                        Name = "revit-ios-families",
                        DisplayTitle = "Семейства ИОС",
                        LocalVersion = "1.1.0",
                        RemoteVersion = "1.2.0"
                    }
                });
            }
            if (demoBothMcp) win.DemoSelectBothMcpsForPreview();
            if (openMcpTab) win.SwitchTab("REVIT_MCP");
            win.ShowInTaskbar = false;
            win.Left = -2000;
            win.Top = -2000;
            win.Show();
            win.UpdateLayout();

            var root = win.Content as FrameworkElement;
            int w = (int)Math.Ceiling(win.ActualWidth * 1.5);
            int h = (int)Math.Ceiling(win.ActualHeight * 1.5);
            var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
            rtb.Render(root);

            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
            using (var fs = File.Create(outPath)) enc.Save(fs);

            win.Close();
            Shutdown();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); } } catch { }
            try { _showSignal?.Dispose(); _showSignal = null; } catch { }
            try { _instanceMutex?.ReleaseMutex(); _instanceMutex?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}

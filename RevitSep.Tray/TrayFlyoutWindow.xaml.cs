using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using RevitSep.Protocol;
using Color = System.Windows.Media.Color;
using MessageBox = System.Windows.MessageBox;

namespace RevitSep.Tray
{
    public class SkillItemViewModel : INotifyPropertyChanged
    {
        private bool _isEnabled;
        private bool _revitIntegrationEnabled = true;

        public string Name { get; set; }
        public string DisplayTitle { get; set; }
        public string Category { get; set; }
        public string Version { get; set; }
        public string RemoteVersion { get; set; }
        public bool HasUpdate { get; set; }
        public string Description { get; set; }
        public bool IsCore { get; set; }
        public bool IsRemote { get; set; }
        public bool IsUserLocal { get; set; }

        public bool RevitIntegrationEnabled
        {
            get => _revitIntegrationEnabled;
            set
            {
                if (_revitIntegrationEnabled == value) return;
                _revitIntegrationEnabled = value;
                if (IsCore)
                {
                    _isEnabled = value;
                    NotifyAllVisuals();
                }
            }
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                bool target = IsCore ? _revitIntegrationEnabled : value;
                if (_isEnabled == target) return;
                _isEnabled = target;
                NotifyAllVisuals();
            }
        }

        private void NotifyAllVisuals()
        {
            OnChanged(nameof(IsEnabled));
            OnChanged(nameof(CardBackground));
            OnChanged(nameof(CardBorderBrush));
            OnChanged(nameof(CheckBackground));
            OnChanged(nameof(CheckBorder));
            OnChanged(nameof(CheckMarkVisibility));
            OnChanged(nameof(TitleForeground));
            OnChanged(nameof(SourceBadgeText));
            OnChanged(nameof(SourceBadgeBg));
            OnChanged(nameof(SourceBadgeBorder));
            OnChanged(nameof(SourceBadgeFg));
            OnChanged(nameof(ShortDescription));
        }

        public string VersionLabel => HasUpdate && !string.IsNullOrWhiteSpace(RemoteVersion)
            ? (string.IsNullOrWhiteSpace(Version) ? $"→ v{RemoteVersion}" : $"v{Version} → v{RemoteVersion}")
            : (string.IsNullOrWhiteSpace(Version) ? "" : $"v{Version}");
        public Visibility VersionVisibility => string.IsNullOrWhiteSpace(VersionLabel) ? Visibility.Collapsed : Visibility.Visible;
        public Brush VersionBg => new SolidColorBrush(HasUpdate ? Color.FromRgb(46, 30, 14) : Color.FromRgb(30, 41, 59));
        public Brush VersionFg => new SolidColorBrush(HasUpdate ? Color.FromRgb(255, 177, 94) : Color.FromRgb(148, 163, 184));
        public FontWeight VersionWeight => HasUpdate ? FontWeights.SemiBold : FontWeights.Normal;
        public Visibility SourceBadgeVisibility => (IsCore || IsRemote || IsUserLocal) ? Visibility.Visible : Visibility.Collapsed;
        public string SourceBadgeText => IsCore ? (_revitIntegrationEnabled ? "Ядро" : "Revit ВЫКЛ") : (IsRemote ? "GitHub" : "Свой");
        public Brush SourceBadgeBg => new SolidColorBrush(
            IsCore ? (_revitIntegrationEnabled ? Color.FromRgb(38, 28, 18) : Color.FromRgb(30, 36, 48))
            : IsRemote ? Color.FromRgb(22, 34, 52)
            : Color.FromRgb(26, 33, 46));
        public Brush SourceBadgeBorder => new SolidColorBrush(
            IsCore ? (_revitIntegrationEnabled ? Color.FromRgb(107, 61, 20) : Color.FromRgb(58, 70, 90))
            : IsRemote ? Color.FromRgb(42, 74, 118)
            : Color.FromRgb(51, 65, 85));
        public Brush SourceBadgeFg => new SolidColorBrush(
            IsCore ? (_revitIntegrationEnabled ? Color.FromRgb(242, 140, 40) : Color.FromRgb(148, 163, 184))
            : IsRemote ? Color.FromRgb(96, 165, 250)
            : Color.FromRgb(148, 163, 184));
        public string ShortDescription => IsCore && !_revitIntegrationEnabled
            ? "Отключён вместе с интеграцией SEP в Revit (вкладка «Revit и MCP»)."
            : (string.IsNullOrWhiteSpace(Description) ? Name : Description);

        public Brush TitleForeground => new SolidColorBrush(IsCore && !_revitIntegrationEnabled ? Color.FromRgb(148, 163, 184) : Color.FromRgb(241, 245, 249));
        public Brush CardBackground => new SolidColorBrush(_isEnabled ? Color.FromRgb(25, 31, 44) : Color.FromRgb(20, 26, 37));
        public Brush CardBorderBrush => new SolidColorBrush(_isEnabled ? Color.FromRgb(125, 76, 32) : Color.FromRgb(35, 46, 66));
        public Brush CheckBackground => new SolidColorBrush(_isEnabled ? Color.FromRgb(242, 140, 40) : Color.FromRgb(14, 18, 25));
        public Brush CheckBorder => new SolidColorBrush(_isEnabled ? Color.FromRgb(242, 140, 40) : Color.FromRgb(64, 80, 108));
        public Visibility CheckMarkVisibility => _isEnabled ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public class McpServerViewModel : INotifyPropertyChanged
    {
        private bool _isEnabled;

        public SepMcpServerDef Model { get; set; }
        public bool InitialEnabled { get; set; }
        public bool ToggledByUser { get; set; }

        public string Id => Model.Id;
        public string DisplayName => string.IsNullOrWhiteSpace(Model.DisplayName) ? Model.Id : Model.DisplayName;
        public bool CanToggle => !Model.IsAddinOnly || Model.LinkedAddinWritable;
        public bool CanDelete => !string.Equals(Model.Source, "detected", StringComparison.OrdinalIgnoreCase)
                              && !string.Equals(Model.Source, "addin", StringComparison.OrdinalIgnoreCase);

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (!CanToggle) return;
                if (_isEnabled == value) return;
                _isEnabled = value;
                Model.Enabled = value;
                OnChanged(nameof(IsEnabled));
                OnChanged(nameof(CardBackground));
                OnChanged(nameof(CardBorderBrush));
                OnChanged(nameof(Subtitle));
            }
        }

        public string Subtitle
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Model.Description))
                {
                    if (ToggledByUser && !string.IsNullOrWhiteSpace(Model.LinkedAddinFile) && Model.LinkedAddinWritable)
                        return $"{Model.Description} · перезапустите Revit для плагина";
                    return Model.Description;
                }
                if (Model.IsHttp)
                    return $"HTTP · {Model.Url}";
                string cmdShort = string.IsNullOrWhiteSpace(Model.Command) ? "" : Path.GetFileName(Model.Command);
                string argsText = (Model.Args != null && Model.Args.Count > 0) ? " " + string.Join(" ", Model.Args) : "";
                return (cmdShort + argsText).Trim();
            }
        }

        public string VersionLabel => string.IsNullOrWhiteSpace(Model.Version) ? "" : $"v{Model.Version}";
        public Visibility VersionVisibility => string.IsNullOrWhiteSpace(Model.Version) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility DeleteVisibility => CanDelete ? Visibility.Visible : Visibility.Collapsed;

        public string SourceBadgeText => Model.Source switch
        {
            "detected" => "Авто",
            "addin"    => "Revit",
            "imported" => "Импорт",
            _          => "Свой"
        };

        public Brush SourceBadgeBg => new SolidColorBrush(Model.Source switch
        {
            "detected" => Color.FromRgb(16, 42, 28),
            "addin"    => Color.FromRgb(38, 28, 18),
            "imported" => Color.FromRgb(22, 34, 52),
            _          => Color.FromRgb(26, 33, 46)
        });

        public Brush SourceBadgeBorder => new SolidColorBrush(Model.Source switch
        {
            "detected" => Color.FromRgb(34, 110, 68),
            "addin"    => Color.FromRgb(107, 61, 20),
            "imported" => Color.FromRgb(42, 74, 118),
            _          => Color.FromRgb(51, 65, 85)
        });

        public Brush SourceBadgeFg => new SolidColorBrush(Model.Source switch
        {
            "detected" => Color.FromRgb(74, 222, 128),
            "addin"    => Color.FromRgb(242, 140, 40),
            "imported" => Color.FromRgb(96, 165, 250),
            _          => Color.FromRgb(148, 163, 184)
        });

        public Brush TitleForeground => new SolidColorBrush(CanToggle ? Color.FromRgb(241, 245, 249) : Color.FromRgb(148, 163, 184));
        public Brush CardBackground => new SolidColorBrush(_isEnabled ? Color.FromRgb(25, 31, 44) : Color.FromRgb(20, 26, 37));
        public Brush CardBorderBrush => new SolidColorBrush(_isEnabled ? Color.FromRgb(125, 76, 32) : Color.FromRgb(35, 46, 66));

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public partial class TrayFlyoutWindow : Window
    {
        private readonly List<SkillItemViewModel> _allSkills = new List<SkillItemViewModel>();
        private readonly ObservableCollection<SkillItemViewModel> _visibleSkills = new ObservableCollection<SkillItemViewModel>();
        private readonly ObservableCollection<McpServerViewModel> _mcpServers = new ObservableCollection<McpServerViewModel>();
        private List<SepRevitVersionStatus> _revitVersions = new List<SepRevitVersionStatus>();
        private List<SepMcpClientTarget> _mcpClients = new List<SepMcpClientTarget>();
        private readonly List<string> _pendingRemovedMcpIds = new List<string>();

        private SepConfig _config;
        private string _activeFilter = "ALL";
        private string _activeTab = "SKILLS";
        private bool _mcpAddJsonMode = true;
        private UpdateCheckResult _latestUpdate;
        private List<SepSkillUpdateInfo> _skillUpdates = new List<SepSkillUpdateInfo>();
        private bool _suppressDeactivate;

        public event Action<bool, string> BadgeStatusChanged;

        public TrayFlyoutWindow()
        {
            InitializeComponent();
            TxtVersion.Text = $"v{SepConstants.ProtocolVersion}";
            SkillsList.ItemsSource = _visibleSkills;
            McpServersList.ItemsSource = _mcpServers;
            ReloadData();
            SwitchTab("SKILLS");
        }

        public void SwitchTab(string tab)
        {
            _activeTab = tab;
            bool isSkills = tab == "SKILLS";
            SkillsTabPanel.Visibility = isSkills ? Visibility.Visible : Visibility.Collapsed;
            RevitMcpTabPanel.Visibility = isSkills ? Visibility.Collapsed : Visibility.Visible;

            ApplyTabStyle(BtnTabSkills, isSkills);
            ApplyTabStyle(BtnTabRevitMcp, !isSkills);
        }

        private static void ApplyTabStyle(Button btn, bool active)
        {
            btn.Background = new SolidColorBrush(active ? Color.FromRgb(38, 28, 18) : Colors.Transparent);
            btn.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(242, 140, 40) : Colors.Transparent);
            btn.Foreground = new SolidColorBrush(active ? Color.FromRgb(255, 177, 94) : Color.FromRgb(148, 163, 184));
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium;
        }

        public void ReloadData()
        {
            _config = SepConfig.Load();
            _pendingRemovedMcpIds.Clear();
            ChkAutoStart.IsChecked = UpdateService.IsAutoStartEnabled();

            // 1. Skills
            var updMap = (_skillUpdates ?? new List<SepSkillUpdateInfo>())
                .ToDictionary(u => u.Name, u => u, StringComparer.OrdinalIgnoreCase);

            _allSkills.Clear();
            foreach (var s in SepSkillManager.ListCatalogSkills(_config, onlyEnabled: false))
            {
                updMap.TryGetValue(s.Name, out var upd);
                _allSkills.Add(new SkillItemViewModel
                {
                    Name = s.Name,
                    DisplayTitle = s.DisplayTitle,
                    Category = s.Category,
                    Version = s.Version,
                    RemoteVersion = upd?.RemoteVersion,
                    HasUpdate = upd != null,
                    Description = s.Description,
                    IsCore = s.IsCore,
                    IsRemote = !string.IsNullOrWhiteSpace(s.ZipUrl),
                    IsUserLocal = s.IsUserLocal,
                    RevitIntegrationEnabled = _config.RevitIntegrationEnabled,
                    IsEnabled = s.IsEnabled
                });
            }

            RebuildFilterBar();
            ApplyFilter(_activeFilter);

            // 2. Revit Integration
            ChkSepRevit.IsChecked = _config.RevitIntegrationEnabled;
            _revitVersions = SepMcpManager.DetectRevitVersions(_config);
            UpdateRevitToggleVisuals();
            RebuildRevitVersionChips();

            // 3. Unified Multi-MCP List (detected local MCPs + imported from clients + universal XML *MCP*.addin!)
            _mcpServers.Clear();
            foreach (var srv in SepMcpManager.DiscoverAndMergeServers(_config))
            {
                _mcpServers.Add(new McpServerViewModel
                {
                    Model = srv,
                    InitialEnabled = srv.Enabled,
                    IsEnabled = srv.Enabled
                });
            }
            EmptyMcpHint.Visibility = _mcpServers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            _mcpClients = SepMcpManager.DetectMcpClientTargets(_config);
            RebuildMcpClientsBar();

            UpdateTabLabels();
            UpdateFooterSummary();
        }

        private void UpdateRevitToggleVisuals()
        {
            bool on = ChkSepRevit.IsChecked == true;
            TxtSepRevitState.Text = on ? "ВКЛ" : "ВЫКЛ";
            TxtSepRevitState.Foreground = new SolidColorBrush(on ? Color.FromRgb(74, 222, 128) : Color.FromRgb(148, 163, 184));
            SepRevitStateBadge.Background = new SolidColorBrush(on ? Color.FromRgb(16, 42, 28) : Color.FromRgb(30, 36, 48));
            SepRevitCard.Background = new SolidColorBrush(on ? Color.FromRgb(25, 31, 44) : Color.FromRgb(20, 26, 37));
            SepRevitCard.BorderBrush = new SolidColorBrush(on ? Color.FromRgb(125, 76, 32) : Color.FromRgb(35, 46, 66));
            TxtSepRevitSub.Text = on
                ? "Прямое управление Revit через скиллы, док-панель и CLI"
                : "Отключён · предметные скиллы продолжают работать с выбранным MCP";
            RevitVersionsRow.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RebuildRevitVersionChips()
        {
            RevitVersionChips.Children.Clear();
            var ghostStyle = FindResource("GhostBtn") as Style;
            var shown = _revitVersions.Where(v => v.IsInstalled || v.HasSepAddin).ToList();
            if (shown.Count == 0) shown = _revitVersions;

            foreach (var v in shown)
            {
                string label = v.IsRunning ? $"● {v.Year}" : v.Year;
                var btn = new Button
                {
                    Content = label,
                    Tag = v.Year,
                    Style = ghostStyle,
                    Padding = new Thickness(9, 3, 9, 3),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 5, 4),
                    ToolTip = v.IsRunning
                        ? $"Revit {v.Year} запущен — переключение сработает сразу (пауза/запуск канала)"
                        : $"Revit {v.Year} — клик включает или отключает SEP для этой версии"
                };
                StyleChipButton(btn, v.IsSelected);
                btn.Click += RevitVersionChip_Click;
                RevitVersionChips.Children.Add(btn);
            }
        }

        private void RebuildMcpClientsBar()
        {
            McpClientsBar.Children.Clear();
            if (_mcpClients.Count == 0)
            {
                McpClientsBar.Children.Add(new TextBlock
                {
                    Text = "ИИ-клиенты пока не обнаружены",
                    Foreground = new SolidColorBrush(Color.FromRgb(100, 116, 139)),
                    FontSize = 10.5
                });
                return;
            }

            var ghostStyle = FindResource("GhostBtn") as Style;
            foreach (var client in _mcpClients)
            {
                var btn = new Button
                {
                    Content = client.Name,
                    Tag = client.Name,
                    Style = ghostStyle,
                    Padding = new Thickness(8, 3, 8, 3),
                    FontSize = 10.5,
                    Margin = new Thickness(0, 0, 5, 4),
                    ToolTip = client.ConfigPath
                };
                StyleChipButton(btn, client.IsEnabled);
                btn.Click += McpClientChip_Click;
                McpClientsBar.Children.Add(btn);
            }
        }

        private static void StyleChipButton(Button btn, bool active)
        {
            btn.Background = new SolidColorBrush(active ? Color.FromRgb(42, 30, 18) : Color.FromRgb(21, 28, 40));
            btn.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(242, 140, 40) : Color.FromRgb(37, 50, 71));
            btn.Foreground = new SolidColorBrush(active ? Color.FromRgb(255, 177, 94) : Color.FromRgb(148, 163, 184));
        }

        private void RebuildFilterBar()
        {
            FilterBar.Children.Clear();
            var categories = _allSkills
                .Where(s => !s.IsCore && !string.IsNullOrWhiteSpace(s.Category))
                .Select(s => s.Category)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var chips = new List<(string Label, string Tag)> { ("Все", "ALL") };
            foreach (var cat in categories)
                chips.Add((cat, cat));

            if (_activeFilter != "ALL" && !categories.Any(c => string.Equals(c, _activeFilter, StringComparison.OrdinalIgnoreCase)))
                _activeFilter = "ALL";

            var ghostStyle = FindResource("GhostBtn") as Style;
            foreach (var (label, tag) in chips)
            {
                var btn = new Button
                {
                    Content = label,
                    Tag = tag,
                    Style = ghostStyle,
                    Margin = new Thickness(0, 0, 5, 4)
                };
                btn.Click += FilterBtn_Click;
                FilterBar.Children.Add(btn);
            }
        }

        public void ShowAtTray()
        {
            ReloadData();
            PositionNearTray();
            Show();
            Activate();
        }

        public void PositionNearTray()
        {
            var wa = SystemParameters.WorkArea;
            Left = wa.Right - Width - 10;
            Top = wa.Bottom - Height - 10;
        }

        public void ShowUpdateBanner(UpdateCheckResult res)
        {
            _latestUpdate = res;
            if (res != null && res.IsUpdateAvailable)
            {
                TxtUpdateTitle.Text = $"Доступна SEP v{res.LatestVersion}";
                TxtUpdateNotes.Text = string.IsNullOrWhiteSpace(res.Notes)
                    ? "Новые улучшения плагина, CLI и скиллов."
                    : res.Notes.Replace("\r", " ").Replace("\n", " ").Trim();
                TxtUpdateProgress.Visibility = Visibility.Collapsed;
                BtnInstallUpdate.IsEnabled = true;
                UpdateBanner.Visibility = Visibility.Visible;
            }
            else
            {
                UpdateBanner.Visibility = Visibility.Collapsed;
            }
            EmitBadgeStatus();
        }

        public void ShowSkillUpdatesBanner(List<SepSkillUpdateInfo> updates)
        {
            _skillUpdates = updates ?? new List<SepSkillUpdateInfo>();
            if (_skillUpdates.Count > 0)
            {
                TxtSkillUpdateTitle.Text = _skillUpdates.Count == 1
                    ? "Доступно обновление скилла"
                    : $"Доступны обновления скиллов ({_skillUpdates.Count})";
                TxtSkillUpdateList.Text = string.Join(", ", _skillUpdates.Select(u => $"{u.DisplayTitle} v{u.LocalVersion} → v{u.RemoteVersion}"));
                BtnUpdateSkills.IsEnabled = true;
                SkillUpdatesBanner.Visibility = Visibility.Visible;
            }
            else
            {
                SkillUpdatesBanner.Visibility = Visibility.Collapsed;
            }
            ReloadData();
            EmitBadgeStatus();
        }

        public void DemoSelectBothMcpsForPreview()
        {
            foreach (var m in _mcpServers)
                m.IsEnabled = true;
            UpdateTabLabels();
            UpdateFooterSummary();
        }

        private void EmitBadgeStatus()
        {
            bool hasPlatform = _latestUpdate != null && _latestUpdate.IsUpdateAvailable;
            bool hasSkills = _skillUpdates != null && _skillUpdates.Count > 0;
            string tip = hasPlatform
                ? $"SEP v{SepConstants.ProtocolVersion} — доступна v{_latestUpdate.LatestVersion}"
                : hasSkills
                    ? $"SEP v{SepConstants.ProtocolVersion} — обновления скиллов: {_skillUpdates.Count}"
                    : $"SEP v{SepConstants.ProtocolVersion} — Скиллы и MCP";
            BadgeStatusChanged?.Invoke(hasPlatform || hasSkills, tip);
        }

        public async Task CheckUpdatesAsync(bool notifyIfUpToDate)
        {
            BtnCheckUpdate.IsEnabled = false;
            try
            {
                var cfg = _config ?? SepConfig.Load();
                if (notifyIfUpToDate)
                {
                    TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(242, 140, 40));
                    TxtStatus.Text = "Проверка каталога, платформы и скиллов...";
                }

                await SepSkillManager.RefreshRemoteCatalogAsync(cfg);

                var platTask = UpdateService.CheckForUpdatesAsync(cfg);
                var skillTask = SepSkillManager.CheckSkillUpdatesAsync(cfg, forceRefresh: notifyIfUpToDate);
                await Task.WhenAll(platTask, skillTask);

                var platRes = platTask.Result;
                var skillUpds = skillTask.Result;

                if (platRes.IsUpdateAvailable) ShowUpdateBanner(platRes);
                ShowSkillUpdatesBanner(skillUpds);

                if (notifyIfUpToDate && !platRes.IsUpdateAvailable && skillUpds.Count == 0)
                {
                    TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                    TxtStatus.Text = $"✓ Платформа v{SepConstants.ProtocolVersion} и все скиллы актуальны";
                }
            }
            finally
            {
                BtnCheckUpdate.IsEnabled = true;
            }
        }

        private void ApplyFilter(string tag)
        {
            _activeFilter = tag;
            _visibleSkills.Clear();
            foreach (var item in _allSkills)
            {
                if (tag == "ALL" || item.IsCore || string.Equals(item.Category, tag, StringComparison.OrdinalIgnoreCase))
                    _visibleSkills.Add(item);
            }

            foreach (var child in FilterBar.Children.OfType<Button>())
            {
                bool active = string.Equals(child.Tag as string, tag, StringComparison.OrdinalIgnoreCase);
                StyleChipButton(child, active);
            }
        }

        private void UpdateTabLabels()
        {
            int skillCount = _allSkills.Count(s => s.IsEnabled);
            int mcpCount = _mcpServers.Count(m => m.IsEnabled);
            BtnTabSkills.Content = $"Скиллы · {skillCount}";
            BtnTabRevitMcp.Content = mcpCount > 0 ? $"Revit и MCP · {mcpCount}" : "Revit и MCP";
        }

        private void UpdateFooterSummary()
        {
            int skillCount = _allSkills.Count(s => s.IsEnabled);
            int mcpCount = _mcpServers.Count(m => m.IsEnabled);
            string sepState = ChkSepRevit.IsChecked == true ? "SEP: ВКЛ" : "SEP: ВЫКЛ";
            TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            TxtStatus.Text = $"Скиллов: {skillCount}  ·  {sepState}  ·  MCP: {mcpCount}";
        }

        // ─── Tab Switching ────────────────────────────────────────────────────

        private void BtnTabSkills_Click(object sender, RoutedEventArgs e) => SwitchTab("SKILLS");
        private void BtnTabRevitMcp_Click(object sender, RoutedEventArgs e) => SwitchTab("REVIT_MCP");

        // ─── Revit & MCP Interactions ─────────────────────────────────────────

        private void ChkSepRevit_Click(object sender, RoutedEventArgs e)
        {
            bool enabled = ChkSepRevit.IsChecked == true;
            UpdateRevitToggleVisuals();

            foreach (var s in _allSkills.Where(x => x.IsCore))
                s.RevitIntegrationEnabled = enabled;

            UpdateTabLabels();
            UpdateFooterSummary();
        }

        private void RevitVersionChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string yr)
            {
                var item = _revitVersions.FirstOrDefault(v => string.Equals(v.Year, yr, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                {
                    item.IsSelected = !item.IsSelected;
                    item.IsSepEnabled = (ChkSepRevit.IsChecked == true) && item.IsSelected;
                    StyleChipButton(btn, item.IsSelected);
                    UpdateFooterSummary();
                }
            }
        }

        private void McpCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // Ignore clicks that originated directly inside the CheckBox or delete Button
            if (e.OriginalSource is DependencyObject dep)
            {
                for (DependencyObject cur = dep; cur != null; cur = VisualTreeHelper.GetParent(cur))
                {
                    if (cur is System.Windows.Controls.CheckBox || cur is Button) return;
                }
            }

            if (sender is FrameworkElement fe && fe.DataContext is McpServerViewModel vm && vm.CanToggle)
            {
                vm.ToggledByUser = true;
                vm.IsEnabled = !vm.IsEnabled;
                UpdateTabLabels();
                UpdateFooterSummary();
            }
        }

        private void McpToggle_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is McpServerViewModel vm)
            {
                vm.ToggledByUser = true;
                UpdateTabLabels();
                UpdateFooterSummary();
            }
        }

        private void McpClientChip_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string name)
            {
                var client = _mcpClients.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (client != null)
                {
                    client.IsEnabled = !client.IsEnabled;
                    StyleChipButton(btn, client.IsEnabled);
                }
            }
        }

        private void BtnToggleAddMcp_Click(object sender, RoutedEventArgs e)
        {
            bool show = AddMcpPanel.Visibility != Visibility.Visible;
            AddMcpPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (show) SetAddMcpMode(jsonMode: true);
        }

        private void BtnCancelAddMcp_Click(object sender, RoutedEventArgs e) => AddMcpPanel.Visibility = Visibility.Collapsed;
        private void BtnModeJson_Click(object sender, RoutedEventArgs e) => SetAddMcpMode(jsonMode: true);
        private void BtnModeManual_Click(object sender, RoutedEventArgs e) => SetAddMcpMode(jsonMode: false);

        private void SetAddMcpMode(bool jsonMode)
        {
            _mcpAddJsonMode = jsonMode;
            McpJsonForm.Visibility = jsonMode ? Visibility.Visible : Visibility.Collapsed;
            McpManualForm.Visibility = jsonMode ? Visibility.Collapsed : Visibility.Visible;
            StyleChipButton(BtnModeJson, jsonMode);
            StyleChipButton(BtnModeManual, !jsonMode);
        }

        private void BtnBrowseMcpFile_Click(object sender, RoutedEventArgs e)
        {
            _suppressDeactivate = true;
            try
            {
                using var dlg = new System.Windows.Forms.OpenFileDialog
                {
                    Title = "Выберите исполняемый файл или скрипт MCP-сервера",
                    Filter = "MCP файлы (*.exe;*.js;*.mjs;*.py;*.cmd)|*.exe;*.js;*.mjs;*.py;*.cmd|Все файлы (*.*)|*.*"
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    string file = dlg.FileName;
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (string.IsNullOrWhiteSpace(TxtMcpId.Text))
                        TxtMcpId.Text = Path.GetFileNameWithoutExtension(file);

                    if (ext == ".js" || ext == ".mjs")
                    {
                        TxtMcpCommand.Text = "node";
                        TxtMcpArgs.Text = $"\"{file}\"";
                    }
                    else if (ext == ".py")
                    {
                        TxtMcpCommand.Text = "python";
                        TxtMcpArgs.Text = $"\"{file}\"";
                    }
                    else
                    {
                        TxtMcpCommand.Text = file;
                    }
                }
            }
            finally
            {
                _suppressDeactivate = false;
                Activate();
            }
        }

        private void BtnConfirmAddMcp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                List<SepMcpServerDef> added;
                if (_mcpAddJsonMode)
                {
                    added = SepMcpManager.ParseMcpJsonSnippet(TxtMcpJson.Text);
                }
                else
                {
                    var manual = SepMcpManager.CreateManualServer(TxtMcpId.Text, TxtMcpCommand.Text, TxtMcpArgs.Text);
                    added = new List<SepMcpServerDef> { manual };
                }

                foreach (var def in added)
                {
                    var existing = _mcpServers.FirstOrDefault(m => string.Equals(m.Id, def.Id, StringComparison.OrdinalIgnoreCase));
                    if (existing != null)
                        _mcpServers.Remove(existing);

                    _pendingRemovedMcpIds.RemoveAll(id => string.Equals(id, def.Id, StringComparison.OrdinalIgnoreCase));
                    _mcpServers.Add(new McpServerViewModel { Model = def, IsEnabled = true, ToggledByUser = true });
                }

                EmptyMcpHint.Visibility = _mcpServers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                AddMcpPanel.Visibility = Visibility.Collapsed;
                TxtMcpId.Text = "";
                TxtMcpCommand.Text = "";
                TxtMcpArgs.Text = "";
                UpdateTabLabels();
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtStatus.Text = $"✓ Добавлено MCP: {string.Join(", ", added.Select(a => a.Id))} (нажмите ОК)";
            }
            catch (Exception ex)
            {
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                TxtStatus.Text = ex.Message;
            }
        }

        private void BtnDeleteMcp_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            if (sender is FrameworkElement fe && fe.DataContext is McpServerViewModel vm && vm.CanDelete)
            {
                _mcpServers.Remove(vm);
                if (!_pendingRemovedMcpIds.Contains(vm.Id, StringComparer.OrdinalIgnoreCase))
                    _pendingRemovedMcpIds.Add(vm.Id);
                EmptyMcpHint.Visibility = _mcpServers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateTabLabels();
                UpdateFooterSummary();
            }
        }

        // ─── Skills Tab Interactions ──────────────────────────────────────────

        private void SkillCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is SkillItemViewModel vm)
            {
                if (vm.IsCore)
                {
                    SwitchTab("REVIT_MCP");
                    return;
                }
                vm.IsEnabled = !vm.IsEnabled;
                UpdateTabLabels();
                UpdateFooterSummary();
            }
        }

        private void FilterBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
                ApplyFilter(tag);
        }

        private async void BtnUpdateSkills_Click(object sender, RoutedEventArgs e)
        {
            if (_skillUpdates == null || _skillUpdates.Count == 0) return;
            BtnUpdateSkills.IsEnabled = false;
            _suppressDeactivate = true;
            try
            {
                var res = await SepSkillManager.UpdateOutdatedSkillsAsync(_skillUpdates, _config, msg =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(242, 140, 40));
                        TxtStatus.Text = msg;
                    });
                });

                if (res.Errors.Count > 0)
                {
                    TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                    TxtStatus.Text = res.Errors[0];
                    BtnUpdateSkills.IsEnabled = true;
                    return;
                }

                ShowSkillUpdatesBanner(new List<SepSkillUpdateInfo>());
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtStatus.Text = $"✓ Обновлено скиллов: {res.DownloadedSkills.Count} → {string.Join(", ", res.DeployedAgents)}";
            }
            finally
            {
                _suppressDeactivate = false;
            }
        }

        private void BtnAddCustom_Click(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu();
            var mGitHub = new MenuItem { Header = "Из репозитория GitHub (с автообновлением)..." };
            mGitHub.Click += (_, _) =>
            {
                GitHubAddBar.Visibility = Visibility.Visible;
                TxtGitHubUrl.Focus();
                TxtGitHubUrl.CaretIndex = TxtGitHubUrl.Text.Length;
            };
            var mFolder = new MenuItem { Header = "Локальная папка (SKILL.md)..." };
            mFolder.Click += (_, _) => AddLocalFolderSkill();

            menu.Items.Add(mGitHub);
            menu.Items.Add(mFolder);
            menu.PlacementTarget = BtnAddCustom;
            menu.IsOpen = true;
        }

        private void AddLocalFolderSkill()
        {
            _suppressDeactivate = true;
            try
            {
                using var dlg = new System.Windows.Forms.FolderBrowserDialog
                {
                    Description = "Выберите папку со скиллом (содержащую файл SKILL.md)",
                    UseDescriptionForTitle = true
                };
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    var imported = SepSkillManager.ImportCustomSkill(dlg.SelectedPath, _config);
                    ReloadData();
                    TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                    TxtStatus.Text = $"Добавлен скилл: {imported.DisplayTitle}";
                }
            }
            catch (Exception ex)
            {
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                TxtStatus.Text = ex.Message;
            }
            finally
            {
                _suppressDeactivate = false;
                Activate();
            }
        }

        private async void BtnGitHubAddConfirm_Click(object sender, RoutedEventArgs e) => await ImportGitHubUrlNowAsync();

        private async void TxtGitHubUrl_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { e.Handled = true; await ImportGitHubUrlNowAsync(); }
            else if (e.Key == Key.Escape) GitHubAddBar.Visibility = Visibility.Collapsed;
        }

        private void BtnGitHubAddCancel_Click(object sender, RoutedEventArgs e) => GitHubAddBar.Visibility = Visibility.Collapsed;

        private async Task ImportGitHubUrlNowAsync()
        {
            string url = TxtGitHubUrl.Text?.Trim();
            if (string.IsNullOrWhiteSpace(url)) return;
            BtnGitHubAddConfirm.IsEnabled = false;
            _suppressDeactivate = true;
            try
            {
                var imported = await SepSkillManager.ImportFromGitHubUrlAsync(url, _config, msg =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(242, 140, 40));
                        TxtStatus.Text = msg;
                    });
                });
                GitHubAddBar.Visibility = Visibility.Collapsed;
                ReloadData();
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtStatus.Text = $"✓ Добавлен с GitHub: {imported.DisplayTitle} (нажмите ОК)";
            }
            catch (Exception ex)
            {
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                TxtStatus.Text = ex.Message;
            }
            finally
            {
                BtnGitHubAddConfirm.IsEnabled = true;
                _suppressDeactivate = false;
            }
        }

        // ─── Unified Apply ("ОК") ─────────────────────────────────────────────

        private async void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            BtnOk.IsEnabled = false;
            BtnOk.Content = "...";
            _suppressDeactivate = true;
            try
            {
                // 1. Save Revit SEP integration state (global + preserved per-version selection!)
                _config.RevitIntegrationEnabled = ChkSepRevit.IsChecked == true;
                _config.DisabledRevitVersions = _revitVersions
                    .Where(v => !v.IsSelected)
                    .Select(v => v.Year)
                    .ToList();

                // 2. Apply skills selection
                _config.EnabledSkills = _allSkills.Where(s => s.IsEnabled).Select(s => s.Name).ToList();
                _config.DisabledSkills = _allSkills.Where(s => !s.IsEnabled).Select(s => s.Name).ToList();

                var skillRes = await SepSkillManager.ApplySelectionAsync(_config, downloadFromGitHub: true, onProgress: msg =>
                {
                    Dispatcher.Invoke(() =>
                    {
                        TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(242, 140, 40));
                        TxtStatus.Text = msg;
                    });
                });

                // 3. Clean removed custom MCPs & apply active MCPs (+ linked Revit .addin files ONLY when toggled!)
                foreach (string removedId in _pendingRemovedMcpIds)
                    SepMcpManager.RemoveServerFromAllClients(removedId, _config);

                var toggledIds = new HashSet<string>(
                    _mcpServers.Where(m => m.ToggledByUser || m.IsEnabled != m.InitialEnabled).Select(m => m.Id),
                    StringComparer.OrdinalIgnoreCase);

                _config.McpServers = _mcpServers.Select(m => m.Model).ToList();
                _config.DisabledMcpClients = _mcpClients.Where(c => !c.IsEnabled).Select(c => c.Name).ToList();

                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(242, 140, 40));
                TxtStatus.Text = "Обновление MCP-конфигов ИИ-клиентов...";
                var mcpRes = SepMcpManager.ApplyMcpConfigs(_config, toggledIds);

                if (skillRes.Errors.Count > 0 || mcpRes.Errors.Count > 0)
                {
                    TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(245, 158, 11));
                    TxtStatus.Text = skillRes.Errors.FirstOrDefault() ?? mcpRes.Errors.FirstOrDefault();
                    return;
                }

                string sepInfo = _config.RevitIntegrationEnabled ? "SEP: ВКЛ" : "SEP: ВЫКЛ";
                string mcpInfo = $"MCP: {mcpRes.EnabledServers.Count}";
                string dlInfo = skillRes.DownloadedSkills.Count > 0 ? $" · ↓ {skillRes.DownloadedSkills.Count}" : "";
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtStatus.Text = $"✓ Применено · {sepInfo} · {mcpInfo}{dlInfo}";
                await Task.Delay(420);
                Hide();
            }
            finally
            {
                _suppressDeactivate = false;
                BtnOk.Content = "ОК";
                BtnOk.IsEnabled = true;
            }
        }

        private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e) => await CheckUpdatesAsync(notifyIfUpToDate: true);

        private async void BtnInstallUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_latestUpdate == null) return;

            int runningRevit = UpdateService.GetRunningRevitCount();
            if (runningRevit > 0)
            {
                _suppressDeactivate = true;
                var ans = MessageBox.Show(
                    $"Сейчас открыто окон Revit: {runningRevit}.\nЗакрой Revit перед обновлением плагина, чтобы DLL обновились без блокировки.\n\nПродолжить установку сейчас?",
                    "SEP — Обновление",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                _suppressDeactivate = false;
                if (ans != MessageBoxResult.Yes) return;
            }

            BtnInstallUpdate.IsEnabled = false;
            TxtUpdateProgress.Visibility = Visibility.Visible;
            var (ok, msg) = await UpdateService.DownloadAndLaunchInstallerAsync(_latestUpdate, progress =>
            {
                Dispatcher.Invoke(() => TxtUpdateProgress.Text = progress);
            });

            if (ok)
            {
                TxtUpdateProgress.Text = msg;
                if (!string.IsNullOrWhiteSpace(_latestUpdate.DownloadUrl))
                {
                    await Task.Delay(600);
                    System.Windows.Application.Current.Shutdown();
                }
            }
            else
            {
                TxtUpdateProgress.Text = msg;
                BtnInstallUpdate.IsEnabled = true;
            }
        }

        private void BtnDismissUpdate_Click(object sender, RoutedEventArgs e) => UpdateBanner.Visibility = Visibility.Collapsed;

        private void ChkAutoStart_Click(object sender, RoutedEventArgs e)
        {
            bool enabled = ChkAutoStart.IsChecked == true;
            UpdateService.SetAutoStart(enabled);
            _config.AutoStartWithWindows = enabled;
            _config.Save();
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Hide();

        private void Window_Deactivated(object sender, EventArgs e)
        {
            if (!_suppressDeactivate && IsVisible) Hide();
        }

        private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Escape) Hide();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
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

        public string Name { get; set; }
        public string DisplayTitle { get; set; }
        public string Category { get; set; }
        public string Version { get; set; }
        public string Description { get; set; }
        public bool IsCore { get; set; }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                bool target = IsCore || value;
                if (_isEnabled == target) return;
                _isEnabled = target;
                OnChanged(nameof(IsEnabled));
                OnChanged(nameof(CardBackground));
                OnChanged(nameof(CardBorderBrush));
                OnChanged(nameof(CheckBackground));
                OnChanged(nameof(CheckBorder));
                OnChanged(nameof(CheckMarkVisibility));
            }
        }

        public string VersionLabel => string.IsNullOrWhiteSpace(Version) ? "" : $"v{Version}";
        public Visibility VersionVisibility => string.IsNullOrWhiteSpace(Version) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility CoreBadgeVisibility => IsCore ? Visibility.Visible : Visibility.Collapsed;
        public string ShortDescription => string.IsNullOrWhiteSpace(Description) ? Name : Description;

        public Brush CardBackground => new SolidColorBrush(_isEnabled ? Color.FromRgb(25, 31, 44) : Color.FromRgb(20, 26, 37));
        public Brush CardBorderBrush => new SolidColorBrush(_isEnabled ? Color.FromRgb(125, 76, 32) : Color.FromRgb(35, 46, 66));
        public Brush CheckBackground => new SolidColorBrush(_isEnabled ? Color.FromRgb(242, 140, 40) : Color.FromRgb(14, 18, 25));
        public Brush CheckBorder => new SolidColorBrush(_isEnabled ? Color.FromRgb(242, 140, 40) : Color.FromRgb(64, 80, 108));
        public Visibility CheckMarkVisibility => _isEnabled ? Visibility.Visible : Visibility.Collapsed;

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public partial class TrayFlyoutWindow : Window
    {
        private readonly List<SkillItemViewModel> _allSkills = new List<SkillItemViewModel>();
        private readonly ObservableCollection<SkillItemViewModel> _visibleSkills = new ObservableCollection<SkillItemViewModel>();
        private SepConfig _config;
        private string _activeFilter = "ALL";
        private UpdateCheckResult _latestUpdate;
        private bool _suppressDeactivate;

        public event Action<UpdateCheckResult> UpdateAvailabilityChanged;

        public TrayFlyoutWindow()
        {
            InitializeComponent();
            TxtVersion.Text = $"v{SepConstants.ProtocolVersion}";
            SkillsList.ItemsSource = _visibleSkills;
            ReloadData();
        }

        public void ReloadData()
        {
            _config = SepConfig.Load();
            ChkAutoStart.IsChecked = UpdateService.IsAutoStartEnabled();

            _allSkills.Clear();
            foreach (var s in SepSkillManager.ListCatalogSkills(_config, onlyEnabled: false))
            {
                _allSkills.Add(new SkillItemViewModel
                {
                    Name = s.Name,
                    DisplayTitle = s.DisplayTitle,
                    Category = s.Category,
                    Version = s.Version,
                    Description = s.Description,
                    IsCore = s.IsCore,
                    IsEnabled = s.IsEnabled
                });
            }

            ApplyFilter(_activeFilter);
            UpdateFooterSummary();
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
            UpdateAvailabilityChanged?.Invoke(res);
        }

        public async Task CheckUpdatesAsync(bool notifyIfUpToDate)
        {
            BtnCheckUpdate.IsEnabled = false;
            try
            {
                var res = await UpdateService.CheckForUpdatesAsync(_config ?? SepConfig.Load());
                if (res.IsUpdateAvailable)
                {
                    ShowUpdateBanner(res);
                }
                else if (notifyIfUpToDate)
                {
                    TxtStatus.Foreground = new SolidColorBrush(res.HasError ? Color.FromRgb(245, 158, 11) : Color.FromRgb(148, 163, 184));
                    TxtStatus.Text = res.StatusMessage;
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
                child.Background = new SolidColorBrush(active ? Color.FromRgb(42, 30, 18) : Color.FromRgb(21, 28, 40));
                child.BorderBrush = new SolidColorBrush(active ? Color.FromRgb(242, 140, 40) : Color.FromRgb(37, 50, 71));
                child.Foreground = new SolidColorBrush(active ? Color.FromRgb(255, 177, 94) : Color.FromRgb(203, 213, 225));
            }
        }

        private void UpdateFooterSummary()
        {
            int count = _allSkills.Count(s => s.IsEnabled);
            var agents = SepSkillManager.DetectAgentTargets().Select(a => a.Name).ToList();
            TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(148, 163, 184));
            TxtStatus.Text = $"Выбрано: {count}  ·  {string.Join(", ", agents)}";
        }

        private void SkillCard_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is FrameworkElement fe && fe.DataContext is SkillItemViewModel vm && !vm.IsCore)
            {
                vm.IsEnabled = !vm.IsEnabled;
                UpdateFooterSummary();
            }
        }

        private void FilterBtn_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag)
                ApplyFilter(tag);
        }

        private void BtnAddCustom_Click(object sender, RoutedEventArgs e)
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
                    TxtStatus.Text = $"Добавлен скилл: {imported.Name}";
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

        private async void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            BtnOk.IsEnabled = false;
            BtnOk.Content = "...";
            _suppressDeactivate = true;
            try
            {
                _config.EnabledSkills = _allSkills.Where(s => s.IsEnabled).Select(s => s.Name).ToList();
                var res = await SepSkillManager.ApplySelectionAsync(_config, downloadFromGitHub: true, onProgress: msg =>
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
                    return;
                }

                ReloadData();
                string dlInfo = res.DownloadedSkills.Count > 0 ? $" · ↓ GitHub ({res.DownloadedSkills.Count})" : "";
                TxtStatus.Foreground = new SolidColorBrush(Color.FromRgb(34, 197, 94));
                TxtStatus.Text = $"✓ Применено ({res.EnabledSkills.Count}){dlInfo} → {string.Join(", ", res.DeployedAgents)}";
                await Task.Delay(850);
                Hide();
            }
            finally
            {
                _suppressDeactivate = false;
                BtnOk.Content = "ОК";
                BtnOk.IsEnabled = true;
            }
        }

        private async void BtnCheckUpdate_Click(object sender, RoutedEventArgs e)
        {
            await CheckUpdatesAsync(notifyIfUpToDate: true);
        }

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

        private void BtnDismissUpdate_Click(object sender, RoutedEventArgs e)
        {
            UpdateBanner.Visibility = Visibility.Collapsed;
        }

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

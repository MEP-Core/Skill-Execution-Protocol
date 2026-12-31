using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace RevitSep.Addin
{
    public partial class SepDockablePane : Page, IDockablePaneProvider
    {
        public static readonly DockablePaneId PaneId = new DockablePaneId(new Guid("9E6B2C14-7F31-4D8A-B8E2-20260000D0C1"));

        private readonly ObservableCollection<SepActivityEntry> _entries = new ObservableCollection<SepActivityEntry>();

        public SepDockablePane()
        {
            InitializeComponent();
            FeedItems.ItemsSource = _entries;

            foreach (var item in SepActivityBus.GetHistorySnapshot())
                _entries.Add(item);

            ApplyStatus(SepActivityBus.GetStatusSnapshot());
            UpdateEmptyState();

            SepActivityBus.EntryAdded += OnEntryAdded;
            SepActivityBus.EntryUpdated += OnEntryUpdated;
            SepActivityBus.Cleared += OnCleared;
            SepActivityBus.StatusChanged += OnStatusChanged;
        }

        public void SetupDockablePane(DockablePaneProviderData data)
        {
            data.FrameworkElement = this;
            data.InitialState = new DockablePaneState
            {
                DockPosition = DockPosition.Right
            };
            data.VisibleByDefault = false;
        }

        private void OnEntryAdded(SepActivityEntry entry)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _entries.Add(entry);
                while (_entries.Count > 200) _entries.RemoveAt(0);
                UpdateEmptyState();
                FeedScroll.ScrollToEnd();
            }));
        }

        private void OnEntryUpdated(SepActivityEntry entry)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                FeedScroll.ScrollToEnd();
            }));
        }

        private void OnCleared()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _entries.Clear();
                UpdateEmptyState();
            }));
        }

        private void OnStatusChanged(SepConnectionSnapshot snap)
        {
            Dispatcher.BeginInvoke(new Action(() => ApplyStatus(snap)));
        }

        private void ApplyStatus(SepConnectionSnapshot s)
        {
            RevitMetaText.Text = $"Revit {s.RevitVersion ?? "?"}  ·  PID {s.ProcessId}  ·  v{RevitSep.Protocol.SepConstants.ProtocolVersion}";

            if (!s.IsRunning)
            {
                SetIndicator("#64748B");
                StatusHeadline.Text = "Интеграция SEP отключена";
                BusyBar.Visibility = Visibility.Collapsed;
            }
            else if (s.IsBusy)
            {
                SetIndicator("#FF7A18");
                StatusHeadline.Text = "Выполняется задача ИИ...";
                BusyBar.Visibility = Visibility.Visible;
            }
            else if (s.IsDocumentOpen)
            {
                SetIndicator("#22C55E");
                StatusHeadline.Text = "Модель подключена · Готов";
                BusyBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                SetIndicator("#F59E0B");
                StatusHeadline.Text = "SEP активен · Ожидание модели";
                BusyBar.Visibility = Visibility.Collapsed;
            }

            if (s.IsDocumentOpen && !string.IsNullOrWhiteSpace(s.ActiveDocumentTitle))
            {
                ActiveDocText.Text = s.ActiveDocumentTitle;
                DocKindBadge.Visibility = Visibility.Visible;
                DocKindText.Text = s.IsFamilyDocument ? "Семейство" : "Проект";
            }
            else
            {
                ActiveDocText.Text = "Откройте проект или семейство";
                DocKindBadge.Visibility = Visibility.Collapsed;
            }

            string lastAct = s.LastClientActivity.HasValue
                ? $"  ·  {s.LastClientActivity.Value:HH:mm:ss}"
                : "";
            StatsSubText.Text = $"Операций: {s.CompletedCount}{lastAct}";
            FooterStatusText.Text = !s.IsRunning
                ? "Остановлено из панели в трее"
                : (string.IsNullOrEmpty(s.PipeName) ? "Канал SEP активен" : $"Канал: {s.PipeName}");
        }

        private void SetIndicator(string hex)
        {
            var brush = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            StatusDot.Fill = brush;
            StatusHalo.Fill = brush;
        }

        private void UpdateEmptyState()
        {
            EmptyPlaceholder.Visibility = _entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            int n = _entries.Count;
            string word = (n % 10 == 1 && n % 100 != 11) ? "запись"
                        : (n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 10 || n % 100 >= 20)) ? "записи"
                        : "записей";
            CountLabel.Text = $"{n} {word}";
        }

        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            SepActivityBus.ClearHistory();
        }
    }
}

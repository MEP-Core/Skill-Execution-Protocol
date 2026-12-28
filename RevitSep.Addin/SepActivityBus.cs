using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.RegularExpressions;

namespace RevitSep.Addin
{
    public enum SepActivityState
    {
        Running,
        Success,
        DryRun,
        Error,
        Info
    }

    public class SepActivityEntry : INotifyPropertyChanged
    {
        private string _title;
        private string _details;
        private SepActivityState _state;
        private string _durationText;

        public string Id { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string TimeText => Timestamp.ToString("HH:mm:ss");

        public string Title
        {
            get => _title;
            set { _title = value; OnPropertyChanged(nameof(Title)); }
        }

        public string Details
        {
            get => _details;
            set { _details = value; OnPropertyChanged(nameof(Details)); OnPropertyChanged(nameof(HasDetails)); }
        }

        public bool HasDetails => !string.IsNullOrWhiteSpace(_details);

        public SepActivityState State
        {
            get => _state;
            set
            {
                _state = value;
                OnPropertyChanged(nameof(State));
                OnPropertyChanged(nameof(BadgeText));
                OnPropertyChanged(nameof(AccentHex));
                OnPropertyChanged(nameof(BadgeBgHex));
                OnPropertyChanged(nameof(BadgeFgHex));
            }
        }

        public string DurationText
        {
            get => _durationText;
            set { _durationText = value; OnPropertyChanged(nameof(DurationText)); OnPropertyChanged(nameof(MetaText)); }
        }

        public string MetaText => string.IsNullOrEmpty(_durationText) ? TimeText : $"{TimeText}  ·  {_durationText}";

        public string BadgeText => _state switch
        {
            SepActivityState.Running => "В работе",
            SepActivityState.Success => "Выполнено",
            SepActivityState.DryRun  => "Тест (откат)",
            SepActivityState.Error   => "Ошибка",
            _                        => "Событие"
        };

        public string AccentHex => _state switch
        {
            SepActivityState.Running => "#FF7A18",
            SepActivityState.Success => "#22C55E",
            SepActivityState.DryRun  => "#F59E0B",
            SepActivityState.Error   => "#EF4444",
            _                        => "#64748B"
        };

        public string BadgeBgHex => _state switch
        {
            SepActivityState.Running => "#2E1C10",
            SepActivityState.Success => "#102A1C",
            SepActivityState.DryRun  => "#2B210E",
            SepActivityState.Error   => "#2E1216",
            _                        => "#1E2533"
        };

        public string BadgeFgHex => _state switch
        {
            SepActivityState.Running => "#FF984D",
            SepActivityState.Success => "#4ADE80",
            SepActivityState.DryRun  => "#FBBF24",
            SepActivityState.Error   => "#F87171",
            _                        => "#94A3B8"
        };

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged(string prop) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(prop));
    }

    public class SepConnectionSnapshot
    {
        public bool IsRunning { get; set; }
        public bool IsDocumentOpen { get; set; }
        public bool IsFamilyDocument { get; set; }
        public bool IsBusy { get; set; }
        public string ActiveDocumentTitle { get; set; }
        public string RevitVersion { get; set; }
        public int ProcessId { get; set; }
        public string PipeName { get; set; }
        public long CompletedCount { get; set; }
        public DateTime? LastClientActivity { get; set; }
    }

    /// <summary>
    /// Thread-safe singleton event bus bridging RevitPipeServer/ExternalEvent and the WPF SepActivityPanel.
    /// Keeps full history even while the panel is hidden.
    /// </summary>
    public static class SepActivityBus
    {
        private static readonly object Sync = new object();
        private static readonly List<SepActivityEntry> History = new List<SepActivityEntry>();
        private static SepConnectionSnapshot _snapshot = new SepConnectionSnapshot();

        public static event Action<SepActivityEntry> EntryAdded;
        public static event Action<SepActivityEntry> EntryUpdated;
        public static event Action Cleared;
        public static event Action<SepConnectionSnapshot> StatusChanged;

        public static List<SepActivityEntry> GetHistorySnapshot()
        {
            lock (Sync) { return History.ToList(); }
        }

        public static SepConnectionSnapshot GetStatusSnapshot()
        {
            lock (Sync)
            {
                return new SepConnectionSnapshot
                {
                    IsRunning = _snapshot.IsRunning,
                    IsDocumentOpen = _snapshot.IsDocumentOpen,
                    IsFamilyDocument = _snapshot.IsFamilyDocument,
                    IsBusy = _snapshot.IsBusy,
                    ActiveDocumentTitle = _snapshot.ActiveDocumentTitle,
                    RevitVersion = _snapshot.RevitVersion,
                    ProcessId = _snapshot.ProcessId,
                    PipeName = _snapshot.PipeName,
                    CompletedCount = _snapshot.CompletedCount,
                    LastClientActivity = _snapshot.LastClientActivity
                };
            }
        }

        public static void UpdateStatus(Action<SepConnectionSnapshot> mutator)
        {
            SepConnectionSnapshot copy;
            lock (Sync)
            {
                mutator(_snapshot);
                copy = GetStatusSnapshot();
            }
            try { StatusChanged?.Invoke(copy); } catch { }
        }

        public static SepActivityEntry BeginAction(string title, string details = null)
        {
            var entry = new SepActivityEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = DateTime.Now,
                Title = title,
                Details = details,
                State = SepActivityState.Running
            };

            lock (Sync)
            {
                History.Add(entry);
                if (History.Count > 200) History.RemoveAt(0);
                _snapshot.LastClientActivity = DateTime.Now;
            }
            try { EntryAdded?.Invoke(entry); } catch { }
            return entry;
        }

        public static void CompleteAction(SepActivityEntry entry, SepActivityState finalState, long elapsedMs, string details = null)
        {
            if (entry == null) return;
            string dur = elapsedMs >= 1000 ? $"{elapsedMs / 1000.0:F1} с" : $"{elapsedMs} мс";
            lock (Sync)
            {
                entry.State = finalState;
                entry.DurationText = dur;
                if (details != null) entry.Details = details;
                _snapshot.LastClientActivity = DateTime.Now;
            }
            try { EntryUpdated?.Invoke(entry); } catch { }
        }

        public static void AddInfo(string title, string details = null)
        {
            var entry = new SepActivityEntry
            {
                Id = Guid.NewGuid().ToString("N"),
                Timestamp = DateTime.Now,
                Title = title,
                Details = details,
                State = SepActivityState.Info
            };
            lock (Sync)
            {
                History.Add(entry);
                if (History.Count > 200) History.RemoveAt(0);
            }
            try { EntryAdded?.Invoke(entry); } catch { }
        }

        public static void ClearHistory()
        {
            lock (Sync) { History.Clear(); }
            try { Cleared?.Invoke(); } catch { }
        }

        /// <summary>
        /// Produces a clean, human-readable Russian title from explicit summary or C# script intent.
        /// Never shows raw C# code or stack traces to the user.
        /// </summary>
        public static string InferExecTitle(string explicitSummary, string code, bool dryRun)
        {
            if (!string.IsNullOrWhiteSpace(explicitSummary))
                return explicitSummary.Trim();

            if (!string.IsNullOrEmpty(code))
            {
                // Extract human transaction name if present: new Transaction(Doc, "...")
                var m = Regex.Match(code, @"new\s+Transaction\s*\([^,]+,\s*""([^""]{3,80})""");
                if (m.Success)
                {
                    string txName = m.Groups[1].Value.Trim();
                    return dryRun ? $"Проверка: {txName}" : txName;
                }

                if (code.Contains("Capture3DPreview") || code.Contains("ExportImage"))
                    return "Экспорт контрольного превью вида";
                if (code.Contains("RayCastLinks"))
                    return "Промер геометрии связанных моделей";
                if (code.Contains("ParseDwg"))
                    return "Чтение чертежа DWG";
                if (code.Contains("LoadFamily") || code.Contains("NewFamilyDocument"))
                    return "Работа с семействами Revit";
            }

            return dryRun ? "Тестовая проверка сценария (без изменений)" : "Анализ данных модели";
        }

        public static string FormatDocsTitle(string action, string filePath, string docTitle)
        {
            string a = (action ?? "list").ToLowerInvariant();
            string shortName = !string.IsNullOrWhiteSpace(filePath)
                ? System.IO.Path.GetFileName(filePath)
                : (!string.IsNullOrWhiteSpace(docTitle) ? docTitle : "");

            return a switch
            {
                "list"        => "Проверка списка открытых документов",
                "open"        => string.IsNullOrEmpty(shortName) ? "Открытие документа" : $"Открытие файла «{shortName}»",
                "new_project" => "Создание нового проекта",
                "new_family"  => "Создание нового семейства",
                "save"        => string.IsNullOrEmpty(shortName) ? "Сохранение модели" : $"Сохранение «{shortName}»",
                "save_as"     => string.IsNullOrEmpty(shortName) ? "Сохранение копии файла" : $"Сохранение как «{shortName}»",
                "close"       => string.IsNullOrEmpty(shortName) ? "Закрытие документа" : $"Закрытие «{shortName}»",
                _             => $"Операция с документом ({a})"
            };
        }

        public static string FormatHumanError(string rawError)
        {
            if (string.IsNullOrWhiteSpace(rawError)) return "Не удалось выполнить операцию.";
            if (rawError.StartsWith("Compilation failed", StringComparison.OrdinalIgnoreCase))
                return "Ошибка подготовки команды (проверка синтаксиса). Агент скорректирует запрос.";
            // Strip multi-line stack traces — show only the first concise sentence
            string firstLine = rawError.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? rawError;
            if (firstLine.Length > 160) firstLine = firstLine.Substring(0, 157) + "...";
            return firstLine;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    public partial class ResultsWindow : Window
    {
        private readonly ObservableCollection<ProcessingLogEntry> _entries;

        public ResultsWindow(
            IEnumerable<ProcessingLogEntry> entries,
            string modelName = null,
            string linkedModelName = null)
        {
            InitializeComponent();

            HeaderBar.ModelName = FormatModelNames(modelName, linkedModelName);

            _entries = new ObservableCollection<ProcessingLogEntry>(entries ?? new ProcessingLogEntry[0]);
            LogGrid.ItemsSource = _entries;

            bool hasFailures = _entries.Any(e => e.Status != ProcessingStatus.Success);
            bool hasNotes = _entries.Any(e => !string.IsNullOrWhiteSpace(e.Notes));

            // В «Ошибка» попадают неуспешные строки и условно обработанные
            // (успешно созданное отверстие, но с примечанием, требующим внимания).
            int errorCount = _entries.Count(e =>
                (e.Status != ProcessingStatus.Success && e.Status != ProcessingStatus.AlreadyProcessed) ||
                !string.IsNullOrWhiteSpace(e.Notes));

            TotalText.Text = "Всего: " + _entries.Count;
            ErrorText.Text = "Ошибка: " + errorCount;
            ErrorText.Visibility = errorCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            ReasonColumn.Visibility = hasFailures ? Visibility.Visible : Visibility.Collapsed;
            NotesColumn.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;

            if (!hasFailures && !hasNotes)
            {
                IdentifierColumn.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                Width = 980;
                MinWidth = 780;
            }
            else if (hasFailures && hasNotes)
            {
                Width = 1680;
                MinWidth = 1180;
            }
            else if (hasNotes)
            {
                Width = 1480;
                MinWidth = 1180;
            }
        }

        private static string FormatModelNames(string modelName, string linkedModelName)
        {
            string active = StripExtension(modelName);
            string linked = StripExtension(linkedModelName);

            if (string.IsNullOrEmpty(active))
                return string.IsNullOrEmpty(linked) ? "—" : linked;

            if (string.IsNullOrEmpty(linked))
                return active;

            return active + " — " + linked;
        }

        private static string StripExtension(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return string.Empty;

            string trimmed = name.Trim();

            // Убираем только расширение .rvt в конце строки, не затрагивая точки
            // в имени (например, «Ив-7.3_ВК_02-Кр_С01»).
            if (trimmed.EndsWith(".rvt", StringComparison.OrdinalIgnoreCase))
                return trimmed.Substring(0, trimmed.Length - 4);

            return trimmed;
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Filter = "Файл Excel (*.xlsx)|*.xlsx",
                FileName = "Журнал_расстановки_отверстий.xlsx"
            };

            if (dialog.ShowDialog() != true)
                return;

            try
            {
                ExcelLogExporter.Export(_entries, dialog.FileName);
                MessageBox.Show(this, "Журнал сохранён в файл:\n" + dialog.FileName,
                    "Экспорт в Excel", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (System.Exception ex)
            {
                MessageBox.Show(this, "Не удалось сохранить журнал:\n" + ex.Message,
                    "Ошибка экспорта", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

    }
}

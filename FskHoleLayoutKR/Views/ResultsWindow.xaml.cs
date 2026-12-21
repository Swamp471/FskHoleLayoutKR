using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    public partial class ResultsWindow : Window
    {
        private readonly ObservableCollection<ProcessingLogEntry> _entries;
        private readonly ICollectionView _entriesView;
        private bool _showAllEntries;

        public ResultsWindow(
            IEnumerable<ProcessingLogEntry> entries,
            string modelName = null,
            string linkedModelName = null)
        {
            InitializeComponent();

            HeaderBar.ModelName = FormatModelNames(modelName, linkedModelName);

            _entries = new ObservableCollection<ProcessingLogEntry>(entries ?? new ProcessingLogEntry[0]);

            // По умолчанию строки со статусом «Конструкция не найдена» скрыты.
            _entriesView = CollectionViewSource.GetDefaultView(_entries);
            _entriesView.Filter = FilterEntry;
            LogGrid.ItemsSource = _entriesView;

            bool hasNotes = _entries.Any(e => !string.IsNullOrWhiteSpace(e.NotesText));
            bool hasTestReason = _entries.Any(e => !string.IsNullOrWhiteSpace(e.TestReason));

            // В «Ошибка» попадают неуспешные строки и условно обработанные
            // (успешно созданное отверстие, но с примечанием, требующим внимания).
            int errorCount = _entries.Count(e =>
                (e.Status != ProcessingStatus.Success && e.Status != ProcessingStatus.AlreadyProcessed) ||
                !string.IsNullOrWhiteSpace(e.Notes));

            TotalText.Text = "Всего: " + _entries.Count;
            ErrorText.Text = "Ошибка: " + errorCount;
            ErrorText.Visibility = errorCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            NotesColumn.Visibility = hasNotes ? Visibility.Visible : Visibility.Collapsed;
            TestReasonColumn.Visibility = hasTestReason ? Visibility.Visible : Visibility.Collapsed;

            if (hasTestReason)
            {
                Width = 1840;
                MinWidth = 1400;
            }
            else if (!hasNotes)
            {
                IdentifierColumn.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                Width = 980;
                MinWidth = 780;
            }
            else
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

            // Отбрасываем всё начиная с «.rvt» включительно до конца строки,
            // не затрагивая точки в самом имени (например, «Ив-7.3_ВК_02-Кр_С01»).
            int extensionIndex = trimmed.IndexOf(".rvt", StringComparison.OrdinalIgnoreCase);
            if (extensionIndex >= 0)
                return trimmed.Substring(0, extensionIndex);

            return trimmed;
        }

        private bool FilterEntry(object item)
        {
            if (_showAllEntries)
                return true;

            var entry = item as ProcessingLogEntry;
            return entry == null || !entry.HostMissing;
        }

        private void ShowAllCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            _showAllEntries = ShowAllCheckBox.IsChecked == true;

            if (_entriesView != null)
                _entriesView.Refresh();
        }

        private void LogGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid == null || grid.ActualWidth <= 0 || grid.ActualHeight <= 0)
                return;

            // Обрезаем содержимое таблицы по тем же радиусам, что и её рамка,
            // чтобы шапка и строки не выходили за скруглённые углы.
            grid.Clip = new RectangleGeometry(
                new Rect(0, 0, grid.ActualWidth, grid.ActualHeight), 7, 7);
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

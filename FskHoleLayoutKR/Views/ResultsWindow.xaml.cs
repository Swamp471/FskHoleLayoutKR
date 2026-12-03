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

        public ResultsWindow(IEnumerable<ProcessingLogEntry> entries, string modelName = null)
        {
            InitializeComponent();

            HeaderBar.ModelName = string.IsNullOrWhiteSpace(modelName) ? "—" : modelName;

            _entries = new ObservableCollection<ProcessingLogEntry>(entries ?? new ProcessingLogEntry[0]);
            LogGrid.ItemsSource = _entries;

            bool hasFailures = _entries.Any(e => e.Status != ProcessingStatus.Success);
            ReasonColumn.Visibility = hasFailures ? Visibility.Visible : Visibility.Collapsed;
            if (!hasFailures)
            {
                IdentifierColumn.Width = new DataGridLength(1, DataGridLengthUnitType.Star);
                Width = 980;
                MinWidth = 780;
            }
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

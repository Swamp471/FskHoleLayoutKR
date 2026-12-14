using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    /// <summary>
    /// Главная форма: список пар «семейство задания ОВиВК — семейство КР».
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly List<FamilyOption> _allTaskSymbols;
        private ProcessingSettings _settings;
        private bool _sizeRefreshEnabled;

        public ObservableCollection<FamilyOption> TaskSymbols { get; private set; }

        public ObservableCollection<FamilyOption> OpeningSymbols { get; private set; }

        public ObservableCollection<TransferTaskRow> Tasks { get; private set; }

        public string ModelName { get; private set; }

        public MainWindow(
            IEnumerable<LinkedModelInfo> linkedModels,
            IEnumerable<FamilyOption> taskSymbols,
            IEnumerable<FamilyOption> openingSymbols,
            string modelName = null)
        {
            InitializeComponent();

            ModelName = string.IsNullOrWhiteSpace(modelName) ? "—" : modelName;
            HeaderBar.ModelName = ModelName;

            _allTaskSymbols = taskSymbols == null
                ? new List<FamilyOption>()
                : taskSymbols.ToList();

            TaskSymbols = new ObservableCollection<FamilyOption>();
            OpeningSymbols = new ObservableCollection<FamilyOption>(
                openingSymbols == null ? Enumerable.Empty<FamilyOption>() : openingSymbols);
            Tasks = new ObservableCollection<TransferTaskRow>();

            DataContext = this;

            var models = linkedModels == null
                ? new List<LinkedModelInfo>()
                : linkedModels.ToList();

            LinkedModelCombo.ItemsSource = models;
            LinkedModelCombo.SelectionChanged += LinkedModelCombo_SelectionChanged;

            if (models.Count > 0)
                LinkedModelCombo.SelectedIndex = 0;
            else
                RefreshTaskSymbols();

            // По умолчанию одна строка соответствия семейств.
            AddTaskRow();
        }

        public bool TryGetSettings(out ProcessingSettings settings)
        {
            settings = _settings;
            return settings != null;
        }

        private void AddTaskRow()
        {
            var row = new TransferTaskRow
            {
                Title = "Задание " + (Tasks.Count + 1),
                TaskSymbol = TaskSymbols.FirstOrDefault(x => x.IsSuggested) ?? TaskSymbols.FirstOrDefault(),
                OpeningSymbol = OpeningSymbols.FirstOrDefault(x => x.IsSuggested) ?? OpeningSymbols.FirstOrDefault()
            };

            Tasks.Add(row);
            Renumber();
            RefreshWindowSize();
        }

        private void Renumber()
        {
            for (int i = 0; i < Tasks.Count; i++)
            {
                Tasks[i].Title = "Задание " + (i + 1);
                Tasks[i].CanDelete = i > 0;
            }
        }

        private void RefreshTaskSymbols()
        {
            var previous = Tasks.Select(t => t.TaskSymbol).ToList();

            TaskSymbols.Clear();
            foreach (FamilyOption option in RevitModelExplorer.FilterTaskSymbols(
                _allTaskSymbols, LinkedModelCombo.SelectedItem as LinkedModelInfo))
            {
                TaskSymbols.Add(option);
            }

            for (int i = 0; i < Tasks.Count; i++)
            {
                FamilyOption found = FindEquivalent(TaskSymbols, previous[i]);
                if (SameSymbol(previous[i], found))
                    continue;

                Tasks[i].TaskSymbol = found;
                Tasks[i].IsConfigured = false;
                Tasks[i].Mappings = new List<ParameterMappingRow>();
            }
        }

        private static FamilyOption FindEquivalent(
            IEnumerable<FamilyOption> options,
            FamilyOption expected)
        {
            if (expected == null)
                return null;

            return options.FirstOrDefault(x => SameSymbol(x, expected));
        }

        private static bool SameSymbol(FamilyOption left, FamilyOption right)
        {
            if (ReferenceEquals(left, right))
                return true;
            if (left == null || right == null)
                return false;

            if (left.Symbol != null && right.Symbol != null &&
                left.Symbol.Id.IntegerValue == right.Symbol.Id.IntegerValue)
            {
                return string.Equals(left.SourceModelName, right.SourceModelName,
                    StringComparison.OrdinalIgnoreCase);
            }

            return string.Equals(left.DisplayName, right.DisplayName, StringComparison.OrdinalIgnoreCase);
        }

        private bool ValidateRow(TransferTaskRow row, out string error)
        {
            error = string.Empty;

            if (row == null)
            {
                error = "Строка задания не найдена.";
                return false;
            }

            if (row.TaskSymbol == null)
            {
                error = "Выберите семейство задания ОВиВК.";
                return false;
            }

            if (row.OpeningSymbol == null)
            {
                error = "Выберите семейство отверстия КР.";
                return false;
            }

            if (RevitModelExplorer.GetParameterOptions(row.TaskSymbol).Count == 0)
            {
                error = "В выбранном семействе задания ОВиВК нет параметров для сопоставления.";
                return false;
            }

            if (RevitModelExplorer.GetTargetParameterOptions(row.OpeningSymbol).Count == 0)
            {
                error = "В выбранном семействе отверстия КР нет доступных параметров для сопоставления.";
                return false;
            }

            return true;
        }

        private bool ValidateAll(out string error)
        {
            error = string.Empty;

            if (LinkedModelCombo.SelectedItem == null)
            {
                error = "Выберите связанную модель с заданиями ОВиВК.";
                return false;
            }

            if (Tasks.Count == 0)
            {
                error = "Добавьте хотя бы одно задание для переноса.";
                return false;
            }

            foreach (TransferTaskRow row in Tasks)
            {
                if (!ValidateRow(row, out error))
                    return false;

                if (!row.IsConfigured || row.Mappings == null || row.Mappings.Count == 0)
                {
                    error = string.Format(
                        "Для задания «{0}» не настроено сопоставление параметров. " +
                        "Нажмите кнопку «Параметры...».", row.Title);
                    return false;
                }

                foreach (ParameterMappingRow mapping in row.Mappings)
                {
                    bool hasSource = !string.IsNullOrWhiteSpace(mapping.SourceParameter);
                    bool hasTarget = !string.IsNullOrWhiteSpace(mapping.TargetParameter);

                    if (!hasSource && !hasTarget)
                        continue;

                    if (!hasSource || !hasTarget)
                    {
                        error = string.Format(
                            "В задании <{0}> строка сопоставления заполнена не полностью. Заполните оба параметра или очистите строку.",
                            row.Title);
                        return false;
                    }
                }
            }

            return true;
        }

        private void LinkedModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            RefreshTaskSymbols();
        }

        private void SymbolCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var row = element == null ? null : element.DataContext as TransferTaskRow;
            if (row == null)
                return;

            row.IsConfigured = false;
            row.Mappings = new List<ParameterMappingRow>();
        }

        private void ConfigureMapping_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var element = sender as FrameworkElement;
                var row = element == null
                    ? null
                    : (element.Tag as TransferTaskRow ?? element.DataContext as TransferTaskRow);

                string error;
                if (!ValidateRow(row, out error))
                {
                    MessageBox.Show(this, error, "Проверка семейств",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var window = new MappingWindow(
                    row,
                    RevitModelExplorer.GetParameterOptions(row.TaskSymbol),
                    RevitModelExplorer.GetTargetParameterOptions(row.OpeningSymbol),
                    ModelName)
                {
                    Owner = this
                };

                if (window.ShowDialog() == true)
                {
                    row.Mappings = window.Mappings;
                    row.IsConfigured = true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Не удалось открыть окно сопоставления параметров:\n\n" + ex,
                    "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddTask_Click(object sender, RoutedEventArgs e)
        {
            AddTaskRow();
        }

        private void RemoveTask_Click(object sender, RoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var row = element == null ? null : element.Tag as TransferTaskRow;
            if (row == null)
                return;

            if (!row.CanDelete || Tasks.Count <= 1)
            {
                MessageBox.Show(this, "Первое задание удалять нельзя.",
                    "Удаление задания", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Tasks.Remove(row);
            Renumber();
            RefreshWindowSize();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            string error;
            if (!ValidateAll(out error))
            {
                MessageBox.Show(this, error, "Проверка настроек",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            _settings = new ProcessingSettings
            {
                SelectedLinkedModel = LinkedModelCombo.SelectedItem as LinkedModelInfo,
                Tasks = Tasks.Select(row => new TransferTaskSettings
                {
                    TaskSymbol = row.TaskSymbol,
                    OpeningSymbol = row.OpeningSymbol,
                    Mappings = row.Mappings.Select(m => m.Clone()).ToList()
                }).ToList()
            };

            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Пересчитывает размеры окна при добавлении/удалении строк заданий.
        /// </summary>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _sizeRefreshEnabled = true;
            RefreshWindowSize();
        }

        private void RefreshWindowSize()
        {
            if (!_sizeRefreshEnabled || !IsLoaded || WindowState != WindowState.Normal)
                return;

            SizeToContent = SizeToContent.Manual;
            UpdateLayout();
            SizeToContent = SizeToContent.WidthAndHeight;
        }
    }
}

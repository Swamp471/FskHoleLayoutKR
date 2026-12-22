using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    /// <summary>
    /// Модальное окно заданий одного действия: настройка пар «семейство задания ИОС —
    /// семейство отверстия КР» и сопоставления параметров. Изменения применяются
    /// только по кнопке «Сохранить», «Отмена» и закрытие окна их отбрасывают.
    /// </summary>
    public partial class ActionTasksWindow : Window
    {
        private readonly TransferActionRow _action;
        private readonly List<FamilyOption> _allTaskSymbols;
        private bool _initializing;

        public ObservableCollection<TransferTaskRow> Tasks { get; private set; }

        public ObservableCollection<FamilyOption> TaskSymbols { get; private set; }

        public ObservableCollection<FamilyOption> OpeningSymbols { get; private set; }

        public List<TransferTaskRow> SavedTasks { get; private set; }

        public string DllVersion { get; private set; }

        public ActionTasksWindow(
            TransferActionRow action,
            IEnumerable<FamilyOption> taskSymbols,
            IEnumerable<FamilyOption> openingSymbols,
            string modelName = null)
        {
            InitializeComponent();

            DllVersion = "ver. " + FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location).FileVersion;

            _action = action;
            _allTaskSymbols = taskSymbols == null
                ? new List<FamilyOption>()
                : taskSymbols.ToList();

            TaskSymbols = new ObservableCollection<FamilyOption>();
            OpeningSymbols = new ObservableCollection<FamilyOption>(
                openingSymbols == null ? Enumerable.Empty<FamilyOption>() : openingSymbols);

            // Работаем с копиями строк: при отмене настройки действия не меняются.
            Tasks = new ObservableCollection<TransferTaskRow>(
                action.Tasks == null
                    ? Enumerable.Empty<TransferTaskRow>()
                    : action.Tasks.Select(task => task.Clone()));

            DataContext = this;

            // В шапке — текущая модель КР, как в главном окне и остальных окнах плагина.
            HeaderBar.ModelName = string.IsNullOrWhiteSpace(modelName) ? "—" : modelName;
            ActionText.Text = "Модель с заданиями ИОС: " +
                (action.LinkedModel == null ? "не выбрана" : action.LinkedModel.ToString());

            _initializing = true;
            try
            {
                RefreshTaskSymbols();

                // Если заданий ещё нет — одна строка с предложенными семействами.
                if (Tasks.Count == 0)
                {
                    AddTaskRow();
                }
                else
                {
                    Renumber();
                }
            }
            finally
            {
                _initializing = false;
            }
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
                _allTaskSymbols, _action.LinkedModel))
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

        private void SymbolCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializing)
                return;

            var combo = sender as ComboBox;
            var row = combo == null ? null : combo.DataContext as TransferTaskRow;
            if (row == null)
                return;

            var selected = combo.SelectedItem as FamilyOption;
            bool isTaskColumn = string.Equals(combo.Tag as string, "Task", StringComparison.Ordinal);

            // Привязка SelectedItem односторонняя: во время инициализации строки
            // SelectedItem уже равен сохранённому семейству, и сброса не происходит.
            if (isTaskColumn)
            {
                if (SameSymbol(row.TaskSymbol, selected))
                    return;
                row.TaskSymbol = selected;
            }
            else
            {
                if (SameSymbol(row.OpeningSymbol, selected))
                    return;
                row.OpeningSymbol = selected;
            }

            row.IsConfigured = false;
            row.Mappings = new List<ParameterMappingRow>();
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
                error = string.Format("{0}: выберите семейство задания ИОС.", row.Title);
                return false;
            }

            if (row.OpeningSymbol == null)
            {
                error = string.Format("{0}: выберите семейство отверстия КР.", row.Title);
                return false;
            }

            if (RevitModelExplorer.GetParameterOptions(row.TaskSymbol).Count == 0)
            {
                error = string.Format(
                    "{0}: в выбранном семействе задания ИОС нет параметров для сопоставления.",
                    row.Title);
                return false;
            }

            if (RevitModelExplorer.GetTargetParameterOptions(row.OpeningSymbol).Count == 0)
            {
                error = string.Format(
                    "{0}: в выбранном семействе отверстия КР нет доступных параметров для сопоставления.",
                    row.Title);
                return false;
            }

            if (!row.IsConfigured || row.Mappings == null || row.Mappings.Count == 0)
            {
                error = string.Format(
                    "{0}: не настроено сопоставление параметров. Нажмите кнопку «Параметры...».",
                    row.Title);
                return false;
            }

            string structureError;
            if (!MappingValidation.ValidateStructure(row.Mappings, out structureError))
            {
                error = string.Format("{0}: {1}", row.Title, structureError);
                return false;
            }

            return true;
        }

        private bool ValidateAll(out string error)
        {
            error = string.Empty;

            if (Tasks.Count == 0)
            {
                error = "Добавьте хотя бы одно задание для переноса.";
                return false;
            }

            foreach (TransferTaskRow row in Tasks)
            {
                if (!ValidateRow(row, out error))
                    return false;
            }

            return true;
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
                if (!ValidateRowForMapping(row, out error))
                {
                    MessageBox.Show(this, error, "Проверка семейств",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var window = new MappingWindow(
                    row,
                    RevitModelExplorer.GetParameterOptions(row.TaskSymbol),
                    RevitModelExplorer.GetTargetParameterOptions(row.OpeningSymbol),
                    HeaderBar.ModelName)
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

        private bool ValidateRowForMapping(TransferTaskRow row, out string error)
        {
            error = string.Empty;

            if (row == null)
            {
                error = "Строка задания не найдена.";
                return false;
            }

            if (row.TaskSymbol == null)
            {
                error = "Выберите семейство задания ИОС.";
                return false;
            }

            if (row.OpeningSymbol == null)
            {
                error = "Выберите семейство отверстия КР.";
                return false;
            }

            if (RevitModelExplorer.GetParameterOptions(row.TaskSymbol).Count == 0)
            {
                error = "В выбранном семействе задания ИОС нет параметров для сопоставления.";
                return false;
            }

            if (RevitModelExplorer.GetTargetParameterOptions(row.OpeningSymbol).Count == 0)
            {
                error = "В выбранном семействе отверстия КР нет доступных параметров для сопоставления.";
                return false;
            }

            return true;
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

            SavedTasks = Tasks.Select(row => row.Clone()).ToList();
            DialogResult = true;
            Close();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (WindowState != WindowState.Normal)
                return;

            // Ждём завершения первичной раскладки с SizeToContent="Height",
            // затем фиксируем высоту, чтобы окно можно было менять вручную,
            // а колонки строк рассчитывались по конечной ширине окна.
            Dispatcher.BeginInvoke(
                DispatcherPriority.ApplicationIdle,
                new Action(() =>
                {
                    if (WindowState != WindowState.Normal)
                        return;

                    double initialHeight = ActualHeight;
                    SizeToContent = SizeToContent.Manual;
                    if (!double.IsNaN(initialHeight) && initialHeight > 0)
                        Height = initialHeight;
                }));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    /// <summary>
    /// Главная форма: список действий «модель с заданиями ИОС + задания для переноса».
    /// </summary>
    public partial class MainWindow : Window
    {
        private readonly List<LinkedModelInfo> _linkedModels;
        private readonly List<FamilyOption> _allTaskSymbols;
        private readonly List<FamilyOption> _openingSymbols;
        private ProcessingSettings _settings;
        private bool _suppressModelChange;

        public ObservableCollection<TransferActionRow> Actions { get; private set; }

        public string ModelName { get; private set; }

        public string DllVersion { get; private set; }

        public MainWindow(
            IEnumerable<LinkedModelInfo> linkedModels,
            IEnumerable<FamilyOption> taskSymbols,
            IEnumerable<FamilyOption> openingSymbols,
            string modelName = null)
        {
            InitializeComponent();

            DllVersion = "ver. " + FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location).FileVersion;
            ModelName = string.IsNullOrWhiteSpace(modelName) ? "—" : modelName;
            HeaderBar.ModelName = ModelName;

            _linkedModels = linkedModels == null
                ? new List<LinkedModelInfo>()
                : linkedModels.ToList();
            _allTaskSymbols = taskSymbols == null
                ? new List<FamilyOption>()
                : taskSymbols.ToList();
            _openingSymbols = openingSymbols == null
                ? new List<FamilyOption>()
                : openingSymbols.ToList();

            Actions = new ObservableCollection<TransferActionRow>();
            DataContext = this;

            // По умолчанию одно действие с первой свободной моделью.
            AddActionRow();
        }

        public bool TryGetSettings(out ProcessingSettings settings)
        {
            settings = _settings;
            return settings != null;
        }

        private void AddActionRow()
        {
            var row = new TransferActionRow
            {
                LinkedModel = FindFreeModel(),
                Tasks = new List<TransferTaskRow>()
            };

            Actions.Add(row);
            RenumberActions();
            RefreshAvailableModels();
            UpdateAddActionState();
        }

        private LinkedModelInfo FindFreeModel()
        {
            return _linkedModels.FirstOrDefault(model =>
                !Actions.Any(action => SameModel(action.LinkedModel, model)));
        }

        private static bool SameModel(LinkedModelInfo left, LinkedModelInfo right)
        {
            if (ReferenceEquals(left, right))
                return true;

            if (left == null || right == null)
                return false;

            return string.Equals(left.Name ?? string.Empty, right.Name ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }

        private void RenumberActions()
        {
            for (int i = 0; i < Actions.Count; i++)
            {
                Actions[i].Title = "Действие " + (i + 1);
                Actions[i].CanDelete = i > 0;
            }
        }

        /// <summary>
        /// Обновляет списки моделей в действиях: модель, занятая в другом действии,
        /// не предлагается. Текущий выбор строки не трогаем.
        /// </summary>
        private void RefreshAvailableModels()
        {
            _suppressModelChange = true;
            try
            {
                foreach (TransferActionRow row in Actions)
                {
                    List<LinkedModelInfo> allowed = _linkedModels
                        .Where(model => ReferenceEquals(model, row.LinkedModel) ||
                                        !Actions.Any(other => !ReferenceEquals(other, row) &&
                                                              SameModel(other.LinkedModel, model)))
                        .ToList();

                    // Удаляем только ставшие недоступными модели, чтобы не сбросить выбор.
                    for (int i = row.AvailableModels.Count - 1; i >= 0; i--)
                    {
                        LinkedModelInfo current = row.AvailableModels[i];
                        if (!ReferenceEquals(current, row.LinkedModel) &&
                            !allowed.Any(model => ReferenceEquals(model, current)))
                        {
                            row.AvailableModels.RemoveAt(i);
                        }
                    }

                    foreach (LinkedModelInfo model in allowed)
                    {
                        if (!row.AvailableModels.Any(current => ReferenceEquals(current, model)))
                            row.AvailableModels.Add(model);
                    }
                }
            }
            finally
            {
                _suppressModelChange = false;
            }
        }

        private void UpdateAddActionState()
        {
            bool hasFreeModel = FindFreeModel() != null;
            AddActionButton.IsEnabled = hasFreeModel;

            if (hasFreeModel)
            {
                AddActionButton.ToolTip = null;
                return;
            }

            AddActionButton.ToolTip = _linkedModels.Count == 0
                ? "В активной модели не найдено связанных моделей ИОС."
                : "Все связанные модели ИОС уже добавлены.";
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

        private bool ValidateAll(out string error, out TransferActionRow failedAction)
        {
            error = string.Empty;
            failedAction = null;

            if (Actions.Count == 0)
            {
                error = "Добавьте хотя бы одну модель.";
                return false;
            }

            foreach (TransferActionRow action in Actions)
            {
                failedAction = action;

                if (action.LinkedModel == null)
                {
                    error = string.Format(
                        "{0}: выберите связанную модель с заданиями ИОС.", action.Title);
                    return false;
                }

                if (action.Tasks == null || action.Tasks.Count == 0)
                {
                    error = string.Format(
                        "{0}: настройте семейства для переноса — нажмите кнопку «Настройка».",
                        action.Title);
                    return false;
                }

                if (!action.IsConfigured)
                {
                    error = string.Format(
                        "{0}: семейства не настроены. Нажмите кнопку «Настройка».",
                        action.Title);
                    return false;
                }

                foreach (TransferTaskRow row in action.Tasks)
                {
                    string rowError;
                    if (!ValidateRow(row, out rowError))
                    {
                        error = string.Format("{0}: {1}", action.Title, rowError);
                        return false;
                    }

                    if (!row.IsConfigured || row.Mappings == null || row.Mappings.Count == 0)
                    {
                        error = string.Format(
                            "{0}: для задания «{1}» не настроено сопоставление параметров. " +
                            "Нажмите кнопку «Параметры...».", action.Title, row.Title);
                        return false;
                    }

                    string structureError;
                    if (!MappingValidation.ValidateStructure(row.Mappings, out structureError))
                    {
                        error = string.Format(
                            "{0}: задание «{1}»: {2}", action.Title, row.Title, structureError);
                        return false;
                    }
                }
            }

            failedAction = null;
            return true;
        }

        /// <summary>
        /// Переводит фокус на проблемную модель: прокручивает список к строке
        /// и ставит фокус на её поле выбора модели или кнопку «Настройка».
        /// </summary>
        private void FocusAction(TransferActionRow row)
        {
            if (row == null)
                return;

            ActionsList.UpdateLayout();
            var container = ActionsList.ItemContainerGenerator.ContainerFromItem(row) as FrameworkElement;
            if (container == null)
                return;

            container.BringIntoView();

            Control target = null;
            if (row.LinkedModel == null)
            {
                target = FindDescendant<ComboBox>(container);
            }
            else
            {
                target = FindDescendant<Button>(container,
                    button => ReferenceEquals(button.Tag, row));
            }

            if (target != null)
            {
                target.Focus();
                Keyboard.Focus(target);
            }
        }

        private static T FindDescendant<T>(DependencyObject root, Predicate<T> predicate = null)
            where T : DependencyObject
        {
            if (root == null)
                return null;

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                var typed = child as T;
                if (typed != null && (predicate == null || predicate(typed)))
                    return typed;

                T nested = FindDescendant(child, predicate);
                if (nested != null)
                    return nested;
            }

            return null;
        }

        private void ActionModelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressModelChange)
                return;

            var combo = sender as ComboBox;
            var row = combo == null ? null : combo.DataContext as TransferActionRow;
            if (row == null)
                return;

            var newModel = combo.SelectedItem as LinkedModelInfo;
            if (SameModel(newModel, row.LinkedModel))
                return;

            if (row.IsConfigured || (row.Tasks != null && row.Tasks.Count > 0))
            {
                MessageBoxResult result = MessageBox.Show(this,
                    "Сменить модель?\nНастроенные семейства будут сброшены.",
                    "Смена модели", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                {
                    _suppressModelChange = true;
                    try
                    {
                        combo.SelectedItem = row.LinkedModel;
                    }
                    finally
                    {
                        _suppressModelChange = false;
                    }
                    return;
                }
            }

            row.LinkedModel = newModel;
            row.Tasks = new List<TransferTaskRow>();
            row.IsConfigured = false;
            RefreshAvailableModels();
            UpdateAddActionState();
        }

        private void ConfigureAction_Click(object sender, RoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var row = element == null ? null : element.Tag as TransferActionRow;
            if (row == null)
                return;

            if (row.LinkedModel == null)
            {
                MessageBox.Show(this, "Сначала выберите модель с заданиями ИОС.",
                    "Проверка модели", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                var window = new ActionTasksWindow(row, _allTaskSymbols, _openingSymbols, ModelName)
                {
                    Owner = this
                };

                if (window.ShowDialog() == true)
                {
                    row.Tasks = window.SavedTasks;
                    row.IsConfigured = true;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Не удалось открыть окно настройки семейств:\n\n" + ex,
                    "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddAction_Click(object sender, RoutedEventArgs e)
        {
            if (FindFreeModel() == null)
            {
                UpdateAddActionState();
                return;
            }

            AddActionRow();
        }

        private void RemoveAction_Click(object sender, RoutedEventArgs e)
        {
            var element = sender as FrameworkElement;
            var row = element == null ? null : element.Tag as TransferActionRow;
            if (row == null)
                return;

            if (!row.CanDelete || Actions.Count <= 1)
            {
                MessageBox.Show(this, "Единственную модель удалять нельзя.",
                    "Удаление модели", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (row.IsConfigured)
            {
                int number = Actions.IndexOf(row) + 1;
                MessageBoxResult result = MessageBox.Show(this,
                    string.Format("Удалить модель {0}?", number),
                    "Удаление модели", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (result != MessageBoxResult.Yes)
                    return;
            }

            Actions.Remove(row);
            RenumberActions();
            RefreshAvailableModels();
            UpdateAddActionState();
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            string error;
            TransferActionRow failedAction;
            if (!ValidateAll(out error, out failedAction))
            {
                MessageBox.Show(this, error, "Проверка настроек",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                FocusAction(failedAction);
                return;
            }

            _settings = new ProcessingSettings
            {
                Actions = Actions.Select(action => new TransferActionSettings
                {
                    LinkedModel = action.LinkedModel,
                    Tasks = action.Tasks.Select(row => new TransferTaskSettings
                    {
                        TaskSymbol = row.TaskSymbol,
                        OpeningSymbol = row.OpeningSymbol,
                        Mappings = row.Mappings.Select(m => m.Clone()).ToList()
                    }).ToList()
                }).ToList()
            };

            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Фиксирует стартовую высоту, рассчитанную по содержимому,
        /// чтобы дальше окно можно было свободно изменять вручную.
        /// </summary>
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (WindowState != WindowState.Normal)
                return;

            // Ждём завершения первичной раскладки с SizeToContent="Height",
            // затем фиксируем высоту, чтобы окно можно было менять вручную.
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

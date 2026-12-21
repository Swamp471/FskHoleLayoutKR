using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Autodesk.Revit.DB;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Views
{
    /// <summary>
    /// Отдельное окно сопоставления параметров для одного задания переноса.
    /// </summary>
    public partial class MappingWindow : Window
    {
        private readonly TransferTaskRow _row;
        private readonly List<ParameterOption> _sourceOptions;
        private readonly List<ParameterOption> _targetOptions;
        private readonly ObservableCollection<ParameterMappingRow> _dimensionalRows;
        private readonly ObservableCollection<ParameterMappingRow> _otherRows;
        private bool _sizeRefreshEnabled;

        public string DllVersion { get; private set; }

        public MappingWindow(
            TransferTaskRow row,
            IEnumerable<ParameterOption> sourceOptions,
            IEnumerable<ParameterOption> targetOptions,
            string modelName = null)
        {
            InitializeComponent();

            DllVersion = "ver. " + FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location).FileVersion;

            HeaderBar.ModelName = string.IsNullOrWhiteSpace(modelName) ? "—" : modelName;

            _row = row;
            _sourceOptions = sourceOptions == null
                ? new List<ParameterOption>()
                : sourceOptions.ToList();
            _targetOptions = targetOptions == null
                ? new List<ParameterOption>()
                : targetOptions.ToList();

            _dimensionalRows = new ObservableCollection<ParameterMappingRow>();
            _otherRows = new ObservableCollection<ParameterMappingRow>();

            DimensionalRows.ItemsSource = _dimensionalRows;
            OtherRows.ItemsSource = _otherRows;

            TaskSymbolText.Text = row == null || row.TaskSymbol == null
                ? string.Empty
                : "Семейство задания ИОС: " + row.TaskSymbol.DisplayName;
            OpeningSymbolText.Text = row == null || row.OpeningSymbol == null
                ? string.Empty
                : "Семейство отверстия КР: " + row.OpeningSymbol.DisplayName;

            bool restoring = row != null && row.IsConfigured &&
                             row.Mappings != null && row.Mappings.Count > 0;

            if (restoring)
            {
                RestoreMappings(row.Mappings);
            }
            else
            {
                AddDimensionalRow(MappingDefaults.Height, MappingDefaults.HeightKeyword);
                AddDimensionalRow(MappingDefaults.Width, MappingDefaults.WidthKeyword);
                AddOtherRow();
            }
        }

        public List<ParameterMappingRow> Mappings { get; private set; }

        /// <summary>
        /// Ищет параметр для значения по умолчанию: сначала точное совпадение
        /// с ДСК1_Высота / ДСК1_Ширина, затем имя, содержащее это полное имя,
        /// затем имя, содержащее ключевое слово «Высота» / «Ширина».
        /// </summary>
        private static ParameterOption FindDefaultOption(
            IEnumerable<ParameterOption> options,
            string preferredName,
            string keyword)
        {
            List<ParameterOption> available = (options ?? Enumerable.Empty<ParameterOption>())
                .Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name))
                .ToList();

            ParameterOption exact = available.FirstOrDefault(
                p => string.Equals(p.Name, preferredName, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
                return exact;

            ParameterOption containsPreferredName = available
                .Where(p => p.Name.IndexOf(preferredName, StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderBy(p => p.Name.Length)
                .FirstOrDefault();
            if (containsPreferredName != null)
                return containsPreferredName;

            if (!string.IsNullOrWhiteSpace(keyword))
            {
                ParameterOption containsKeyword = available
                    .Where(p => p.Name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    .OrderBy(p => p.Name.Length)
                    .FirstOrDefault();
                if (containsKeyword != null)
                    return containsKeyword;
            }

            // Ничего похожего нет — оставляем параметр пустым для ручного выбора.
            return null;
        }

        private void AddDimensionalRow(string preferredName, string keyword)
        {
            var row = new ParameterMappingRow(true, "Габариты", _sourceOptions, _targetOptions);

            ParameterOption source = FindDefaultOption(_sourceOptions, preferredName, keyword);
            row.SourceParameter = source == null ? null : source.Name;

            ParameterOption target = FindDefaultOption(row.TargetParameters, preferredName, keyword);
            row.TargetParameter = target == null ? null : target.Name;

            _dimensionalRows.Add(row);
        }

        private void AddOtherRow()
        {
            // Дополнительная строка необязательна — по умолчанию оставляем её пустой.
            var row = new ParameterMappingRow(false, "Информация", _sourceOptions, _targetOptions);

            _otherRows.Add(row);
            RefreshOtherRowDeletability();
            RefreshWindowSize();
        }

        private void RefreshOtherRowDeletability()
        {
            for (int i = 0; i < _otherRows.Count; i++)
            {
                _otherRows[i].CanDelete = i > 0;
                _otherRows[i].CanClear = i == 0;
            }
        }

        private void ClearOtherRow_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var row = button == null ? null : button.Tag as ParameterMappingRow;
            if (row == null)
                return;

            row.SourceParameter = null;
            row.TargetParameter = null;
        }

        private void RestoreMappings(IEnumerable<ParameterMappingRow> saved)
        {
            foreach (ParameterMappingRow source in saved)
            {
                var row = new ParameterMappingRow(
                    source.IsDimensional, source.Group, _sourceOptions, _targetOptions);
                row.SourceParameter = source.SourceParameter;
                row.TargetParameter = source.TargetParameter;

                if (source.IsDimensional)
                    _dimensionalRows.Add(row);
                else
                    _otherRows.Add(row);
            }

            if (_dimensionalRows.Count == 0)
            {
                AddDimensionalRow(MappingDefaults.Height, MappingDefaults.HeightKeyword);
                AddDimensionalRow(MappingDefaults.Width, MappingDefaults.WidthKeyword);
            }

            if (_otherRows.Count == 0)
                AddOtherRow();

            RefreshOtherRowDeletability();
        }

        private void AddOtherRow_Click(object sender, RoutedEventArgs e)
        {
            AddOtherRow();
        }

        private void RemoveOtherRow_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as FrameworkElement;
            var row = button == null ? null : button.Tag as ParameterMappingRow;
            if (row == null)
                return;

            if (!row.CanDelete || _otherRows.Count <= 1)
            {
                MessageBox.Show(this,
                    "Первую строку сопоставления остальных параметров удалять нельзя.",
                    "Удаление строки", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            _otherRows.Remove(row);
            RefreshOtherRowDeletability();
            RefreshWindowSize();
        }

        private bool Validate(out string error)
        {
            error = string.Empty;

            foreach (ParameterMappingRow row in _dimensionalRows)
            {
                if (!MappingValidation.IsComplete(row))
                {
                    error = "В строке \"Габаритные параметры\" не выбран один из параметров.";
                    return false;
                }

                if (!AreCompatible(row))
                {
                    error = string.Format(
                        "Параметры <{0}> → <{1}> несовместимы по типу.",
                        row.SourceParameter, row.TargetParameter);
                    return false;
                }
            }

            foreach (ParameterMappingRow row in _otherRows)
            {
                // Дополнительные строки необязательны: пустая строка пропускается.
                if (MappingValidation.IsEmpty(row))
                    continue;

                if (!MappingValidation.IsComplete(row))
                {
                    error = "В строке \"Остальные параметры\" заполнен только один параметр. Заполните оба или очистите строку.";
                    return false;
                }

                if (!AreCompatible(row))
                {
                    error = string.Format(
                        "Параметры <{0}> → <{1}> несовместимы по типу.",
                        row.SourceParameter, row.TargetParameter);
                    return false;
                }
            }

            return true;
        }

        private static bool AreCompatible(ParameterMappingRow row)
        {
            if (row == null)
                return false;

            ParameterOption source = row.SourceParameters.FirstOrDefault(
                p => string.Equals(p.Name, row.SourceParameter, StringComparison.OrdinalIgnoreCase));
            ParameterOption target = row.TargetParameters.FirstOrDefault(
                p => string.Equals(p.Name, row.TargetParameter, StringComparison.OrdinalIgnoreCase));

            return source != null && target != null &&
                   ParameterCompatibility.IsCompatible(source.Type, target.Type);
        }
        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            string error;
            if (!Validate(out error))
            {
                MessageBox.Show(this, error, "Проверка сопоставления",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Mappings = _dimensionalRows.Concat(_otherRows)
                .Select(row => row.Clone())
                .ToList();

            DialogResult = true;
            Close();
        }

        /// <summary>
        /// Принудительно пересчитывает размер окна после добавления/удаления строк.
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

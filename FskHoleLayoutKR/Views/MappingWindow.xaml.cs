using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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

        public MappingWindow(
            TransferTaskRow row,
            IEnumerable<ParameterOption> sourceOptions,
            IEnumerable<ParameterOption> targetOptions,
            string modelName = null)
        {
            InitializeComponent();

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
                : "Семейство задания ОВиВК: " + row.TaskSymbol.DisplayName;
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
                AddDimensionalRow(MappingDefaults.Height);
                AddDimensionalRow(MappingDefaults.Width);
                AddOtherRow();
            }
        }

        public List<ParameterMappingRow> Mappings { get; private set; }

        private static ParameterOption FindByName(
            IEnumerable<ParameterOption> options, string name)
        {
            return options.FirstOrDefault(
                p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        private void AddDimensionalRow(string preferredName)
        {
            var row = new ParameterMappingRow(true, "Габариты", _sourceOptions, _targetOptions);

            ParameterOption source = FindByName(_sourceOptions, preferredName) ?? _sourceOptions.FirstOrDefault();
            row.SourceParameter = source == null ? null : source.Name;

            var target = FindByName(row.TargetParameters, preferredName) ?? row.TargetParameters.FirstOrDefault();
            row.TargetParameter = target == null ? null : target.Name;

            _dimensionalRows.Add(row);
        }

        private void AddOtherRow()
        {
            var row = new ParameterMappingRow(false, "Информация", _sourceOptions, _targetOptions);

            if (_sourceOptions.Count > 0)
                row.SourceParameter = _sourceOptions[0].Name;

            var compatible = row.TargetParameters.ToList();
            if (compatible.Count > 0)
                row.TargetParameter = compatible[0].Name;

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
                AddDimensionalRow(MappingDefaults.Height);
                AddDimensionalRow(MappingDefaults.Width);
            }

            if (_otherRows.Count == 0)
            {
                var row = new ParameterMappingRow(false, "Информация", _sourceOptions, _targetOptions);
                if (_sourceOptions.Count > 0)
                    row.SourceParameter = _sourceOptions[0].Name;
                var compatible = row.TargetParameters.ToList();
                if (compatible.Count > 0)
                    row.TargetParameter = compatible[0].Name;
                _otherRows.Add(row);
            }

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
                if (string.IsNullOrWhiteSpace(row.SourceParameter) ||
                    string.IsNullOrWhiteSpace(row.TargetParameter))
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
                bool hasSource = !string.IsNullOrWhiteSpace(row.SourceParameter);
                bool hasTarget = !string.IsNullOrWhiteSpace(row.TargetParameter);

                if (!hasSource && !hasTarget)
                    continue;

                if (!hasSource || !hasTarget)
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

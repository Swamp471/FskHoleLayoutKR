using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using FskHoleLayoutKR.Services;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Строка сопоставления параметра задания ИОС параметру отверстия КР.
    /// Список параметров справа автоматически фильтруется по типу выбранного
    /// параметра слева.
    /// </summary>
    public class ParameterMappingRow : INotifyPropertyChanged
    {
        private readonly List<ParameterOption> _allSourceOptions;
        private readonly List<ParameterOption> _allTargetOptions;
        private string _sourceParameter;
        private string _targetParameter;
        private bool _canDelete;
        private bool _canClear;

        public ParameterMappingRow(
            bool isDimensional,
            string group,
            IEnumerable<ParameterOption> sourceOptions,
            IEnumerable<ParameterOption> targetOptions)
        {
            IsDimensional = isDimensional;
            Group = group;
            _canDelete = !isDimensional;

            _allSourceOptions = sourceOptions == null
                ? new List<ParameterOption>()
                : sourceOptions.ToList();
            _allTargetOptions = targetOptions == null
                ? new List<ParameterOption>()
                : targetOptions.ToList();

            SourceParameters = new ObservableCollection<ParameterOption>(_allSourceOptions);
            TargetParameters = new ObservableCollection<ParameterOption>(_allTargetOptions);
        }

        public string Group { get; set; }

        public bool IsDimensional { get; private set; }

        public bool IsSourceEditable
        {
            get { return true; }
        }

        public bool CanDelete
        {
            get { return _canDelete; }
            set
            {
                if (_canDelete == value) return;
                _canDelete = value;
                OnPropertyChanged("CanDelete");
            }
        }

        public bool CanClear
        {
            get { return _canClear; }
            set
            {
                if (_canClear == value) return;
                _canClear = value;
                OnPropertyChanged("CanClear");
            }
        }

        public ObservableCollection<ParameterOption> SourceParameters { get; private set; }

        public ObservableCollection<ParameterOption> TargetParameters { get; private set; }

        public string SourceParameter
        {
            get { return _sourceParameter; }
            set
            {
                if (string.Equals(_sourceParameter, value, StringComparison.Ordinal))
                    return;

                _sourceParameter = value;
                OnPropertyChanged("SourceParameter");
                OnPropertyChanged("SourceTypeText");
                RefreshTargetParameters();
            }
        }

        public string TargetParameter
        {
            get { return _targetParameter; }
            set
            {
                if (string.Equals(_targetParameter, value, StringComparison.Ordinal))
                    return;

                _targetParameter = value;
                OnPropertyChanged("TargetParameter");
            }
        }

        public string SourceTypeText
        {
            get
            {
                var option = _allSourceOptions.FirstOrDefault(
                    p => string.Equals(p.Name, _sourceParameter, StringComparison.OrdinalIgnoreCase));
                return option == null ? string.Empty : option.TypeName;
            }
        }

        public ParameterMappingRow Clone()
        {
            var copy = new ParameterMappingRow(IsDimensional, Group, _allSourceOptions, _allTargetOptions);
            copy.SourceParameter = SourceParameter;
            copy.TargetParameter = TargetParameter;
            return copy;
        }

        private void RefreshTargetParameters()
        {
            var source = _allSourceOptions.FirstOrDefault(
                p => string.Equals(p.Name, _sourceParameter, StringComparison.OrdinalIgnoreCase));

            var allowed = source == null
                ? _allTargetOptions
                : _allTargetOptions
                    .Where(t => ParameterCompatibility.IsCompatible(source.Type, t.Type))
                    .ToList();

            TargetParameters.Clear();
            foreach (ParameterOption option in allowed)
                TargetParameters.Add(option);

            bool targetStillValid = allowed.Any(
                t => string.Equals(t.Name, _targetParameter, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrEmpty(_targetParameter) && !targetStillValid)
            {
                _targetParameter = null;
                OnPropertyChanged("TargetParameter");
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
                handler(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Одна строка главной формы: соответствие семейства задания ИОС
    /// и семейства отверстия КР со своим окном маппинга параметров.
    /// </summary>
    public class TransferTaskRow : INotifyPropertyChanged
    {
        private string _title;
        private FamilyOption _taskSymbol;
        private FamilyOption _openingSymbol;
        private bool _isConfigured;
        private bool _canDelete;

        public TransferTaskRow()
        {
            Mappings = new List<ParameterMappingRow>();
        }

        public string Title
        {
            get { return _title; }
            set
            {
                if (_title == value) return;
                _title = value;
                OnPropertyChanged("Title");
            }
        }

        public FamilyOption TaskSymbol
        {
            get { return _taskSymbol; }
            set
            {
                if (ReferenceEquals(_taskSymbol, value)) return;
                _taskSymbol = value;
                OnPropertyChanged("TaskSymbol");
            }
        }

        public FamilyOption OpeningSymbol
        {
            get { return _openingSymbol; }
            set
            {
                if (ReferenceEquals(_openingSymbol, value)) return;
                _openingSymbol = value;
                OnPropertyChanged("OpeningSymbol");
            }
        }

        public bool IsConfigured
        {
            get { return _isConfigured; }
            set
            {
                if (_isConfigured == value) return;
                _isConfigured = value;
                OnPropertyChanged("IsConfigured");
                OnPropertyChanged("ConfigurationText");
            }
        }

        /// <summary>
        /// Первую строку задания удалять нельзя — она создаётся по умолчанию.
        /// </summary>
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

        public List<ParameterMappingRow> Mappings { get; set; }

        public string ConfigurationText
        {
            get { return IsConfigured ? "Настроено" : "Не настроено"; }
        }

        /// <summary>
        /// Копия строки для окна заданий действия: изменения в окне
        /// применяются только после «Сохранить».
        /// </summary>
        public TransferTaskRow Clone()
        {
            return new TransferTaskRow
            {
                Title = Title,
                TaskSymbol = TaskSymbol,
                OpeningSymbol = OpeningSymbol,
                IsConfigured = IsConfigured,
                CanDelete = CanDelete,
                Mappings = Mappings == null
                    ? new List<ParameterMappingRow>()
                    : Mappings.Select(mapping => mapping.Clone()).ToList()
            };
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

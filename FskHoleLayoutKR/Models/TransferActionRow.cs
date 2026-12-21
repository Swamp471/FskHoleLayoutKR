using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Строка главной формы: действие — связанная модель с заданиями ИОС
    /// и настроенные для неё задания для переноса.
    /// </summary>
    public class TransferActionRow : INotifyPropertyChanged
    {
        private string _title;
        private LinkedModelInfo _linkedModel;
        private List<TransferTaskRow> _tasks;
        private bool _isConfigured;
        private bool _canDelete;

        public TransferActionRow()
        {
            _tasks = new List<TransferTaskRow>();
            AvailableModels = new ObservableCollection<LinkedModelInfo>();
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

        public LinkedModelInfo LinkedModel
        {
            get { return _linkedModel; }
            set
            {
                if (ReferenceEquals(_linkedModel, value)) return;
                _linkedModel = value;
                OnPropertyChanged("LinkedModel");
                OnPropertyChanged("HasModel");
            }
        }

        /// <summary>
        /// Модели, доступные для выбора в этой строке: модель, занятая
        /// в другом действии, не предлагается.
        /// </summary>
        public ObservableCollection<LinkedModelInfo> AvailableModels { get; private set; }

        public bool HasModel
        {
            get { return _linkedModel != null; }
        }

        public List<TransferTaskRow> Tasks
        {
            get { return _tasks; }
            set
            {
                _tasks = value ?? new List<TransferTaskRow>();
                OnPropertyChanged("Tasks");
                OnPropertyChanged("ConfigurationText");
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
        /// Первое действие удалять нельзя — оно создаётся по умолчанию.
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

        public string ConfigurationText
        {
            get
            {
                if (!IsConfigured)
                    return "Не настроено";

                int count = _tasks == null ? 0 : _tasks.Count;
                return string.Format("Настроено: {0} заданий", count);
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

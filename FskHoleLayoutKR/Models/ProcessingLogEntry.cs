namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Строка журнала обработки задания.
    /// </summary>
    public class ProcessingLogEntry
    {
        /// <summary>
        /// Id элемента задания в связанной модели ОВиВК.
        /// </summary>
        public string TaskElementId { get; set; }

        public string Identifier { get; set; }

        /// <summary>
        /// Наименование раздела задания (ОВ, ВК, ВНС, ВУ, АУПТ, АПТ, ПТ и подразделы) из имени модели.
        /// </summary>
        public string Section { get; set; }

        public string OpeningType { get; set; }

        /// <summary>
        /// Id созданного элемента отверстия КР.
        /// </summary>
        public string OpeningElementId { get; set; }

        public ProcessingStatus Status { get; set; }

        public string Reason { get; set; }

        /// <summary>
        /// Примечания к созданному отверстию: какие необязательные параметры
        /// не удалось записать. Выводятся в отдельном столбце журнала.
        /// </summary>
        public string Notes { get; set; }

        /// <summary>
        /// Причина выводится только для неуспешных строк.
        /// </summary>
        public string ReasonText
        {
            get { return Status == ProcessingStatus.Success ? string.Empty : Reason; }
        }

        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case ProcessingStatus.Success:
                        return "Успешно размещено";
                    case ProcessingStatus.AlreadyProcessed:
                        return "Ранее обработано (дубликат)";
                    case ProcessingStatus.HostNotFound:
                        return "Конструкция не найдена";
                    case ProcessingStatus.PlacementFailed:
                        return "Не удалось разместить отверстие";
                    case ProcessingStatus.UndefinedHostType:
                        return "Не удалось определить тип конструкции";
                    case ProcessingStatus.InvalidParameters:
                        return "Некорректные или пустые параметры";
                    default:
                        return Status.ToString();
                }
            }
        }
    }
}

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Строка журнала обработки задания.
    /// </summary>
    public class ProcessingLogEntry
    {
        /// <summary>
        /// Id элемента задания в связанной модели ИОС.
        /// </summary>
        public string TaskElementId { get; set; }

        public string Identifier { get; set; }

        /// <summary>
        /// Наименование раздела задания (ОВ, ВК, ВНС, ВУ, АУПТ, АПТ, ПТ, ЭОМ, СС и подразделы) из имени модели.
        /// </summary>
        public string Section { get; set; }

        /// <summary>
        /// Имя связанной модели ИОС, из которой взято задание (столбец «Модель задания»).
        /// </summary>
        public string ModelName { get; set; }

        public string OpeningType { get; set; }

        /// <summary>
        /// Id созданного элемента отверстия КР.
        /// </summary>
        public string OpeningElementId { get; set; }

        public ProcessingStatus Status { get; set; }

        /// <summary>
        /// Строка «Конструкция не найдена» именно из-за отсутствия стены/плиты
        /// в радиусе поиска (а не из-за непопадания точки на грань найденной конструкции).
        /// Используется фильтром «Показать весь отчёт».
        /// </summary>
        public bool HostMissing { get; set; }

        public string Reason { get; set; }

        /// <summary>
        /// Примечания к созданному отверстию: какие необязательные параметры
        /// не удалось записать. Выводятся в отдельном столбце журнала.
        /// </summary>
        public string Notes { get; set; }

        /// <summary>
        /// Временный диагностический столбец «Причина (тест)».
        /// Удалить вместе со столбцом перед релизом.
        /// </summary>
        public string TestReason { get; set; }

        /// <summary>
        /// Текст для столбца «Примечания». Для неуспешных строк сюда добавляется
        /// причина, которая раньше выводилась в отдельном столбце.
        /// Для успешно созданного отверстия остаются только собственные примечания.
        /// </summary>
        public string NotesText
        {
            get
            {
                string notes = Notes ?? string.Empty;

                if (Status == ProcessingStatus.Success)
                    return notes;

                string reason = Reason ?? string.Empty;
                if (string.IsNullOrWhiteSpace(reason))
                    return notes;

                if (string.IsNullOrWhiteSpace(notes))
                    return reason;

                return reason + "; " + notes;
            }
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

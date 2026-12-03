using System.Collections.Generic;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Настройки, введённые пользователем в главном окне плагина.
    /// </summary>
    public class ProcessingSettings
    {
        public LinkedModelInfo SelectedLinkedModel { get; set; }

        public List<TransferTaskSettings> Tasks { get; set; }

        /// <summary>
        /// Лимит поиска конструкции зафиксирован в ТЗ — 500 мм.
        /// В форму не выводится, но используется алгоритмом обработки.
        /// </summary>
        public double SearchRadiusMm
        {
            get { return 500.0; }
        }
    }
}

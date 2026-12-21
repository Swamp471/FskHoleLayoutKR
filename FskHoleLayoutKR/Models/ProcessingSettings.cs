using System.Collections.Generic;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Настройки, введённые пользователем в главном окне плагина:
    /// список действий, каждое со своей моделью и заданиями.
    /// </summary>
    public class ProcessingSettings
    {
        public List<TransferActionSettings> Actions { get; set; }

        /// <summary>
        /// Лимит поиска конструкции — 100 мм.
        /// В форму не выводится, но используется алгоритмом обработки.
        /// </summary>
        public double SearchRadiusMm
        {
            get { return 100.0; }
        }
    }
}

using System.Collections.Generic;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Одно действие: связанная модель с заданиями ИОС и настроенные
    /// для неё задания для переноса.
    /// </summary>
    public class TransferActionSettings
    {
        public LinkedModelInfo LinkedModel { get; set; }

        public List<TransferTaskSettings> Tasks { get; set; }
    }
}

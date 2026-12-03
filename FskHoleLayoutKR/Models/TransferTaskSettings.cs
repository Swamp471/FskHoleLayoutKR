using System.Collections.Generic;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Настройки одного задания для переноса, готовые к обработке.
    /// </summary>
    public class TransferTaskSettings
    {
        public FamilyOption TaskSymbol { get; set; }

        public FamilyOption OpeningSymbol { get; set; }

        public List<ParameterMappingRow> Mappings { get; set; }
    }
}

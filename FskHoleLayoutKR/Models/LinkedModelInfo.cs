using Autodesk.Revit.DB;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Связанная модель ИОС, пригодная для обработки.
    /// </summary>
    public class LinkedModelInfo
    {
        public string Name { get; set; }

        public string Path { get; set; }

        /// <summary>
        /// Раздел, определённый по маркеру в имени файла: ОВиК/ОВ (ВК, ВНС, АУПТ,
        /// АПТ, ПТ, ВУ, ОВ-В, ОВ-О, ОВиК, ОВ), ЭОМ (ЭОМ, ЭО, ЭС, ЭМ) или
        /// СС (СПС, СС, АВТ, КК, АПС, ОСА, АСУ).
        /// </summary>
        public string Section { get; set; }

        public ElementId LinkInstanceId { get; set; }

        public bool IsLoaded { get; set; }

        public override string ToString()
        {
            return string.IsNullOrEmpty(Section) ? Name : string.Format("{0} [{1}]", Name, Section);
        }
    }
}

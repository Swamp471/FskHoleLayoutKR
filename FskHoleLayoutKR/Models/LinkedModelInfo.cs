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
        /// Раздел, определённый по подстроке в имени файла:
        /// ВК, ВНС, АУПТ, АПТ, ПТ, ВУ, ОВ-В, ОВ-О, ОВиК, ОВ.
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

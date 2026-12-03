using Autodesk.Revit.DB;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Пункт выпадающего списка семейств/типоразмеров.
    /// </summary>
    public class FamilyOption
    {
        public string FamilyName { get; set; }

        public string SymbolName { get; set; }

        public FamilySymbol Symbol { get; set; }

        /// <summary>
        /// Имя модели, из которой загружено семейство (для заданий ИОС).
        /// </summary>
        public string SourceModelName { get; set; }

        /// <summary>
        /// Значение по умолчанию из ТЗ — отображается первым.
        /// </summary>
        public bool IsSuggested { get; set; }

        public string DisplayName
        {
            get
            {
                string result = string.Format("{0}: {1}", FamilyName, SymbolName);
                return string.IsNullOrEmpty(SourceModelName)
                    ? result
                    : string.Format("{0} ({1})", result, SourceModelName);
            }
        }

        public override string ToString()
        {
            return DisplayName;
        }
    }
}

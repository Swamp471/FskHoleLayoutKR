using Autodesk.Revit.DB;

namespace FskHoleLayoutKR.Models
{
    /// <summary>
    /// Параметр семейства, доступный для сопоставления, с учётом его типа.
    /// </summary>
    public class ParameterOption
    {
        public string Name { get; set; }

        public ParameterType Type { get; set; }

        public string TypeName
        {
            get { return Type.ToString(); }
        }

        /// <summary>
        /// Параметр добавлен принудительно (в-family его нет), но требуется ТЗ.
        /// </summary>
        public bool IsSynthetic { get; set; }

        public override string ToString()
        {
            return Name;
        }
    }
}

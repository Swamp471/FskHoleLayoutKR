using Autodesk.Revit.DB;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Правила совместимости типов параметров задания ИОС и отверстия КР.
    /// Разрешены только преобразования, которые не теряют значение:
    /// int → int / double / string, double → double / string, string → string,
    /// YesNo → int / string.
    /// </summary>
    public static class ParameterCompatibility
    {
        public static bool IsCompatible(ParameterType source, ParameterType target)
        {
            if (source == target)
                return true;

            if (IsDoubleType(source))
                return IsDoubleType(target) || IsText(target);

            switch (source)
            {
                case ParameterType.Integer:
                    return target == ParameterType.Integer ||
                           target == ParameterType.YesNo ||
                           IsDoubleType(target) ||
                           IsText(target);

                case ParameterType.YesNo:
                    return target == ParameterType.Integer ||
                           IsText(target);

                case ParameterType.Text:
                case ParameterType.MultilineText:
                    return IsText(target);

                default:
                    // ElementId, FamilyType, Material и др. — только тот же тип.
                    return false;
            }
        }

        /// <summary>
        /// Типы, которые хранятся как double и переносятся без потери точности.
        /// </summary>
        public static bool IsDoubleType(ParameterType type)
        {
            return type == ParameterType.Number ||
                   type == ParameterType.Length ||
                   type == ParameterType.ReinforcementLength ||
                   type == ParameterType.Area ||
                   type == ParameterType.Volume ||
                   type == ParameterType.Angle ||
                   type == ParameterType.Slope ||
                   type == ParameterType.Currency;
        }

        private static bool IsText(ParameterType type)
        {
            return type == ParameterType.Text || type == ParameterType.MultilineText;
        }
    }
}

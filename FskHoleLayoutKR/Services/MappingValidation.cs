using System.Collections.Generic;
using System.Linq;
using FskHoleLayoutKR.Models;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Единые правила проверки сопоставления параметров.
    /// Габаритные строки обязательны, остальные — необязательны:
    /// пустая дополнительная строка не считается ошибкой.
    /// </summary>
    public static class MappingValidation
    {
        /// <summary>Строка не заполнена ни слева, ни справа.</summary>
        public static bool IsEmpty(ParameterMappingRow row)
        {
            return row == null ||
                   (string.IsNullOrWhiteSpace(row.SourceParameter) &&
                    string.IsNullOrWhiteSpace(row.TargetParameter));
        }

        /// <summary>В строке выбраны оба параметра.</summary>
        public static bool IsComplete(ParameterMappingRow row)
        {
            return row != null &&
                   !string.IsNullOrWhiteSpace(row.SourceParameter) &&
                   !string.IsNullOrWhiteSpace(row.TargetParameter);
        }

        /// <summary>
        /// Проверяет структуру сопоставления: должна быть хотя бы одна габаритная
        /// строка, все габаритные и заполненные дополнительные строки заполнены
        /// полностью. Пустые дополнительные строки допускаются.
        /// </summary>
        public static bool ValidateStructure(
            IEnumerable<ParameterMappingRow> mappings,
            out string error)
        {
            error = string.Empty;

            List<ParameterMappingRow> rows = mappings == null
                ? new List<ParameterMappingRow>()
                : mappings.Where(row => row != null).ToList();

            if (rows.Count == 0)
            {
                error = "Для задания не настроено сопоставление параметров.";
                return false;
            }

            if (!rows.Any(row => row.IsDimensional))
            {
                error = "Не настроены обязательные габаритные параметры.";
                return false;
            }

            foreach (ParameterMappingRow row in rows)
            {
                if (IsEmpty(row))
                    continue;

                if (!IsComplete(row))
                {
                    error = "Есть незаполненная строка сопоставления. " +
                            "Заполните оба параметра или очистите строку.";
                    return false;
                }
            }

            return true;
        }
    }
}

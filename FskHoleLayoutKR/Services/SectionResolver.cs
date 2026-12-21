using System;
using System.Collections.Generic;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Определяет раздел ИОС по имени связанной модели (файла).
    /// Маркер должен идти отдельным обозначением: до и после него не должно
    /// быть букв (разделители — «_», «-», пробел, точка, цифры и т.п.).
    /// </summary>
    public static class SectionResolver
    {
        // Порядок важен: более специфичные маркеры идут раньше коротких:
        // «АУПТ»/«АПТ» раньше «ПТ», «ОВ-В»/«ОВ-О»/«ОВиК» раньше «ОВ»,
        // «ЭОМ» раньше «ЭО», «СПС» раньше «СС».
        private static readonly KeyValuePair<string, string>[] Markers =
        {
            // ОВиК
            new KeyValuePair<string, string>("АУПТ", "АУПТ"),
            new KeyValuePair<string, string>("АПТ", "АПТ"),
            new KeyValuePair<string, string>("ВНС", "ВНС"),
            new KeyValuePair<string, string>("ВК", "ВК"),
            new KeyValuePair<string, string>("ВУ", "ВУ"),
            new KeyValuePair<string, string>("ОВ-В", "ОВ-В"),
            new KeyValuePair<string, string>("ОВ-О", "ОВ-О"),
            new KeyValuePair<string, string>("ОВиК", "ОВиК"),
            new KeyValuePair<string, string>("ОВ", "ОВ"),
            new KeyValuePair<string, string>("ПТ", "ПТ"),

            // ЭОМ: ЭОМ, ЭО, ЭС, ЭМ
            new KeyValuePair<string, string>("ЭОМ", "ЭОМ"),
            new KeyValuePair<string, string>("ЭО", "ЭОМ"),
            new KeyValuePair<string, string>("ЭС", "ЭОМ"),
            new KeyValuePair<string, string>("ЭМ", "ЭОМ"),

            // СС: СПС, СС, АВТ, КК, АПС, ОСА, АСУ
            new KeyValuePair<string, string>("СПС", "СС"),
            new KeyValuePair<string, string>("СС", "СС"),
            new KeyValuePair<string, string>("АВТ", "СС"),
            new KeyValuePair<string, string>("КК", "СС"),
            new KeyValuePair<string, string>("АПС", "СС"),
            new KeyValuePair<string, string>("ОСА", "СС"),
            new KeyValuePair<string, string>("АСУ", "СС")
        };

        /// <summary>
        /// Возвращает раздел по имени модели или пустую строку, если маркер не найден.
        /// </summary>
        public static string FindSection(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            foreach (KeyValuePair<string, string> marker in Markers)
            {
                if (ContainsMarker(text, marker.Key))
                    return marker.Value;
            }

            return string.Empty;
        }

        /// <summary>
        /// Проверяет, входит ли маркер в текст как отдельное обозначение.
        /// </summary>
        public static bool ContainsMarker(string text, string marker)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(marker))
                return false;

            int start = 0;
            while (start <= text.Length - marker.Length)
            {
                int index = text.IndexOf(marker, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0)
                    return false;

                bool leftOk = index == 0 || !char.IsLetter(text[index - 1]);
                int end = index + marker.Length;
                bool rightOk = end >= text.Length || !char.IsLetter(text[end]);

                if (leftOk && rightOk)
                    return true;

                start = index + 1;
            }

            return false;
        }
    }
}

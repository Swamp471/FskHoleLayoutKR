namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Значения и соответствия, зафиксированные в ТЗ.
    /// </summary>
    public static class MappingDefaults
    {
        public const string Height = "ДСК1_Высота";
        public const string Width = "ДСК1_Ширина";

        /// <summary>
        /// Ключевые слова для поиска габаритного параметра, если точного
        /// имени ДСК1_Высота / ДСК1_Ширина в семействе нет.
        /// </summary>
        public const string HeightKeyword = "Высота";
        public const string WidthKeyword = "Ширина";

        public const double SearchRadiusMm = 100.0;

        /// <summary>
        /// Внутренний мэппинг для идентификации отверстий при повторном запуске.
        /// </summary>
        public static readonly string[][] InternalMappings =
        {
            new[] { "Наименование модели задания", "ФСК_Отверстие_Источник", "Источник отверстия" },
            new[] { "Параметр UniqueId семейства задания", "ФСК_Отверстие_UniqID", "Идентификатор задания" },
            new[] { "Подстрока из имени модели задания, содержащая наименование раздела (ОВ/ВК)", "Комментарий", "Раздел для спецификаций" }
        };
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using FskHoleLayoutKR.Models;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Сбор данных из активной модели и связанных моделей для окон плагина.
    /// </summary>
    public static class RevitModelExplorer
    {
        // Порядок важен: более специфичные маркеры раньше коротких подстрок (АПТ перед ПТ, ОВ-* перед ОВ).
        private static readonly string[] SectionMarkers =
        {
            "АУПТ", "АПТ", "ВНС", "ВК", "ВУ", "ОВ-В", "ОВ-О", "ОВиК", "ОВ", "ПТ"
        };

        /// <summary>
        /// Служебные параметры отверстий КР — не предлагаются для ручного маппинга.
        /// </summary>
        public static readonly HashSet<string> InternalParameterNames =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "ФСК_Отверстие_Источник",
                "ФСК_Отверстие_UniqID",
                "Комментарий"
            };

        private const string RectangularTaskFamily = "ДСК1_ТЛУ_Отверстие прямоугольное";
        private const string RoundTaskFamily = "ДСК1_ТЛУ_Отверстие круглое";

        private static readonly string[] SuggestedOpeningFamilies =
        {
            "ФСК_ОКН_Отверстие прямоугольное с армированием_Перекрытие",
            "ДСК1_ОКН_Проем прямоугольный с армированием_Стена"
        };

        public static List<LinkedModelInfo> GetLinkedModels(Document activeDoc)
        {
            var result = new List<LinkedModelInfo>();

            foreach (RevitLinkInstance link in new FilteredElementCollector(activeDoc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>())
            {
                string name = link.Name ?? string.Empty;
                string section = SectionMarkers.FirstOrDefault(
                    m => name.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0);

                if (section == null)
                    continue;

                result.Add(new LinkedModelInfo
                {
                    Name = name,
                    Section = section,
                    LinkInstanceId = link.Id,
                    Path = TryGetPath(activeDoc, link),
                    IsLoaded = link.GetLinkDocument() != null
                });
            }

            return result.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static List<FamilyOption> GetTaskSymbols(Document activeDoc, IEnumerable<LinkedModelInfo> links)
        {
            var result = new List<FamilyOption>();
            var documents = new List<Document> { activeDoc };

            foreach (LinkedModelInfo link in links ?? Enumerable.Empty<LinkedModelInfo>())
            {
                if (!link.IsLoaded)
                    continue;

                var instance = activeDoc.GetElement(link.LinkInstanceId) as RevitLinkInstance;
                if (instance == null)
                    continue;

                Document linkedDoc = instance.GetLinkDocument();
                if (linkedDoc != null && documents.All(d => d.Title != linkedDoc.Title))
                    documents.Add(linkedDoc);
            }

            foreach (Document document in documents)
            {
                string sourceModelName = ReferenceEquals(document, activeDoc)
                    ? string.Empty
                    : document.Title;

                foreach (FamilySymbol symbol in new FilteredElementCollector(document)
                    .OfClass(typeof(FamilySymbol))
                    .Cast<FamilySymbol>())
                {
                    if (symbol.Category == null ||
                        symbol.Category.Id.IntegerValue != (int)BuiltInCategory.OST_TelephoneDevices)
                        continue;

                    string familyName = symbol.Family == null ? string.Empty : symbol.Family.Name;
                    bool isTaskFamily =
                        familyName.StartsWith(RectangularTaskFamily, StringComparison.OrdinalIgnoreCase) ||
                        familyName.StartsWith(RoundTaskFamily, StringComparison.OrdinalIgnoreCase);

                    if (!isTaskFamily)
                        continue;

                    result.Add(new FamilyOption
                    {
                        FamilyName = familyName,
                        SymbolName = symbol.Name,
                        Symbol = symbol,
                        SourceModelName = sourceModelName,
                        IsSuggested = IsSuggestedTaskSymbol(symbol.Name)
                    });
                }
            }

            return result
                .OrderByDescending(x => x.IsSuggested)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Ограничивает список заданий выбранной связанной моделью ИОС.
        /// Если из этой модели ничего не найдено — возвращает полный список.
        /// </summary>
        public static List<FamilyOption> FilterTaskSymbols(
            IEnumerable<FamilyOption> symbols,
            LinkedModelInfo link)
        {
            var all = (symbols ?? Enumerable.Empty<FamilyOption>()).ToList();

            if (link == null)
                return SortSymbols(all);

            string fileName = string.IsNullOrEmpty(link.Path)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(link.Path);

            var filtered = all.Where(x =>
                string.IsNullOrEmpty(x.SourceModelName) ||
                string.Equals(x.SourceModelName, link.Name, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(fileName) &&
                 string.Equals(x.SourceModelName, fileName, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            return SortSymbols(filtered.Count > 0 ? filtered : all);
        }

        public static List<FamilyOption> GetOpeningSymbols(Document activeDoc)
        {
            var result = new List<FamilyOption>();

            foreach (FamilySymbol symbol in new FilteredElementCollector(activeDoc)
                .OfClass(typeof(FamilySymbol))
                .Cast<FamilySymbol>())
            {
                if (symbol.Category == null ||
                    symbol.Category.Id.IntegerValue != (int)BuiltInCategory.OST_Windows)
                    continue;

                string familyName = symbol.Family == null ? string.Empty : symbol.Family.Name;

                result.Add(new FamilyOption
                {
                    FamilyName = familyName,
                    SymbolName = symbol.Name,
                    Symbol = symbol,
                    IsSuggested = SuggestedOpeningFamilies.Any(
                        f => string.Equals(f, familyName, StringComparison.OrdinalIgnoreCase))
                });
            }

            return SortSymbols(result);
        }

        /// <summary>
        /// Все параметры выбранного семейства задания ОВиВК.
        /// </summary>
        public static List<ParameterOption> GetParameterOptions(FamilyOption option)
        {
            return ReadParameters(option, false);
        }

        /// <summary>
        /// Параметры отверстия КР без служебных параметров внутреннего мэппинга.
        /// </summary>
        public static List<ParameterOption> GetTargetParameterOptions(FamilyOption option)
        {
            return ReadParameters(option, true);
        }

        public static List<string> GetParameterNames(FamilyOption option)
        {
            return GetParameterOptions(option).Select(p => p.Name).ToList();
        }

        private static List<ParameterOption> ReadParameters(FamilyOption option, bool excludeInternal)
        {
            var result = new Dictionary<string, ParameterOption>(StringComparer.OrdinalIgnoreCase);

            if (option == null || option.Symbol == null)
                return new List<ParameterOption>();

            AddParameters(option.Symbol.Parameters.Cast<Parameter>(), result, excludeInternal);

            if (option.Symbol.Family != null)
                AddParameters(option.Symbol.Family.Parameters.Cast<Parameter>(), result, excludeInternal);

            return result.Values
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static void AddParameters(
            IEnumerable<Parameter> parameters,
            IDictionary<string, ParameterOption> destination,
            bool excludeInternal)
        {
            foreach (Parameter parameter in parameters)
            {
                string name = parameter.Definition == null
                    ? string.Empty
                    : parameter.Definition.Name;

                if (string.IsNullOrWhiteSpace(name))
                    continue;

                if (excludeInternal && InternalParameterNames.Contains(name))
                    continue;

                if (destination.ContainsKey(name))
                    continue;

                ParameterType type;
                try
                {
                    type = parameter.Definition.ParameterType;
                }
                catch (Exception)
                {
                    type = ParameterType.Invalid;
                }

                destination.Add(name, new ParameterOption { Name = name, Type = type });
            }
        }

        private static List<FamilyOption> SortSymbols(IEnumerable<FamilyOption> symbols)
        {
            return (symbols ?? Enumerable.Empty<FamilyOption>())
                .OrderByDescending(x => x.IsSuggested)
                .ThenBy(x => x.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsSuggestedTaskSymbol(string symbolName)
        {
            return symbolName.IndexOf("в плите", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   symbolName.IndexOf("в стене", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string TryGetPath(Document activeDoc, RevitLinkInstance link)
        {
            try
            {
                var linkType = activeDoc.GetElement(link.GetTypeId()) as RevitLinkType;
                if (linkType == null)
                    return string.Empty;

                ExternalFileReference reference = linkType.GetExternalFileReference();
                if (reference == null)
                    return string.Empty;

                ModelPath modelPath = reference.GetAbsolutePath();
                return modelPath == null
                    ? string.Empty
                    : ModelPathUtils.ConvertModelPathToUserVisiblePath(modelPath);
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
    }
}

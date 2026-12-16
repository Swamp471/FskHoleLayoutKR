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
                string name = TrimRvtSuffix(link.Name ?? string.Empty);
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
            var documents = new List<Document>();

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

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (Document document in documents)
            {
                string sourceModelName = ReferenceEquals(document, activeDoc)
                    ? string.Empty
                    : document.Title;

                IEnumerable<FamilyInstance> instances;
                try
                {
                    instances = new FilteredElementCollector(document)
                        .OfClass(typeof(FamilyInstance))
                        .Cast<FamilyInstance>()
                        .Where(fi => fi.Symbol != null);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (FamilyInstance fi in instances)
                {
                    FamilySymbol symbol = fi.Symbol;
                    if (symbol == null || symbol.Category == null ||
                        symbol.Category.Id.IntegerValue != (int)BuiltInCategory.OST_TelephoneDevices)
                        continue;

                    string familyName = symbol.Family == null ? string.Empty : symbol.Family.Name;
                    bool isTaskFamily =
                        familyName.StartsWith(RectangularTaskFamily, StringComparison.OrdinalIgnoreCase) ||
                        familyName.StartsWith(RoundTaskFamily, StringComparison.OrdinalIgnoreCase);

                    if (!isTaskFamily)
                        continue;

                    string key = document.Title + "|" + symbol.Id.IntegerValue;
                    if (!seen.Add(key))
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
                return new List<FamilyOption>();

            string fileName = string.IsNullOrEmpty(link.Path)
                ? string.Empty
                : Path.GetFileNameWithoutExtension(link.Path);

            var filtered = all.Where(x =>
                string.Equals(x.SourceModelName, link.Name, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(fileName) &&
                 string.Equals(x.SourceModelName, fileName, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            return SortSymbols(filtered);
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

            FamilySymbol symbol = option.Symbol;

            // Параметры типоразмера.
            AddParameters(symbol.Parameters.Cast<Parameter>(), result, excludeInternal);

            // Параметры экземпляра: берём с физически размещённого экземпляра.
            // Для связанной модели временный экземпляр не создаём — ищем существующий.
            FamilyInstance sample = FindSampleInstance(symbol);
            Transaction tempTx = null;

            if (sample == null && CanCreateTemporaryInstance(symbol))
            {
                tempTx = new Transaction(symbol.Document, "FSK: чтение параметров экземпляра");
                try
                {
                    tempTx.Start();
                    if (!symbol.IsActive)
                        symbol.Activate();

                    sample = TryCreateTemporaryInstance(symbol.Document, symbol);
                    if (sample == null)
                    {
                        tempTx.RollBack();
                        tempTx.Dispose();
                        tempTx = null;
                    }
                }
                catch (Exception)
                {
                    try
                    {
                        if (tempTx.HasStarted() && !tempTx.HasEnded())
                            tempTx.RollBack();
                    }
                    catch (Exception)
                    {
                    }

                    if (tempTx != null)
                        tempTx.Dispose();
                    tempTx = null;
                    sample = null;
                }
            }

            try
            {
                if (sample != null)
                {
                    IEnumerable<Parameter> instanceParameters = sample.Parameters
                        .Cast<Parameter>()
                        .Where(p => p != null && !(p.Element is ElementType) && !(p.Element is Family));

                    AddParameters(instanceParameters, result, excludeInternal);
                }
            }
            finally
            {
                if (tempTx != null)
                {
                    try
                    {
                        if (tempTx.HasStarted() && !tempTx.HasEnded())
                            tempTx.RollBack();
                    }
                    catch (Exception)
                    {
                    }

                    tempTx.Dispose();
                }
            }

            // Проектные параметры категории (экземпляра и типа).
            AddProjectParameters(symbol.Document, symbol.Category, result, excludeInternal);

            return result.Values
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static FamilyInstance FindSampleInstance(FamilySymbol symbol)
        {
            if (symbol == null || symbol.Document == null)
                return null;

            try
            {
                List<FamilyInstance> instances = new FilteredElementCollector(symbol.Document)
                    .OfClass(typeof(FamilyInstance))
                    .Cast<FamilyInstance>()
                    .Where(fi => fi.Symbol != null)
                    .ToList();

                FamilyInstance sameSymbol = instances.FirstOrDefault(fi =>
                    fi.Symbol.Id.IntegerValue == symbol.Id.IntegerValue);
                if (sameSymbol != null)
                    return sameSymbol;

                int familyId = symbol.Family != null ? symbol.Family.Id.IntegerValue : -1;
                if (familyId < 0)
                    return null;

                // Для связанных моделей (и как fallback) берём любой физически размещённый
                // экземпляр того же семейства — параметры экземпляра у типоразмеров одного семейства одинаковые.
                return instances.FirstOrDefault(fi =>
                    fi.Symbol.Family != null && fi.Symbol.Family.Id.IntegerValue == familyId);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static bool CanCreateTemporaryInstance(FamilySymbol symbol)
        {
            if (symbol == null || symbol.Document == null || symbol.Document.IsReadOnly)
                return false;

            try
            {
                if (symbol.Document.IsLinked)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        private static FamilyInstance TryCreateTemporaryInstance(Document doc, FamilySymbol symbol)
        {
            if (doc == null || symbol == null)
                return null;

            Level level = new FilteredElementCollector(doc)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(l => l.Elevation)
                .FirstOrDefault();

            XYZ point = XYZ.Zero;
            FamilyInstance instance = null;

            try
            {
                if (level != null)
                {
                    instance = doc.Create.NewFamilyInstance(
                        point, symbol, level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                }
            }
            catch (Exception)
            {
                instance = null;
            }

            if (instance != null)
                return instance;

            try
            {
                instance = doc.Create.NewFamilyInstance(
                    point, symbol, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
            }
            catch (Exception)
            {
                instance = null;
            }

            if (instance != null)
                return instance;

            try
            {
                SketchPlane plane = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, point));
                instance = doc.Create.NewFamilyInstance(point, symbol, plane, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
            }
            catch (Exception)
            {
                return null;
            }

            return instance;
        }

        private static void AddProjectParameters(
            Document doc,
            Category category,
            IDictionary<string, ParameterOption> destination,
            bool excludeInternal)
        {
            if (doc == null || category == null)
                return;

            try
            {
                BindingMap map = doc.ParameterBindings;
                DefinitionBindingMapIterator it = map.ForwardIterator();
                it.Reset();

                while (it.MoveNext())
                {
                    Definition definition = it.Key;
                    if (definition == null)
                        continue;

                    string name = definition.Name;
                    if (string.IsNullOrWhiteSpace(name))
                        continue;

                    if (excludeInternal && InternalParameterNames.Contains(name))
                        continue;

                    if (destination.ContainsKey(name))
                        continue;

                    ElementBinding binding = it.Current as ElementBinding;
                    if (binding == null || !BindingMatchesCategory(binding, category))
                        continue;

                    ParameterType type = ParameterType.Invalid;
                    try
                    {
                        type = definition.ParameterType;
                    }
                    catch (Exception)
                    {
                        type = ParameterType.Invalid;
                    }

                    destination.Add(name, new ParameterOption { Name = name, Type = type });
                }
            }
            catch (Exception)
            {
                // Не блокируем список параметров из-за проблем чтения привязок проекта.
            }
        }

        private static bool BindingMatchesCategory(ElementBinding binding, Category category)
        {
            if (binding == null || binding.Categories == null || category == null)
                return false;

            try
            {
                foreach (Category bound in binding.Categories)
                {
                    if (bound != null && bound.Id.IntegerValue == category.Id.IntegerValue)
                        return true;
                }
            }
            catch (Exception)
            {
                return false;
            }

            return false;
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

                // В списке целевых параметров отверстия не показываем недоступные для записи.
                bool isReadOnly = false;
                try
                {
                    isReadOnly = parameter.IsReadOnly;
                }
                catch (Exception)
                {
                    isReadOnly = false;
                }

                if (excludeInternal && isReadOnly)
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

        /// <summary>
        /// Убирает из имени связанной модели расширение .rvt и всё, что после него.
        /// </summary>
        private static string TrimRvtSuffix(string name)
        {
            if (string.IsNullOrEmpty(name))
                return name;

            int index = name.IndexOf(".rvt", StringComparison.OrdinalIgnoreCase);
            return index < 0 ? name : name.Substring(0, index).TrimEnd();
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

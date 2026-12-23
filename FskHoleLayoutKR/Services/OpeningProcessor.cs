using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using FskHoleLayoutKR.Models;

namespace FskHoleLayoutKR.Services
{
    /// <summary>
    /// Обработка заданий ИОС: поиск конструкции, создание отверстия КР,
    /// перенос параметров и формирование журнала.
    /// </summary>
    public static class OpeningProcessor
    {
        private const string SourceParameterName = "ФСК_Отверстие_Источник";
        private const string UniqueIdParameterName = "ФСК_Отверстие_UniqID";
        private const string CommentParameterName = "Комментарий";

        private const double FeetPerMm = 1.0 / 304.8;
        private const double HostContainmentTolerance = 0.01; // ~3 мм
        private const double ExistingOpeningPointTolerance = 5.0 * FeetPerMm; // 5 мм
        private const int MaxPlacementAttempts = 2;

        /// <summary>
        /// Выполняет обработку всех действий и возвращает общий журнал.
        /// </summary>
        public static List<ProcessingLogEntry> Process(Document activeDoc, ProcessingSettings settings)
        {
            if (activeDoc == null)
                throw new ArgumentNullException("activeDoc");

            var entries = new List<ProcessingLogEntry>();

            if (settings == null || settings.Actions == null)
                return entries;

            if (activeDoc.IsReadOnly)
            {
                throw new InvalidOperationException(
                    "Активная модель открыта только для чтения. Откройте её для редактирования.");
            }

            // Общий набор уже обработанных заданий на весь проход:
            // одно и то же задание в разных действиях не создаёт дубликат.
            var existingOpenings = new List<ExistingOpening>();
            HashSet<string> processedKeys = CollectProcessedKeys(activeDoc, existingOpenings);

            // Семейства отверстий активируются один раз до обработки, чтобы не
            // выполнять проверку и активацию внутри каждой транзакции.
            ActivateOpeningSymbols(activeDoc, settings.Actions);

            // Контекст прохода кэширует экземпляры заданий, параметры семейств
            // отверстий, стены/плиты и уровни активной модели.
            var context = new ProcessingContext(activeDoc, processedKeys, existingOpenings);

            foreach (TransferActionSettings action in settings.Actions)
            {
                if (action == null)
                    continue;

                try
                {
                    ProcessAction(context, action, settings.SearchRadiusMm, entries);
                }
                catch (Exception ex)
                {
                    // Ошибка одного действия не прерывает обработку остальных.
                    entries.Add(new ProcessingLogEntry
                    {
                        ModelName = action.LinkedModel == null ? string.Empty : action.LinkedModel.Name,
                        Section = action.LinkedModel == null ? string.Empty : action.LinkedModel.Section,
                        Status = ProcessingStatus.PlacementFailed,
                        Reason = "Ошибка обработки действия: " + ex.Message,
                        TestReason = "Этап: обработка действия. " + ex
                    });
                }
            }

            return entries;
        }

        /// <summary>
        /// Активирует все семейства отверстий КР, которые используются в действиях,
        /// одной транзакцией до начала обработки.
        /// </summary>
        private static void ActivateOpeningSymbols(
            Document activeDoc,
            IEnumerable<TransferActionSettings> actions)
        {
            if (activeDoc == null || actions == null)
                return;

            var symbols = new List<FamilySymbol>();
            var seen = new HashSet<int>();

            foreach (TransferActionSettings action in actions)
            {
                if (action == null || action.Tasks == null)
                    continue;

                foreach (TransferTaskSettings task in action.Tasks)
                {
                    if (task == null || task.OpeningSymbol == null ||
                        task.OpeningSymbol.Symbol == null)
                    {
                        continue;
                    }

                    FamilySymbol symbol = task.OpeningSymbol.Symbol;
                    try
                    {
                        if (!ReferenceEquals(symbol.Document, activeDoc))
                            continue;
                        if (symbol.IsActive)
                            continue;
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    if (!seen.Add(symbol.Id.IntegerValue))
                        continue;

                    symbols.Add(symbol);
                }
            }

            if (symbols.Count == 0)
                return;

            Transaction transaction = null;
            try
            {
                transaction = new Transaction(activeDoc, "Расстановка отверстий: активация семейств");
                transaction.Start();

                foreach (FamilySymbol symbol in symbols)
                {
                    if (!symbol.IsActive)
                        symbol.Activate();
                }

                transaction.Commit();
            }
            catch (Exception)
            {
                if (transaction != null && transaction.HasStarted() && !transaction.HasEnded())
                {
                    try
                    {
                        transaction.RollBack();
                    }
                    catch (Exception)
                    {
                    }
                }
            }
            finally
            {
                if (transaction != null)
                    transaction.Dispose();
            }
        }

        private static void ProcessAction(
            ProcessingContext context,
            TransferActionSettings action,
            double searchRadiusMm,
            List<ProcessingLogEntry> entries)
        {
            Document activeDoc = context.ActiveDoc;
            LinkedModelInfo linkedModel = action.LinkedModel;
            string modelName = linkedModel == null ? string.Empty : (linkedModel.Name ?? string.Empty);
            string linkSection = linkedModel == null ? string.Empty : linkedModel.Section;

            if (action.Tasks == null || action.Tasks.Count == 0)
            {
                entries.Add(new ProcessingLogEntry
                {
                    ModelName = modelName,
                    Section = linkSection,
                    Status = ProcessingStatus.InvalidParameters,
                    Reason = "Для действия не настроены задания для переноса.",
                    TestReason = "Этап: проверка настроек действия."
                });
                return;
            }

            foreach (TransferTaskSettings task in action.Tasks)
            {
                if (task == null || task.TaskSymbol == null || task.TaskSymbol.Symbol == null)
                {
                    entries.Add(new ProcessingLogEntry
                    {
                        ModelName = modelName,
                        Section = linkSection,
                        Status = ProcessingStatus.InvalidParameters,
                        Reason = "Не выбрано семейство задания ИОС.",
                        TestReason = "Этап: проверка настроек задания."
                    });
                    continue;
                }

                Document taskDocument = null;
                try
                {
                    taskDocument = task.TaskSymbol.Symbol.Document;
                }
                catch (Exception)
                {
                    taskDocument = null;
                }

                if (taskDocument == null)
                {
                    entries.Add(new ProcessingLogEntry
                    {
                        ModelName = modelName,
                        Section = linkSection,
                        OpeningType = task.TaskSymbol.DisplayName,
                        Status = ProcessingStatus.InvalidParameters,
                        Reason = "Не удалось получить документ связанной модели с заданием.",
                        TestReason = "Этап: получение документа связанной модели."
                    });
                    continue;
                }

                RevitLinkInstance linkInstance = FindLinkInstance(
                    activeDoc, linkedModel, taskDocument);

                Transform transform = Transform.Identity;
                string transformError = string.Empty;

                if (!ReferenceEquals(taskDocument, activeDoc))
                {
                    if (linkInstance == null)
                    {
                        transformError =
                            "Не найдена связь, из которой загружено задание, — " +
                            "координаты задания нельзя перевести в активную модель.";
                    }
                    else
                    {
                        try
                        {
                            transform = linkInstance.GetTotalTransform();
                        }
                        catch (Exception ex)
                        {
                            transformError =
                                "Не удалось получить трансформацию связи: " + ex.Message;
                        }
                    }
                }

                if (!string.IsNullOrEmpty(transformError))
                {
                    entries.Add(new ProcessingLogEntry
                    {
                        ModelName = modelName,
                        Section = linkSection,
                        OpeningType = task.TaskSymbol.DisplayName,
                        Status = ProcessingStatus.PlacementFailed,
                        Reason = transformError,
                        TestReason = "Этап: получение трансформации связи."
                    });
                    continue;
                }

                string sourceModelName = GetSourceModelName(
                    taskDocument, linkedModel, task);
                string section = GetSection(
                    linkedModel, taskDocument, sourceModelName);

                ProcessTaskSymbol(
                    context,
                    taskDocument,
                    task,
                    transform,
                    sourceModelName,
                    modelName,
                    section,
                    searchRadiusMm,
                    entries);
            }
        }

        private static void ProcessTaskSymbol(
            ProcessingContext context,
            Document taskDocument,
            TransferTaskSettings task,
            Transform transform,
            string sourceModelName,
            string modelName,
            string section,
            double searchRadiusMm,
            List<ProcessingLogEntry> entries)
        {
            FamilySymbol taskSymbol = task.TaskSymbol.Symbol;

            List<FamilyInstance> instances;
            try
            {
                instances = context.GetTaskInstances(taskDocument, taskSymbol);
            }
            catch (Exception ex)
            {
                entries.Add(new ProcessingLogEntry
                {
                    ModelName = modelName,
                    Section = section,
                    OpeningType = task.TaskSymbol.DisplayName,
                    Status = ProcessingStatus.InvalidParameters,
                    Reason = "Не удалось прочитать экземпляры задания: " + ex.Message,
                    TestReason = "Этап: чтение экземпляров задания. " + ex
                });
                return;
            }

            // Проверка структуры сопоставлений и чтение метаданных целевых
            // параметров выполняются один раз на задание, а не на каждый экземпляр.
            PreparedTask preparedTask = PrepareTask(context, task);

            foreach (FamilyInstance taskInstance in instances)
            {
                var entry = new ProcessingLogEntry
                {
                    TaskElementId = taskInstance.Id.IntegerValue.ToString(CultureInfo.InvariantCulture),
                    Identifier = taskInstance.UniqueId ?? string.Empty,
                    Section = section,
                    ModelName = modelName,
                    OpeningType = string.Empty,
                    OpeningElementId = string.Empty,
                    Status = ProcessingStatus.Success,
                    Reason = string.Empty
                };

                try
                {
                    ProcessInstance(
                        context,
                        taskInstance,
                        task,
                        preparedTask,
                        transform,
                        sourceModelName,
                        section,
                        searchRadiusMm * FeetPerMm,
                        entry);
                }
                catch (Exception ex)
                {
                    entry.Status = ProcessingStatus.PlacementFailed;
                    entry.Reason = "Ошибка обработки задания: " + ex.Message;

                    if (string.IsNullOrWhiteSpace(entry.TestReason))
                        entry.TestReason = "Ошибка обработки задания: " + ex;
                }

                entries.Add(entry);
            }
        }

        private static void ProcessInstance(
            ProcessingContext context,
            FamilyInstance taskInstance,
            TransferTaskSettings task,
            PreparedTask preparedTask,
            Transform transform,
            string sourceModelName,
            string section,
            double searchRadiusFeet,
            ProcessingLogEntry entry)
        {
            var notes = new List<string>();
            var diagnostics = new List<string>();

            diagnostics.Add("Трансформация связи: " + DescribeTransform(transform));

            try
            {
                ProcessInstanceCore(
                    context, taskInstance, task, preparedTask, transform, sourceModelName,
                    section, searchRadiusFeet, entry, notes, diagnostics);
            }
            catch (Exception ex)
            {
                diagnostics.Insert(0, "Исключение: " + ex);

                if (entry.Status == ProcessingStatus.Success)
                {
                    entry.Status = ProcessingStatus.PlacementFailed;
                    entry.Reason = "Ошибка обработки задания: " + ex.Message;
                }

                throw;
            }
            finally
            {
                entry.Notes = string.Join("; ", notes);

                if (entry.Status != ProcessingStatus.Success)
                    entry.TestReason = string.Join(" | ", diagnostics);
            }
        }

        private static void ProcessInstanceCore(
            ProcessingContext context,
            FamilyInstance taskInstance,
            TransferTaskSettings task,
            PreparedTask preparedTask,
            Transform transform,
            string sourceModelName,
            string section,
            double searchRadiusFeet,
            ProcessingLogEntry entry,
            List<string> notes,
            List<string> diagnostics)
        {
            Document activeDoc = context.ActiveDoc;
            string uniqueId = taskInstance.UniqueId ?? string.Empty;
            string key = MakeKey(sourceModelName, uniqueId);

            // Повторный запуск: отверстие с этим заданием уже создано.
            if (!string.IsNullOrEmpty(uniqueId) && context.ProcessedKeys.Contains(key))
            {
                entry.Status = ProcessingStatus.AlreadyProcessed;
                entry.Reason = "Отверстие для этого задания уже создано ранее.";
                diagnostics.Insert(0, "Этап: проверка повторного запуска — отверстие уже есть в модели.");
                return;
            }

            XYZ point;
            double rotation;
            if (!TryGetTaskPoint(taskInstance, transform, out point, out rotation))
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = "Не удалось определить точку вставки семейства задания.";
                diagnostics.Insert(0, "Этап: определение точки вставки задания.");
                return;
            }

            diagnostics.Add(
                "Точка в активной модели: " + DescribePoint(point) +
                string.Format(CultureInfo.CurrentCulture, "; поворот {0:0.0}°.", rotation * 180.0 / Math.PI));
            int pointDiagnosticIndex = diagnostics.Count - 1;

            if (!string.IsNullOrEmpty(preparedTask.StructureError))
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = preparedTask.StructureError;
                diagnostics.Insert(0, "Этап: проверка сопоставлений параметров.");
                return;
            }

            List<ParameterWrite> writes;
            string mappingError;
            if (!TryBuildWriteOperations(taskInstance, preparedTask, notes, out writes, out mappingError))
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = mappingError;
                diagnostics.Insert(0, "Этап: проверка сопоставлений параметров.");
                return;
            }

            FamilySymbol openingSymbol = task.OpeningSymbol == null
                ? null
                : task.OpeningSymbol.Symbol;

            if (openingSymbol == null)
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = "Не выбрано семейство отверстия КР.";
                diagnostics.Insert(0, "Этап: выбор семейства отверстия КР.");
                return;
            }

            string matchError;
            string hostDetails;
            HostMatch match = FindHost(
                context, point, searchRadiusFeet,
                out matchError, out hostDetails, out bool anyHostElement);
            if (match == null)
            {
                entry.Status = ProcessingStatus.HostNotFound;
                entry.Reason = matchError;
                entry.HostMissing = !anyHostElement;
                // Координаты точки уже выводятся в «Примечаниях» вместе с диагностикой поиска.
                diagnostics.RemoveAt(pointDiagnosticIndex);
                diagnostics.Insert(0, "Этап: поиск основы.");
                if (!string.IsNullOrWhiteSpace(hostDetails))
                    notes.Add(hostDetails);
                return;
            }

            OpeningHostType hostType = match.HostType;
            entry.OpeningType = GetHostTypeDisplayName(hostType);

            diagnostics.Add(string.Format(
                CultureInfo.CurrentCulture,
                "Найдена основа: {0}; Id {1}; расстояние до грани {2:0.0} мм; в плане {3:0.0} мм.",
                GetHostName(hostType),
                match.Element.Id.IntegerValue,
                match.FaceDistance / FeetPerMm,
                match.PlanDistance / FeetPerMm));

            Level level = ResolveLevel(activeDoc, match.Element, point, context.Levels);
            diagnostics.Add(string.Format(
                "Уровень основы: «{0}».",
                level == null ? "не определён" : level.Name));

            string hostRestriction = GetHostRestriction(match.Element);
            if (hostRestriction != null)
            {
                entry.Status = ProcessingStatus.PlacementFailed;
                entry.Reason = string.Format(
                    "Стена Id {0} не может быть основой для отверстия: {1}.",
                    match.Element.Id.IntegerValue, hostRestriction);
                entry.OpeningElementId = string.Empty;
                diagnostics.Insert(0, "Этап: проверка допустимости основы.");
                return;
            }

            bool workPlaneBased = IsWorkPlaneBased(openingSymbol);
            XYZ placementPoint = workPlaneBased
                ? match.FacePoint
                : ResolveHostInsertionPoint(match, point);

            ExistingOpening existingOpening = context.FindExistingOpeningNear(
                match.Element, placementPoint, point, match.FacePoint);
            if (existingOpening != null)
            {
                entry.Status = ProcessingStatus.PlacementFailed;
                entry.Reason = string.Format(
                    "В точке вставки уже размещено отверстие КР (Id {0}).",
                    existingOpening.ElementId);
                entry.OpeningElementId = string.Empty;
                diagnostics.Insert(0, "Этап: проверка существующих отверстий в основе.");
                return;
            }

            for (int attempt = 1; attempt <= MaxPlacementAttempts; attempt++)
            {
                Transaction transaction = null;
                var preprocessor = new OpeningFailuresPreprocessor();
                int notesBeforeAttempt = notes.Count;

                try
                {
                    transaction = new Transaction(activeDoc, "Расстановка отверстия КР");
                    transaction.Start();
                    ApplyFailureHandling(transaction, preprocessor);

                    if (!openingSymbol.IsActive)
                    {
                        openingSymbol.Activate();
                        activeDoc.Regenerate();
                    }

                    FamilyInstance opening = CreateOpeningInstance(
                        activeDoc, openingSymbol, match, point, level, rotation);
                    if (opening == null)
                        throw new InvalidOperationException(
                            "Не удалось создать экземпляр выбранного семейства отверстия КР.");

                    // Служебные параметры не блокируют создание отверстия:
                    // если параметра нет или он недоступен, пишем примечание в журнал.
                    bool sourceWritten = TrySetInternalText(
                        opening, SourceParameterName, sourceModelName, notes);
                    bool idWritten = TrySetInternalText(
                        opening, UniqueIdParameterName, uniqueId, notes);

                    if (!sourceWritten || !idWritten)
                    {
                        notes.Add("Отверстие не помечено служебными параметрами — " +
                                  "при повторном запуске для этого задания будет создано новое отверстие.");
                    }

                    Parameter comment = FindCommentParameter(opening);
                    if (!string.IsNullOrEmpty(section))
                    {
                        if (comment == null)
                        {
                            notes.Add("Параметр «Комментарий» не найден — раздел не записан.");
                        }
                        else
                        {
                            TrySetText(comment, section, CommentParameterName, notes);
                        }
                    }

                    foreach (ParameterWrite write in writes)
                    {
                        Parameter target = FindParameter(opening, write.TargetName);

                        // Необязательное сопоставление не должно откатывать создание отверстия.
                        if (target == null)
                        {
                            if (!write.IsDimensional)
                            {
                                notes.Add(string.Format(
                                    "Параметр отверстия «{0}» не найден у созданного экземпляра — " +
                                    "значение не записано.",
                                    write.TargetName));
                                continue;
                            }

                            throw new InvalidOperationException(string.Format(
                                "У созданного отверстия не найден параметр «{0}».", write.TargetName));
                        }

                        if (target.IsReadOnly)
                        {
                            if (!write.IsDimensional)
                            {
                                notes.Add(string.Format(
                                    "Параметр отверстия «{0}» доступен только для чтения — " +
                                    "значение не записано.",
                                    write.TargetName));
                                continue;
                            }

                            throw new InvalidOperationException(string.Format(
                                "Параметр отверстия «{0}» доступен только для чтения.", write.TargetName));
                        }

                        try
                        {
                            WriteValue(target, write.Source, write.TargetName);
                        }
                        catch (Exception ex)
                        {
                            if (write.IsDimensional)
                                throw;

                            notes.Add(string.Format(
                                "Не удалось записать значение в параметр «{0}»: {1}",
                                write.TargetName, ex.Message));
                        }
                    }

                    // Для face-based (work plane based) ориентация уже задана при вставке,
                    // поворот вокруг глобальной Z увёл бы отверстие с плоскости основы.
                    if (!workPlaneBased)
                        ApplyRotation(activeDoc, opening, point, rotation);

                    if (preprocessor.RollbackRequested)
                        throw new InvalidOperationException(preprocessor.GetSummary());

                    // Transaction.Commit сам регенерирует модель — отдельный
                    // Regenerate перед коммитом не нужен.
                    TransactionStatus commitStatus = transaction.Commit();
                    if (preprocessor.RollbackRequested || commitStatus != TransactionStatus.Committed)
                    {
                        throw new InvalidOperationException(
                            preprocessor.RollbackRequested
                                ? preprocessor.GetSummary()
                                : "Транзакция не была зафиксирована: " + commitStatus + ".");
                    }

                    if (!string.IsNullOrEmpty(uniqueId))
                        context.ProcessedKeys.Add(key);

                    context.RegisterExistingOpening(opening, match);
                    entry.Status = ProcessingStatus.Success;
                    entry.OpeningElementId = opening.Id.IntegerValue.ToString(CultureInfo.InvariantCulture);

                    if (attempt > 1)
                    {
                        notes.Add("Отверстие размещено со второй попытки после внутреннего сбоя Revit.");
                    }

                    break;
                }
                catch (Exception ex)
                {
                    while (notes.Count > notesBeforeAttempt)
                        notes.RemoveAt(notes.Count - 1);

                    if (transaction != null && transaction.HasStarted() && !transaction.HasEnded())
                    {
                        try
                        {
                            transaction.RollBack();
                        }
                        catch (Exception)
                        {
                            // Игнорируем ошибку отката — исходная ошибка важнее.
                        }
                    }

                    bool canRetry = attempt < MaxPlacementAttempts && IsTransientNativeFailure(ex);
                    if (canRetry)
                    {
                        diagnostics.Insert(0, "Повторная попытка после нативного сбоя Revit: " + ex.Message);
                        continue;
                    }

                    entry.Status = ProcessingStatus.PlacementFailed;
                    entry.Reason = "Не удалось разместить отверстие: " + ex.Message;
                    entry.OpeningElementId = string.Empty;
                    diagnostics.Insert(0, "Исключение при создании/заполнении отверстия: " + ex);
                }
                finally
                {
                    if (transaction != null)
                        transaction.Dispose();
                }
            }
        }

        private static string GetHostTypeDisplayName(OpeningHostType hostType)
        {
            return hostType == OpeningHostType.Wall
                ? "Отверстие в стене"
                : "Отверстие в плите";
        }

        private static string GetHostName(OpeningHostType hostType)
        {
            return hostType == OpeningHostType.Wall ? "стена" : "плита";
        }

        private static bool TryGetTaskPoint(
            FamilyInstance taskInstance,
            Transform transform,
            out XYZ point,
            out double rotation)
        {
            point = null;
            rotation = 0;

            var locationPoint = taskInstance.Location as LocationPoint;
            XYZ localPoint;
            double localRotation = 0;

            if (locationPoint != null)
            {
                localPoint = locationPoint.Point;
                localRotation = locationPoint.Rotation;
            }
            else
            {
                BoundingBoxXYZ bounds = GetWorldBoundingBox(taskInstance);
                if (bounds == null)
                    return false;

                localPoint = (bounds.Min + bounds.Max) * 0.5;
            }

            if (localPoint == null)
                return false;

            point = transform.OfPoint(localPoint);

            XYZ localDirection = new XYZ(
                Math.Cos(localRotation),
                Math.Sin(localRotation),
                0);
            XYZ worldDirection = transform.OfVector(localDirection);

            double length = Math.Sqrt(
                worldDirection.X * worldDirection.X +
                worldDirection.Y * worldDirection.Y);

            if (length > 1e-9)
                rotation = Math.Atan2(worldDirection.Y / length, worldDirection.X / length);

            return true;
        }

        private static string DescribePoint(XYZ point)
        {
            if (point == null)
                return "не определена";

            return string.Format(
                CultureInfo.CurrentCulture,
                "X={0:0} мм, Y={1:0} мм, Z={2:0} мм",
                point.X / FeetPerMm,
                point.Y / FeetPerMm,
                point.Z / FeetPerMm);
        }

        private static string DescribeTransform(Transform transform)
        {
            if (transform == null)
                return "не определена";

            return string.Format(
                CultureInfo.CurrentCulture,
                "начало X={0:0} мм, Y={1:0} мм, Z={2:0} мм",
                transform.Origin.X / FeetPerMm,
                transform.Origin.Y / FeetPerMm,
                transform.Origin.Z / FeetPerMm);
        }

        /// <summary>
        /// Готовит данные задания один раз перед обходом экземпляров:
        /// проверяет структуру сопоставлений и читает метаданные целевых параметров.
        /// </summary>
        private static PreparedTask PrepareTask(
            ProcessingContext context,
            TransferTaskSettings task)
        {
            var prepared = new PreparedTask();

            if (task == null || task.OpeningSymbol == null || task.OpeningSymbol.Symbol == null)
            {
                prepared.StructureError = "Не выбрано семейство отверстия КР.";
                return prepared;
            }

            string error;
            // Те же правила, что в окнах: габаритные строки обязательны,
            // пустые дополнительные строки допустимы.
            if (!MappingValidation.ValidateStructure(task.Mappings, out error))
            {
                prepared.StructureError = error;
                return prepared;
            }

            FamilySymbol openingSymbol = task.OpeningSymbol.Symbol;

            foreach (ParameterMappingRow mapping in task.Mappings)
            {
                if (MappingValidation.IsEmpty(mapping))
                    continue;

                prepared.Mappings.Add(new PreparedMapping
                {
                    SourceParameter = mapping.SourceParameter,
                    TargetParameter = mapping.TargetParameter,
                    IsDimensional = mapping.IsDimensional,
                    Target = context.GetTargetParameterInfo(
                        openingSymbol, mapping.TargetParameter)
                });
            }

            return prepared;
        }

        private static bool TryBuildWriteOperations(
            FamilyInstance taskInstance,
            PreparedTask task,
            List<string> notes,
            out List<ParameterWrite> writes,
            out string error)
        {
            writes = new List<ParameterWrite>();
            error = string.Empty;

            foreach (PreparedMapping mapping in task.Mappings)
            {
                string pair = string.Format("«{0} → {1}»",
                    mapping.SourceParameter, mapping.TargetParameter);

                Parameter source = FindParameter(taskInstance, mapping.SourceParameter);
                if (source == null)
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "Параметр задания «{0}» отсутствует — сопоставление {1} пропущено.",
                            mapping.SourceParameter, pair));
                        continue;
                    }

                    error = string.Format(
                        "В семействе задания отсутствует параметр <{0}>.", mapping.SourceParameter);
                    return false;
                }

                if (!HasValue(source))
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "У задания пустое значение параметра «{0}» — сопоставление {1} пропущено.",
                            mapping.SourceParameter, pair));
                        continue;
                    }

                    error = string.Format(
                        "У задания пустое или незафиксированное значение параметра <{0}>.",
                        mapping.SourceParameter);
                    return false;
                }

                if (mapping.IsDimensional &&
                    source.StorageType == StorageType.Double &&
                    Math.Abs(source.AsDouble()) < 1e-9)
                {
                    error = string.Format(
                        "Габаритный параметр <{0}> равен нулю.", mapping.SourceParameter);
                    return false;
                }

                TargetParameterInfo target = mapping.Target;

                if (target == null)
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "Параметр отверстия «{0}» отсутствует — сопоставление {1} пропущено.",
                            mapping.TargetParameter, pair));
                        continue;
                    }

                    error = string.Format(
                        "В семействе отверстия КР отсутствует параметр <{0}>.",
                        mapping.TargetParameter);
                    return false;
                }

                if (target.IsReadOnly)
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "Параметр отверстия «{0}» доступен только для чтения — сопоставление {1} пропущено.",
                            mapping.TargetParameter, pair));
                        continue;
                    }

                    error = string.Format(
                        "Параметр отверстия КР <{0}> доступен только для чтения.",
                        mapping.TargetParameter);
                    return false;
                }

                ParameterType sourceType = GetParameterType(source);

                if (sourceType != ParameterType.Invalid &&
                    target.ParameterType != ParameterType.Invalid &&
                    !ParameterCompatibility.IsCompatible(sourceType, target.ParameterType))
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "Параметры {0} несовместимы по типу — сопоставление пропущено.", pair));
                        continue;
                    }

                    error = string.Format(
                        "Параметры <{0}> → <{1}> несовместимы по типу.",
                        mapping.SourceParameter, mapping.TargetParameter);
                    return false;
                }

                if (!CanWriteStorage(source, target.StorageType))
                {
                    if (!mapping.IsDimensional)
                    {
                        notes.Add(string.Format(
                            "Значение параметра «{0}» нельзя записать в «{1}» — сопоставление пропущено.",
                            mapping.SourceParameter, mapping.TargetParameter));
                        continue;
                    }

                    error = string.Format(
                        "Значение параметра <{0}> нельзя записать в параметр <{1}>. " +
                        "Типы хранения значения несовместимы.",
                        mapping.SourceParameter, mapping.TargetParameter);
                    return false;
                }

                writes.Add(new ParameterWrite
                {
                    TargetName = mapping.TargetParameter,
                    Source = source,
                    IsDimensional = mapping.IsDimensional
                });
            }

            return true;
        }

        private static FamilyInstance CreateOpeningInstance(
            Document document,
            FamilySymbol symbol,
            HostMatch match,
            XYZ point,
            Level level,
            double rotation)
        {
            if (IsWorkPlaneBased(symbol))
            {
                if (match.Reference == null)
                {
                    throw new InvalidOperationException(
                        "Для семейства отверстия, размещаемого на грани, не найдена грань основы.");
                }

                // Направление задания лежит в плане; для наклонной/вертикальной грани
                // проецируем его на плоскость грани, чтобы отверстие осталось в основе.
                XYZ direction = GetFaceDirection(match, rotation);
                return document.Create.NewFamilyInstance(
                    match.Reference, match.FacePoint, direction, symbol);
            }

            XYZ insertionPoint = ResolveHostInsertionPoint(match, point);

            return document.Create.NewFamilyInstance(
                insertionPoint, symbol, match.Element, level, StructuralType.NonStructural);
        }

        /// <summary>
        /// Точка вставки для host-based семейства: для стены — проекция на осевую
        /// линию стены на нужной высоте; для плиты — исходная точка, если она внутри
        /// габаритной рамки, иначе проекция на грань.
        /// </summary>
        private static XYZ ResolveHostInsertionPoint(HostMatch match, XYZ point)
        {
            if (match == null || point == null)
                return point;

            if (match.HostType == OpeningHostType.Wall)
            {
                XYZ axisPoint = ProjectPointToWallAxis(match.Element as Wall, point);
                if (axisPoint != null)
                    return axisPoint;
            }

            XYZ insertionPoint = point;
            BoundingBoxXYZ hostBounds = GetWorldBoundingBox(match.Element);
            if (hostBounds != null && !IsInsideBox(hostBounds, point, HostContainmentTolerance))
                insertionPoint = match.FacePoint;

            return insertionPoint;
        }

        private static XYZ ProjectPointToWallAxis(Wall wall, XYZ point)
        {
            if (wall == null || point == null)
                return null;

            try
            {
                var location = wall.Location as LocationCurve;
                Curve curve = location == null ? null : location.Curve;
                if (curve == null)
                    return null;

                XYZ start = curve.GetEndPoint(0);
                XYZ end = curve.GetEndPoint(1);
                if (Math.Abs(start.Z - end.Z) > 1e-6)
                    return null;

                IntersectionResult projection = curve.Project(
                    new XYZ(point.X, point.Y, start.Z));
                if (projection == null || projection.XYZPoint == null)
                    return null;

                double z = point.Z;
                BoundingBoxXYZ bounds = GetWorldBoundingBox(wall);
                if (bounds != null)
                    z = Math.Max(bounds.Min.Z, Math.Min(bounds.Max.Z, z));

                return new XYZ(projection.XYZPoint.X, projection.XYZPoint.Y, z);
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static string GetHostRestriction(Element host)
        {
            var wall = host as Wall;
            if (wall == null)
                return null;

            try
            {
                WallType wallType = wall.WallType;
                if (wallType != null)
                {
                    if (wallType.Kind == WallKind.Curtain)
                        return "витражная стена (Curtain Wall)";
                    if (wallType.Kind == WallKind.Stacked)
                        return "составная стена (Stacked Wall)";
                }
            }
            catch (Exception)
            {
            }

            try
            {
                if (wall.IsStackedWall || wall.IsStackedWallMember)
                    return "составная стена (Stacked Wall)";
            }
            catch (Exception)
            {
            }

            return null;
        }

        private static void ApplyFailureHandling(
            Transaction transaction,
            OpeningFailuresPreprocessor preprocessor)
        {
            FailureHandlingOptions options = transaction.GetFailureHandlingOptions();
            options.SetFailuresPreprocessor(preprocessor);
            options.SetClearAfterRollback(true);
            options.SetDelayedMiniWarnings(false);
            options.SetForcedModalHandling(false);
            transaction.SetFailureHandlingOptions(options);
        }

        private static bool IsTransientNativeFailure(Exception exception)
        {
            for (Exception current = exception; current != null; current = current.InnerException)
            {
                if (current is SEHException || current is ExternalException)
                    return true;
            }

            return false;
        }

        private static bool IsWorkPlaneBased(FamilySymbol symbol)
        {
            return symbol != null &&
                   symbol.Family != null &&
                   symbol.Family.FamilyPlacementType == FamilyPlacementType.WorkPlaneBased;
        }

        /// <summary>
        /// Направление в плоскости грани: направление задания в плане, спроецированное
        /// на плоскость грани. Если проекция вырождена, используется ось грани.
        /// </summary>
        private static XYZ GetFaceDirection(HostMatch match, double rotation)
        {
            XYZ desired = new XYZ(Math.Cos(rotation), Math.Sin(rotation), 0);
            XYZ normal = match.Normal;

            if (normal != null && normal.GetLength() > 1e-9)
            {
                XYZ projected = desired - normal * desired.DotProduct(normal);
                if (projected.GetLength() > 1e-6)
                    return projected.Normalize();
            }

            return match.Direction != null &&
                   match.Direction.GetLength() > 1e-9
                ? match.Direction.Normalize()
                : XYZ.BasisX;
        }

        private static bool IsInsideBox(BoundingBoxXYZ box, XYZ point, double tolerance)
        {
            return point != null &&
                   point.X >= box.Min.X - tolerance && point.X <= box.Max.X + tolerance &&
                   point.Y >= box.Min.Y - tolerance && point.Y <= box.Max.Y + tolerance &&
                   point.Z >= box.Min.Z - tolerance && point.Z <= box.Max.Z + tolerance;
        }

        /// <summary>
        /// Ближайшая подходящая грань конструкции. Точка должна попадать в контур грани —
        /// это учитывает высоту стены и реальную форму плиты, а не только габаритную рамку.
        /// </summary>
        private static FaceProjection FindBestFaceProjection(
            Element element,
            XYZ point,
            OpeningHostType hostType)
        {
            var hostObject = element as HostObject;
            if (hostObject == null)
                return null;

            var references = new List<Reference>();

            if (hostType == OpeningHostType.Wall)
            {
                TryAddFaces(references, hostObject, ShellLayerType.Exterior);
                TryAddFaces(references, hostObject, ShellLayerType.Interior);
            }
            else
            {
                TryAddTopBottomFaces(references, hostObject, true);
                TryAddTopBottomFaces(references, hostObject, false);
            }

            FaceProjection best = null;

            foreach (Reference reference in references)
            {
                Face face = element.GetGeometryObjectFromReference(reference) as Face;
                if (face == null)
                    continue;

                IntersectionResult projection = face.Project(point);
                if (projection == null || projection.XYZPoint == null)
                    continue;

                if (projection.UVPoint != null)
                {
                    try
                    {
                        // Контур грани ограничен и по высоте стены, и по реальной форме плиты.
                        if (!face.IsInside(projection.UVPoint))
                            continue;
                    }
                    catch (Exception)
                    {
                        // Грань без параметризации — остаётся проверка по расстоянию.
                    }
                }

                double distance = projection.XYZPoint.DistanceTo(point);
                if (best != null && distance >= best.Distance)
                    continue;

                XYZ direction = XYZ.BasisX;
                XYZ normal = null;
                var planarFace = face as PlanarFace;
                if (planarFace != null)
                {
                    if (planarFace.XVector != null &&
                        planarFace.XVector.GetLength() > 1e-9)
                    {
                        direction = planarFace.XVector;
                    }

                    if (planarFace.FaceNormal != null &&
                        planarFace.FaceNormal.GetLength() > 1e-9)
                    {
                        normal = planarFace.FaceNormal.Normalize();
                    }
                }

                best = new FaceProjection
                {
                    Reference = reference,
                    Point = projection.XYZPoint,
                    Direction = direction,
                    Normal = normal,
                    Distance = distance
                };
            }

            return best;
        }

        private static HostMatch BuildWallMatch(
            Element element,
            XYZ point,
            double searchRadiusFeet,
            BoundingBoxXYZ bounds)
        {
            var wall = element as Wall;
            if (wall == null || bounds == null)
                return null;

            double halfWidth = GetHalfWidth(element);
            double axisDistance = double.MaxValue;
            bool hasAxis = false;

            Curve axis = null;
            try
            {
                var location = wall.Location as LocationCurve;
                axis = location == null ? null : location.Curve;
            }
            catch (Exception)
            {
                axis = null;
            }

            if (axis != null)
            {
                try
                {
                    // Горизонтальное расстояние до осевой линии — дешёвая проверка в плане.
                    double baseZ = axis.GetEndPoint(0).Z;
                    IntersectionResult result = axis.Project(new XYZ(point.X, point.Y, baseZ));
                    if (result != null)
                    {
                        hasAxis = true;
                        axisDistance = result.Distance;
                    }
                }
                catch (Exception)
                {
                    hasAxis = false;
                }
            }

            if (!hasAxis)
            {
                // Стены без осевой линии (витражи, in-place) — откат на габаритную рамку.
                axisDistance = DistanceToBox(point, bounds);
                halfWidth = 0;
            }

            // Отсев до обращения к геометрии: стена дальше радиуса поиска не нужна.
            if (axisDistance > halfWidth + searchRadiusFeet)
                return null;

            FaceProjection projection = FindBestFaceProjection(
                element, point, OpeningHostType.Wall);

            // Нет грани, в контур которой попадает точка (в том числе выше/ниже стены),
            // либо проекция уходит за радиус — такая стена не может быть основой.
            if (projection == null || projection.Distance > searchRadiusFeet)
                return null;

            // Высота: точка должна попадать в пределы стены по Z.
            bool insideHeight =
                point.Z >= bounds.Min.Z - HostContainmentTolerance &&
                point.Z <= bounds.Max.Z + HostContainmentTolerance;

            bool insideThickness =
                axisDistance <= halfWidth + HostContainmentTolerance;

            return new HostMatch
            {
                Element = element,
                HostType = OpeningHostType.Wall,
                Reference = projection.Reference,
                FacePoint = projection.Point,
                Direction = projection.Direction,
                Normal = projection.Normal,
                FaceDistance = projection.Distance,
                PlanDistance = Math.Max(0, axisDistance - halfWidth),
                Volume = BoxVolume(bounds),
                IsContained = insideThickness && insideHeight
            };
        }

        private static HostMatch BuildFloorMatch(
            Element element,
            XYZ point,
            double searchRadiusFeet,
            BoundingBoxXYZ bounds)
        {
            if (bounds == null)
                return null;

            // Дешёвый отсев до геометрии: снаружи габаритной рамки контура быть не может.
            if (point.X < bounds.Min.X - HostContainmentTolerance ||
                point.X > bounds.Max.X + HostContainmentTolerance ||
                point.Y < bounds.Min.Y - HostContainmentTolerance ||
                point.Y > bounds.Max.Y + HostContainmentTolerance)
            {
                return null;
            }

            // Ограничение поиска по оси Z: плита должна быть не дальше радиуса поиска.
            if (point.Z < bounds.Min.Z - searchRadiusFeet - HostContainmentTolerance ||
                point.Z > bounds.Max.Z + searchRadiusFeet + HostContainmentTolerance)
            {
                return null;
            }

            FaceProjection projection = FindBestFaceProjection(
                element, point, OpeningHostType.Floor);

            // Для плиты попадание в контур верхней/нижней грани и есть «точка внутри».
            if (projection == null)
                return null;

            // Расстояние именно по оси Z от точки задания до грани плиты не должно
            // превышать лимит поиска (предварительное ограничение 100 мм).
            double verticalDistance = Math.Abs(point.Z - projection.Point.Z);
            if (verticalDistance > searchRadiusFeet)
                return null;

            return new HostMatch
            {
                Element = element,
                HostType = OpeningHostType.Floor,
                Reference = projection.Reference,
                FacePoint = projection.Point,
                Direction = projection.Direction,
                Normal = projection.Normal,
                FaceDistance = projection.Distance,
                PlanDistance = 0,
                Volume = BoxVolume(bounds),
                IsContained = true
            };
        }

        private static HostMatch FindHost(
            ProcessingContext context,
            XYZ point,
            double searchRadiusFeet,
            out string reason,
            out string details,
            out bool anyHostElement)
        {
            reason = string.Empty;
            details = string.Empty;
            anyHostElement = false;

            // Отсев по заранее собранным габаритным рамкам стен и плит:
            // не пересобираем FilteredElementCollector на каждый экземпляр задания.
            double margin = searchRadiusFeet + HostContainmentTolerance;
            double minX = point.X - margin;
            double maxX = point.X + margin;
            double minY = point.Y - margin;
            double maxY = point.Y + margin;
            double minZ = point.Z - margin;
            double maxZ = point.Z + margin;

            var contained = new List<HostMatch>();
            var nearby = new List<HostMatch>();
            bool anyElement = false;

            foreach (HostCandidate candidate in context.HostCandidates)
            {
                BoundingBoxXYZ bounds = candidate.Bounds;
                if (bounds == null)
                    continue;

                // Габаритная рамка не пересекает куб «радиус поиска» вокруг точки задания.
                if (bounds.Max.X < minX || bounds.Min.X > maxX ||
                    bounds.Max.Y < minY || bounds.Min.Y > maxY ||
                    bounds.Max.Z < minZ || bounds.Min.Z > maxZ)
                {
                    continue;
                }

                anyElement = true;

                HostMatch match = candidate.HostType == OpeningHostType.Wall
                    ? BuildWallMatch(candidate.Element, point, searchRadiusFeet, bounds)
                    : BuildFloorMatch(candidate.Element, point, searchRadiusFeet, bounds);

                if (match == null)
                    continue;

                // Для стены проекция точки на грань не должна «уезжать» дальше лимита поиска.
                // У плиты ограничение по Z уже проверено при построении совпадения.
                if (candidate.HostType == OpeningHostType.Wall && match.FaceDistance > searchRadiusFeet)
                    continue;

                if (match.IsContained)
                    contained.Add(match);
                else if (match.PlanDistance <= searchRadiusFeet)
                    nearby.Add(match);
            }

            HostMatch best = null;

            if (contained.Count > 0)
            {
                best = contained
                    .OrderBy(candidate => candidate.FaceDistance)
                    .ThenBy(candidate => candidate.HostType == OpeningHostType.Wall ? 0 : 1)
                    .ThenBy(candidate => candidate.Volume)
                    .First();
            }
            else if (nearby.Count > 0)
            {
                best = nearby
                    .OrderBy(candidate => candidate.FaceDistance)
                    .ThenBy(candidate => candidate.HostType == OpeningHostType.Wall ? 0 : 1)
                    .ThenBy(candidate => candidate.PlanDistance)
                    .ThenBy(candidate => candidate.Volume)
                    .First();
            }

            if (best != null)
                return best;

            anyHostElement = anyElement;
            reason = anyElement
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    "Точка задания не попадает на грань стены или плиты перекрытия в радиусе {0:0} мм.",
                    searchRadiusFeet / FeetPerMm)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "В радиусе {0:0} мм не найдена стена или плита перекрытия.",
                    searchRadiusFeet / FeetPerMm);

            details = BuildHostNotFoundDetails(context, point);
            return null;
        }

        /// <summary>
        /// Диагностика для отчёта: координаты точки задания в активной модели
        /// и фактическое расстояние до ближайшей стены или плиты.
        /// Использует тот же кэш габаритных рамок, без повторных выборок из модели.
        /// </summary>
        private static string BuildHostNotFoundDetails(
            ProcessingContext context,
            XYZ point)
        {
            string pointText = string.Format(
                CultureInfo.CurrentCulture,
                "Точка задания в активной модели: X={0:0} мм, Y={1:0} мм, Z={2:0} мм.",
                point.X / FeetPerMm,
                point.Y / FeetPerMm,
                point.Z / FeetPerMm);

            Element nearest = null;
            OpeningHostType nearestType = OpeningHostType.Wall;
            double nearestDistance = double.MaxValue;

            try
            {
                foreach (HostCandidate candidate in context.HostCandidates)
                {
                    BoundingBoxXYZ bounds = candidate.Bounds;
                    if (bounds == null)
                        continue;

                    double distance = DistanceToBox(point, bounds);
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearest = candidate.Element;
                        nearestType = candidate.HostType;
                    }
                }
            }
            catch (Exception)
            {
                return pointText;
            }

            if (nearest != null && nearestDistance <= 100000.0 * FeetPerMm)
            {
                string hostName = GetHostName(nearestType);
                string nearestText = nearestDistance <= HostContainmentTolerance
                    ? string.Format(
                        CultureInfo.CurrentCulture,
                        "Точка попадает в габаритную рамку ближайшей конструкции «{0}» (Id {1}), но грань не подошла.",
                        hostName, nearest.Id.IntegerValue)
                    : string.Format(
                        CultureInfo.CurrentCulture,
                        "Ближайшая конструкция «{0}» в активной модели — {1:0.0} м (Id {2}).",
                        hostName,
                        nearestDistance / FeetPerMm / 1000.0,
                        nearest.Id.IntegerValue);

                return pointText + " " + nearestText;
            }

            return pointText + " " + string.Format(
                CultureInfo.CurrentCulture,
                "Стен и плит в радиусе 100 м от точки не найдено.");
        }

        private static double GetHalfWidth(Element element)
        {
            var wall = element as Wall;
            if (wall == null)
                return 0;

            try
            {
                return Math.Abs(wall.Width) * 0.5;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        private static void TryAddFaces(
            ICollection<Reference> destination,
            HostObject host,
            ShellLayerType side)
        {
            try
            {
                foreach (Reference reference in HostObjectUtils.GetSideFaces(host, side))
                    destination.Add(reference);
            }
            catch (Exception)
            {
                // У стены может не быть слоя с указанной стороны.
            }
        }

        private static void TryAddTopBottomFaces(
            ICollection<Reference> destination,
            HostObject host,
            bool top)
        {
            try
            {
                IList<Reference> faces = top
                    ? HostObjectUtils.GetTopFaces(host)
                    : HostObjectUtils.GetBottomFaces(host);

                foreach (Reference reference in faces)
                    destination.Add(reference);
            }
            catch (Exception)
            {
                // Плита может не иметь подходящих граней.
            }
        }

        private static void ApplyRotation(
            Document document,
            FamilyInstance opening,
            XYZ point,
            double desiredRotation)
        {
            var locationPoint = opening.Location as LocationPoint;
            double currentRotation = locationPoint == null ? 0 : locationPoint.Rotation;
            double delta = NormalizeAngle(desiredRotation - currentRotation);

            if (Math.Abs(delta) < 1e-4)
                return;

            XYZ center = locationPoint != null ? locationPoint.Point : point;

            try
            {
                Line axis = Line.CreateBound(center, center + XYZ.BasisZ);
                ElementTransformUtils.RotateElement(document, opening.Id, axis, delta);
            }
            catch (Exception)
            {
                // Для семейств, ориентация которых задаётся основой, поворот может быть
                // недоступен — создание отверстия при этом не считается ошибкой.
            }
        }

        private static Level ResolveLevel(
            Document document,
            Element host,
            XYZ point,
            IList<Level> cachedLevels)
        {
            if (host != null && host.LevelId != ElementId.InvalidElementId)
            {
                var hostLevel = document.GetElement(host.LevelId) as Level;
                if (hostLevel != null)
                    return hostLevel;
            }

            IList<Level> levels = cachedLevels;
            if (levels == null)
            {
                levels = new FilteredElementCollector(document)
                    .OfClass(typeof(Level))
                    .Cast<Level>()
                    .OrderBy(level => level.Elevation)
                    .ToList();
            }

            if (levels.Count == 0)
                return null;

            return levels
                .OrderBy(level => Math.Abs(level.Elevation - point.Z))
                .First();
        }

        private static HashSet<string> CollectProcessedKeys(
            Document document,
            ICollection<ExistingOpening> existingOpenings)
        {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (FamilyInstance instance in new FilteredElementCollector(document)
                .OfClass(typeof(FamilyInstance))
                .Cast<FamilyInstance>())
            {
                if (instance.Category == null ||
                    instance.Category.Id.IntegerValue != (int)BuiltInCategory.OST_Windows)
                {
                    continue;
                }

                Parameter source = FindParameter(instance, SourceParameterName);
                Parameter uniqueId = FindParameter(instance, UniqueIdParameterName);
                if (source == null || uniqueId == null)
                    continue;

                string sourceValue = ReadString(source);
                string uniqueIdValue = ReadString(uniqueId);

                if (!string.IsNullOrEmpty(sourceValue) && !string.IsNullOrEmpty(uniqueIdValue))
                {
                    keys.Add(MakeKey(sourceValue, uniqueIdValue));

                    if (existingOpenings != null)
                    {
                        XYZ center = GetElementCenter(instance);
                        if (center != null)
                        {
                            existingOpenings.Add(new ExistingOpening
                            {
                                ElementId = instance.Id.IntegerValue,
                                HostId = GetHostId(instance),
                                Center = center
                            });
                        }
                    }
                }
            }

            return keys;
        }

        private static XYZ GetElementCenter(Element element)
        {
            if (element == null)
                return null;

            try
            {
                var locationPoint = element.Location as LocationPoint;
                if (locationPoint != null && locationPoint.Point != null)
                    return locationPoint.Point;
            }
            catch (Exception)
            {
            }

            try
            {
                BoundingBoxXYZ box = element.get_BoundingBox(null);
                if (box != null)
                    return (box.Min + box.Max) * 0.5;
            }
            catch (Exception)
            {
            }

            return null;
        }

        private static int GetHostId(FamilyInstance instance)
        {
            if (instance == null)
                return 0;

            try
            {
                Element host = instance.Host;
                if (host != null)
                    return host.Id.IntegerValue;
            }
            catch (Exception)
            {
            }

            return 0;
        }

        private static RevitLinkInstance FindLinkInstance(
            Document activeDoc,
            LinkedModelInfo link,
            Document taskDocument)
        {
            List<RevitLinkInstance> links = new FilteredElementCollector(activeDoc)
                .OfClass(typeof(RevitLinkInstance))
                .Cast<RevitLinkInstance>()
                .ToList();

            RevitLinkInstance byInfo = null;
            if (link != null)
            {
                byInfo = links.FirstOrDefault(x => x.Id == link.LinkInstanceId)
                      ?? links.FirstOrDefault(x => string.Equals(
                          x.Name, link.Name, StringComparison.OrdinalIgnoreCase));
            }

            // Если в модели несколько экземпляров одной и той же связи с разными
            // преобразованиями, берём именно ту, что выбрана в форме.
            if (byInfo != null && IsLinkDocument(byInfo, taskDocument))
                return byInfo;

            if (taskDocument != null && !ReferenceEquals(taskDocument, activeDoc))
            {
                RevitLinkInstance byDocument = links.FirstOrDefault(x => IsLinkDocument(x, taskDocument));

                if (byDocument != null)
                    return byDocument;
            }

            return byInfo;
        }

        private static bool IsLinkDocument(RevitLinkInstance link, Document document)
        {
            if (link == null || document == null)
                return false;

            try
            {
                return ReferenceEquals(link.GetLinkDocument(), document);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string GetSourceModelName(
            Document taskDocument,
            LinkedModelInfo link,
            TransferTaskSettings task)
        {
            if (task != null && task.TaskSymbol != null &&
                !string.IsNullOrWhiteSpace(task.TaskSymbol.SourceModelName))
            {
                return task.TaskSymbol.SourceModelName;
            }

            if (link != null && !string.IsNullOrWhiteSpace(link.Name))
                return link.Name;

            return taskDocument == null ? string.Empty : taskDocument.Title;
        }

        private static string GetSection(
            LinkedModelInfo link,
            Document taskDocument,
            string sourceModelName)
        {
            var candidates = new List<string>();
            if (link != null)
            {
                candidates.Add(link.Path);
                candidates.Add(link.Name);
            }

            candidates.Add(sourceModelName);
            if (taskDocument != null)
                candidates.Add(taskDocument.Title);

            foreach (string candidate in candidates)
            {
                if (string.IsNullOrEmpty(candidate))
                    continue;

                string section = SectionResolver.FindSection(candidate);
                if (!string.IsNullOrEmpty(section))
                    return section;
            }

            return string.Empty;
        }

        private static string MakeKey(string sourceModelName, string uniqueId)
        {
            return (sourceModelName ?? string.Empty).Trim() +
                   "\u0001" +
                   (uniqueId ?? string.Empty).Trim();
        }

        private static Parameter FindParameter(Element element, string name)
        {
            if (element == null || string.IsNullOrWhiteSpace(name))
                return null;

            Parameter parameter = element.LookupParameter(name);
            if (parameter != null)
                return parameter;

            parameter = FindParameterInCollection(element.Parameters, name);
            if (parameter != null)
                return parameter;

            var instance = element as FamilyInstance;
            if (instance != null && instance.Symbol != null)
                return FindParameterOnSymbolOrFamily(instance.Symbol, name);

            var symbol = element as FamilySymbol;
            if (symbol != null)
                return FindParameterOnSymbolOrFamily(symbol, name);

            return null;
        }

        private static Parameter FindParameterOnSymbolOrFamily(FamilySymbol symbol, string name)
        {
            if (symbol == null)
                return null;

            Parameter parameter = FindParameterInCollection(symbol.Parameters, name);
            if (parameter != null)
                return parameter;

            if (symbol.Family != null)
                return FindParameterInCollection(symbol.Family.Parameters, name);

            return null;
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
        private static Parameter FindParameterInCollection(
            ParameterSet parameters,
            string name)
        {
            if (parameters == null)
                return null;

            foreach (Parameter parameter in parameters.Cast<Parameter>())
            {
                if (parameter.Definition == null)
                    continue;

                if (string.Equals(parameter.Definition.Name, name,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return parameter;
                }
            }

            return null;
        }

        private static Parameter FindCommentParameter(Element element)
        {
            Parameter parameter = FindParameter(element, CommentParameterName);
            if (parameter != null)
                return parameter;

            return element == null
                ? null
                : element.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS);
        }

        private static bool HasValue(Parameter parameter)
        {
            if (parameter == null)
                return false;

            switch (parameter.StorageType)
            {
                case StorageType.String:
                    return !string.IsNullOrWhiteSpace(parameter.AsString());

                case StorageType.ElementId:
                    return parameter.AsElementId() != ElementId.InvalidElementId;

                case StorageType.Integer:
                case StorageType.Double:
                    return true;

                default:
                    return false;
            }
        }

        private static bool CanWriteStorage(Parameter source, StorageType targetStorage)
        {
            if (source == null)
                return false;

            switch (targetStorage)
            {
                case StorageType.String:
                    return source.StorageType == StorageType.String ||
                           source.StorageType == StorageType.Integer ||
                           source.StorageType == StorageType.Double;

                case StorageType.Integer:
                case StorageType.Double:
                    return source.StorageType == StorageType.Integer ||
                           source.StorageType == StorageType.Double ||
                           source.StorageType == StorageType.String;

                case StorageType.ElementId:
                    return source.StorageType == StorageType.ElementId;

                default:
                    return false;
            }
        }

        private static ParameterType GetParameterType(Parameter parameter)
        {
            if (parameter == null || parameter.Definition == null)
                return ParameterType.Invalid;

            try
            {
                return parameter.Definition.ParameterType;
            }
            catch (Exception)
            {
                return ParameterType.Invalid;
            }
        }

        private static void WriteValue(Parameter target, Parameter source, string targetName)
        {
            if (target == null || source == null)
                throw new InvalidOperationException("Параметр для записи не найден.");

            if (target.IsReadOnly)
            {
                throw new InvalidOperationException(string.Format(
                    "Параметр «{0}» доступен только для чтения.", targetName));
            }

            bool written;
            switch (target.StorageType)
            {
                case StorageType.String:
                    written = target.Set(GetText(source));
                    break;

                case StorageType.Integer:
                    written = target.Set(GetInteger(source));
                    break;

                case StorageType.Double:
                    written = target.Set(GetDouble(source));
                    break;

                case StorageType.ElementId:
                    written = target.Set(source.AsElementId());
                    break;

                default:
                    throw new InvalidOperationException(string.Format(
                        "Тип параметра «{0}» не поддерживается для записи.", targetName));
            }

            if (!written)
            {
                throw new InvalidOperationException(string.Format(
                    "Не удалось записать значение в параметр «{0}».", targetName));
            }
        }

        /// <summary>
        /// Пытается записать служебный текст. Отсутствие параметра или невозможность
        /// записи не прерывают создание отверстия — причина попадает в примечания журнала.
        /// </summary>
        private static bool TrySetInternalText(
            Element element,
            string parameterName,
            string value,
            List<string> notes)
        {
            Parameter parameter = FindParameter(element, parameterName);
            if (parameter == null)
            {
                notes.Add(string.Format(
                    "Параметр «{0}» не найден — значение не записано.", parameterName));
                return false;
            }

            return TrySetText(parameter, value, parameterName, notes);
        }

        private static bool TrySetText(
            Parameter parameter,
            string value,
            string parameterName,
            List<string> notes)
        {
            if (parameter.StorageType != StorageType.String)
            {
                notes.Add(string.Format(
                    "Параметр «{0}» не текстовый — значение не записано.", parameterName));
                return false;
            }

            if (parameter.IsReadOnly)
            {
                notes.Add(string.Format(
                    "Параметр «{0}» доступен только для чтения — значение не записано.", parameterName));
                return false;
            }

            try
            {
                if (!parameter.Set(value ?? string.Empty))
                {
                    notes.Add(string.Format(
                        "Не удалось записать значение в параметр «{0}».", parameterName));
                    return false;
                }
            }
            catch (Exception ex)
            {
                notes.Add(string.Format(
                    "Не удалось записать значение в параметр «{0}»: {1}", parameterName, ex.Message));
                return false;
            }

            return true;
        }

        private static string GetText(Parameter source)
        {
            if (source.StorageType == StorageType.String)
                return source.AsString() ?? string.Empty;

            string display = source.AsValueString();
            if (!string.IsNullOrEmpty(display))
                return display;

            if (source.StorageType == StorageType.Integer)
                return source.AsInteger().ToString(CultureInfo.InvariantCulture);

            if (source.StorageType == StorageType.Double)
                return source.AsDouble().ToString("R", CultureInfo.InvariantCulture);

            return string.Empty;
        }

        private static int GetInteger(Parameter source)
        {
            switch (source.StorageType)
            {
                case StorageType.Integer:
                    return source.AsInteger();

                case StorageType.Double:
                    return (int)Math.Round(source.AsDouble());

                case StorageType.String:
                    string text = source.AsString();
                    int number;
                    if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ||
                        int.TryParse(text, NumberStyles.Integer, CultureInfo.CurrentCulture, out number))
                    {
                        return number;
                    }

                    if (string.Equals(text, "Да", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(text, "Yes", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(text, "True", StringComparison.OrdinalIgnoreCase))
                    {
                        return 1;
                    }

                    return 0;

                default:
                    return 0;
            }
        }

        private static double GetDouble(Parameter source)
        {
            switch (source.StorageType)
            {
                case StorageType.Double:
                    return source.AsDouble();

                case StorageType.Integer:
                    return source.AsInteger();

                case StorageType.String:
                    string text = source.AsString();
                    double number;
                    if (double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
                            CultureInfo.InvariantCulture, out number) ||
                        double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands,
                            CultureInfo.CurrentCulture, out number))
                    {
                        return number;
                    }

                    return 0;

                default:
                    return 0;
            }
        }

        private static string ReadString(Parameter parameter)
        {
            if (parameter == null)
                return string.Empty;

            if (parameter.StorageType == StorageType.String)
                return parameter.AsString() ?? string.Empty;

            string display = parameter.AsValueString();
            if (!string.IsNullOrEmpty(display))
                return display;

            if (parameter.StorageType == StorageType.Integer)
                return parameter.AsInteger().ToString(CultureInfo.InvariantCulture);

            if (parameter.StorageType == StorageType.Double)
                return parameter.AsDouble().ToString("R", CultureInfo.InvariantCulture);

            return string.Empty;
        }

        private static double NormalizeAngle(double angle)
        {
            while (angle > Math.PI)
                angle -= 2 * Math.PI;
            while (angle < -Math.PI)
                angle += 2 * Math.PI;
            return angle;
        }

        private static BoundingBoxXYZ GetWorldBoundingBox(Element element)
        {
            BoundingBoxXYZ bounds = element.get_BoundingBox(null);
            if (bounds == null)
                return null;

            Transform transform = bounds.Transform ?? Transform.Identity;
            XYZ min = null;
            XYZ max = null;

            for (int x = 0; x <= 1; x++)
            {
                for (int y = 0; y <= 1; y++)
                {
                    for (int z = 0; z <= 1; z++)
                    {
                        XYZ local = new XYZ(
                            x == 0 ? bounds.Min.X : bounds.Max.X,
                            y == 0 ? bounds.Min.Y : bounds.Max.Y,
                            z == 0 ? bounds.Min.Z : bounds.Max.Z);

                        XYZ world = transform.OfPoint(local);

                        min = min == null
                            ? world
                            : new XYZ(
                                Math.Min(min.X, world.X),
                                Math.Min(min.Y, world.Y),
                                Math.Min(min.Z, world.Z));

                        max = max == null
                            ? world
                            : new XYZ(
                                Math.Max(max.X, world.X),
                                Math.Max(max.Y, world.Y),
                                Math.Max(max.Z, world.Z));
                    }
                }
            }

            return new BoundingBoxXYZ { Min = min, Max = max };
        }

        private static double DistanceToBox(XYZ point, BoundingBoxXYZ bounds)
        {
            double dx = Math.Max(
                Math.Max(bounds.Min.X - point.X, 0),
                point.X - bounds.Max.X);
            double dy = Math.Max(
                Math.Max(bounds.Min.Y - point.Y, 0),
                point.Y - bounds.Max.Y);
            double dz = Math.Max(
                Math.Max(bounds.Min.Z - point.Z, 0),
                point.Z - bounds.Max.Z);

            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static double BoxVolume(BoundingBoxXYZ bounds)
        {
            return Math.Abs((bounds.Max.X - bounds.Min.X) *
                            (bounds.Max.Y - bounds.Min.Y) *
                            (bounds.Max.Z - bounds.Min.Z));
        }

        private static TargetParameterInfo CreateTargetParameterInfo(Parameter parameter)
        {
            if (parameter == null)
                return null;

            try
            {
                bool isReadOnly = false;
                try
                {
                    isReadOnly = parameter.IsReadOnly;
                }
                catch (Exception)
                {
                    isReadOnly = false;
                }

                return new TargetParameterInfo
                {
                    StorageType = parameter.StorageType,
                    ParameterType = GetParameterType(parameter),
                    IsReadOnly = isReadOnly
                };
            }
            catch (Exception)
            {
                return null;
            }
        }

        private sealed class ProcessingContext
        {
            private readonly Dictionary<Document, Dictionary<int, List<FamilyInstance>>> _taskInstances =
                new Dictionary<Document, Dictionary<int, List<FamilyInstance>>>(
                    new ReferenceComparer<Document>());

            private readonly Dictionary<Document, Dictionary<int, FamilyInstance>> _sampleInstances =
                new Dictionary<Document, Dictionary<int, FamilyInstance>>(
                    new ReferenceComparer<Document>());

            private readonly Dictionary<int, Dictionary<string, TargetParameterInfo>> _symbolParameters =
                new Dictionary<int, Dictionary<string, TargetParameterInfo>>();

            private readonly List<ExistingOpening> _existingOpenings;

            public ProcessingContext(
                Document activeDoc,
                HashSet<string> processedKeys,
                List<ExistingOpening> existingOpenings)
            {
                ActiveDoc = activeDoc;
                ProcessedKeys = processedKeys;
                _existingOpenings = existingOpenings ?? new List<ExistingOpening>();
                HostCandidates = CollectHostCandidates(activeDoc);
                Levels = CollectLevels(activeDoc);
            }

            public Document ActiveDoc { get; private set; }

            public HashSet<string> ProcessedKeys { get; private set; }

            public List<HostCandidate> HostCandidates { get; private set; }

            public List<Level> Levels { get; private set; }

            public ExistingOpening FindExistingOpeningNear(
                Element host, params XYZ[] points)
            {
                if (points == null || points.Length == 0)
                    return null;

                int hostId = host == null ? 0 : host.Id.IntegerValue;

                foreach (ExistingOpening opening in _existingOpenings)
                {
                    if (opening == null || opening.Center == null)
                        continue;

                    if (hostId != 0 && opening.HostId != 0 && opening.HostId != hostId)
                        continue;

                    foreach (XYZ point in points)
                    {
                        if (point != null &&
                            opening.Center.DistanceTo(point) <= ExistingOpeningPointTolerance)
                        {
                            return opening;
                        }
                    }
                }

                return null;
            }

            public void RegisterExistingOpening(FamilyInstance opening, HostMatch match)
            {
                if (opening == null)
                    return;

                XYZ center = GetElementCenter(opening);
                if (center == null && match != null)
                    center = match.FacePoint;
                if (center == null)
                    return;

                int hostId = GetHostId(opening);
                if (hostId == 0 && match != null && match.Element != null)
                    hostId = match.Element.Id.IntegerValue;

                _existingOpenings.Add(new ExistingOpening
                {
                    ElementId = opening.Id.IntegerValue,
                    HostId = hostId,
                    Center = center
                });
            }

            public List<FamilyInstance> GetTaskInstances(Document document, FamilySymbol symbol)
            {
                if (document == null || symbol == null)
                    return new List<FamilyInstance>();

                Dictionary<int, List<FamilyInstance>> bySymbol;
                if (!_taskInstances.TryGetValue(document, out bySymbol))
                {
                    bySymbol = new Dictionary<int, List<FamilyInstance>>();
                    _taskInstances.Add(document, bySymbol);
                }

                int symbolId = symbol.Id.IntegerValue;
                List<FamilyInstance> cached;
                if (bySymbol.TryGetValue(symbolId, out cached))
                    return cached;

                // FamilyInstanceFilter — быстрый фильтр Revit: не перебираем все
                // FamilyInstance связанной модели через управляемый код.
                List<FamilyInstance> instances = new FilteredElementCollector(document)
                    .OfClass(typeof(FamilyInstance))
                    .WherePasses(new FamilyInstanceFilter(document, symbol.Id))
                    .Cast<FamilyInstance>()
                    .Where(fi => fi.Symbol != null &&
                                 fi.Symbol.Id.IntegerValue == symbolId)
                    .ToList();

                bySymbol[symbolId] = instances;
                return instances;
            }

            public TargetParameterInfo GetTargetParameterInfo(FamilySymbol symbol, string name)
            {
                if (symbol == null || string.IsNullOrWhiteSpace(name))
                    return null;

                int symbolId;
                try
                {
                    symbolId = symbol.Id.IntegerValue;
                }
                catch (Exception)
                {
                    return null;
                }

                Dictionary<string, TargetParameterInfo> map;
                if (!_symbolParameters.TryGetValue(symbolId, out map))
                {
                    map = BuildSymbolParameterMap(symbol);
                    _symbolParameters[symbolId] = map;
                }

                TargetParameterInfo info;
                return map.TryGetValue(name, out info) ? info : null;
            }

            private static List<HostCandidate> CollectHostCandidates(Document document)
            {
                var result = new List<HostCandidate>();
                if (document == null)
                    return result;

                foreach (OpeningHostType hostType in new[] { OpeningHostType.Wall, OpeningHostType.Floor })
                {
                    BuiltInCategory category = hostType == OpeningHostType.Wall
                        ? BuiltInCategory.OST_Walls
                        : BuiltInCategory.OST_Floors;

                    try
                    {
                        foreach (Element element in new FilteredElementCollector(document)
                            .OfCategory(category)
                            .WhereElementIsNotElementType())
                        {
                            BoundingBoxXYZ bounds;
                            try
                            {
                                bounds = GetWorldBoundingBox(element);
                            }
                            catch (Exception)
                            {
                                bounds = null;
                            }

                            if (bounds == null)
                                continue;

                            result.Add(new HostCandidate
                            {
                                Element = element,
                                HostType = hostType,
                                Bounds = bounds
                            });
                        }
                    }
                    catch (Exception)
                    {
                    }
                }

                return result;
            }

            private static List<Level> CollectLevels(Document document)
            {
                if (document == null)
                    return new List<Level>();

                try
                {
                    return new FilteredElementCollector(document)
                        .OfClass(typeof(Level))
                        .Cast<Level>()
                        .OrderBy(level => level.Elevation)
                        .ToList();
                }
                catch (Exception)
                {
                    return new List<Level>();
                }
            }

            private Dictionary<string, TargetParameterInfo> BuildSymbolParameterMap(FamilySymbol symbol)
            {
                var map = new Dictionary<string, TargetParameterInfo>(StringComparer.OrdinalIgnoreCase);

                try
                {
                    AddTargetParameterInfos(symbol.Parameters, map);
                }
                catch (Exception)
                {
                }

                if (symbol.Family != null)
                {
                    try
                    {
                        AddTargetParameterInfos(symbol.Family.Parameters, map);
                    }
                    catch (Exception)
                    {
                    }
                }

                FamilyInstance sample = GetSampleInstance(symbol);
                Transaction tempTransaction = null;

                try
                {
                    if (sample == null && CanCreateTemporaryInstance(symbol))
                    {
                        tempTransaction = new Transaction(
                            symbol.Document, "FSK: чтение параметров экземпляра отверстия");
                        try
                        {
                            tempTransaction.Start();
                            if (!symbol.IsActive)
                                symbol.Activate();

                            sample = TryCreateTemporaryInstance(symbol.Document, symbol);
                            if (sample == null)
                            {
                                tempTransaction.RollBack();
                                tempTransaction.Dispose();
                                tempTransaction = null;
                            }
                        }
                        catch (Exception)
                        {
                            try
                            {
                                if (tempTransaction != null &&
                                    tempTransaction.HasStarted() &&
                                    !tempTransaction.HasEnded())
                                {
                                    tempTransaction.RollBack();
                                }
                            }
                            catch (Exception)
                            {
                            }

                            if (tempTransaction != null)
                                tempTransaction.Dispose();
                            tempTransaction = null;
                            sample = null;
                        }
                    }

                    if (sample != null)
                    {
                        try
                        {
                            // Параметры экземпляра читаем все сразу с одного образца.
                            AddTargetParameterInfos(sample.Parameters, map);
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
                finally
                {
                    if (tempTransaction != null)
                    {
                        try
                        {
                            if (tempTransaction.HasStarted() && !tempTransaction.HasEnded())
                                tempTransaction.RollBack();
                        }
                        catch (Exception)
                        {
                        }

                        tempTransaction.Dispose();
                    }
                }

                return map;
            }

            private static void AddTargetParameterInfos(
                ParameterSet parameters,
                IDictionary<string, TargetParameterInfo> destination)
            {
                if (parameters == null)
                    return;

                foreach (Parameter parameter in parameters.Cast<Parameter>())
                {
                    if (parameter == null || parameter.Definition == null)
                        continue;

                    string name = parameter.Definition.Name;
                    if (string.IsNullOrWhiteSpace(name) || destination.ContainsKey(name))
                        continue;

                    TargetParameterInfo info = CreateTargetParameterInfo(parameter);
                    if (info != null)
                        destination.Add(name, info);
                }
            }

            private FamilyInstance GetSampleInstance(FamilySymbol symbol)
            {
                if (symbol == null || symbol.Document == null)
                    return null;

                Dictionary<int, FamilyInstance> bySymbol;
                if (!_sampleInstances.TryGetValue(symbol.Document, out bySymbol))
                {
                    bySymbol = new Dictionary<int, FamilyInstance>();
                    _sampleInstances.Add(symbol.Document, bySymbol);
                }

                int symbolId = symbol.Id.IntegerValue;
                if (bySymbol.ContainsKey(symbolId))
                    return bySymbol[symbolId];

                FamilyInstance sample = FindSampleInstanceFast(symbol);
                bySymbol[symbolId] = sample;
                return sample;
            }

            private static FamilyInstance FindSampleInstanceFast(FamilySymbol symbol)
            {
                if (symbol == null || symbol.Document == null)
                    return null;

                Document document = symbol.Document;

                try
                {
                    // Сначала ищем экземпляр того же типоразмера быстрым фильтром.
                    FamilyInstance sameSymbol = new FilteredElementCollector(document)
                        .OfClass(typeof(FamilyInstance))
                        .WherePasses(new FamilyInstanceFilter(document, symbol.Id))
                        .Cast<FamilyInstance>()
                        .FirstOrDefault();

                    if (sameSymbol != null)
                        return sameSymbol;

                    // Затем — любой экземпляр того же семейства (по его типоразмерам).
                    Family family = symbol.Family;
                    if (family == null)
                        return null;

                    foreach (ElementId symbolId in family.GetFamilySymbolIds())
                    {
                        if (symbolId == null)
                            continue;

                        FamilyInstance match = new FilteredElementCollector(document)
                            .OfClass(typeof(FamilyInstance))
                            .WherePasses(new FamilyInstanceFilter(document, symbolId))
                            .Cast<FamilyInstance>()
                            .FirstOrDefault();

                        if (match != null)
                            return match;
                    }
                }
                catch (Exception)
                {
                }

                return null;
            }
        }

        private sealed class PreparedTask
        {
            public PreparedTask()
            {
                StructureError = string.Empty;
                Mappings = new List<PreparedMapping>();
            }

            public string StructureError { get; set; }

            public List<PreparedMapping> Mappings { get; private set; }
        }

        private sealed class PreparedMapping
        {
            public string SourceParameter { get; set; }

            public string TargetParameter { get; set; }

            public bool IsDimensional { get; set; }

            public TargetParameterInfo Target { get; set; }
        }

        private sealed class TargetParameterInfo
        {
            public StorageType StorageType { get; set; }

            public ParameterType ParameterType { get; set; }

            public bool IsReadOnly { get; set; }
        }

        private sealed class HostCandidate
        {
            public Element Element { get; set; }

            public OpeningHostType HostType { get; set; }

            public BoundingBoxXYZ Bounds { get; set; }
        }

        private sealed class ExistingOpening
        {
            public int ElementId { get; set; }

            public int HostId { get; set; }

            public XYZ Center { get; set; }
        }

        /// <summary>
        /// Обработка отказов Revit внутри транзакции размещения отверстия:
        /// предупреждения о невозможности выреза отменяют транзакцию,
        /// ошибки также приводят к откату вместо продолжения работы.
        /// </summary>
        private sealed class OpeningFailuresPreprocessor : IFailuresPreprocessor
        {
            private static readonly HashSet<Guid> CutFailureIds = CreateCutFailureIds();
            private readonly List<string> _messages = new List<string>();

            public bool RollbackRequested { get; private set; }

            public string GetSummary()
            {
                if (_messages.Count == 0)
                    return "Revit отменил размещение отверстия из-за предупреждения.";

                return "Revit отменил размещение отверстия: " + string.Join("; ", _messages);
            }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor failuresAccessor)
            {
                IList<FailureMessageAccessor> failures = failuresAccessor.GetFailureMessages();
                if (failures == null || failures.Count == 0)
                    return FailureProcessingResult.Continue;

                bool rollback = false;

                foreach (FailureMessageAccessor failure in new List<FailureMessageAccessor>(failures))
                {
                    FailureSeverity severity = failure.GetSeverity();
                    if (severity == FailureSeverity.Warning)
                    {
                        if (IsCutFailure(failure))
                        {
                            Remember(failure);
                            rollback = true;
                        }
                        else
                        {
                            try
                            {
                                failuresAccessor.DeleteWarning(failure);
                            }
                            catch (Exception)
                            {
                            }
                        }

                        continue;
                    }

                    Remember(failure);
                    rollback = true;
                }

                if (rollback)
                {
                    RollbackRequested = true;
                    return FailureProcessingResult.ProceedWithRollBack;
                }

                return FailureProcessingResult.Continue;
            }

            private void Remember(FailureMessageAccessor failure)
            {
                string text = string.Empty;
                try
                {
                    text = failure.GetDescriptionText() ?? string.Empty;
                }
                catch (Exception)
                {
                }

                if (string.IsNullOrWhiteSpace(text))
                    text = "предупреждение Revit о невозможности выреза";

                if (!_messages.Contains(text))
                    _messages.Add(text);
            }

            private static bool IsCutFailure(FailureMessageAccessor failure)
            {
                try
                {
                    FailureDefinitionId id = failure.GetFailureDefinitionId();
                    return id != null && CutFailureIds.Contains(id.Guid);
                }
                catch (Exception)
                {
                    return false;
                }
            }

            private static HashSet<Guid> CreateCutFailureIds()
            {
                var ids = new HashSet<Guid>();

                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOut);
                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOutWarn);
                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOutError);
                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOutGen);
                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOutGenWarn);
                Add(ids, BuiltInFailures.CutFailures.CannotCutInstanceOutGenError);
                Add(ids, BuiltInFailures.CutFailures.CannotCutGeometry);
                Add(ids, BuiltInFailures.CutFailures.CannotCutGeometryWarn);
                Add(ids, BuiltInFailures.CutFailures.CantCutHostWithInstance);
                Add(ids, BuiltInFailures.CutFailures.HostCutoutForInsertionFailure);
                Add(ids, BuiltInFailures.CutFailures.InstanceNotCuttingAnything);
                Add(ids, BuiltInFailures.CutFailures.CannotCutJoinedElement);
                Add(ids, BuiltInFailures.CutFailures.CutoutNotCuttingAnything);
                Add(ids, BuiltInFailures.CutFailures.CutoutNotCuttingAnythingDeleteOpening);
                Add(ids, BuiltInFailures.CutFailures.CutExactlyHalf);

                Add(ids, BuiltInFailures.OpeningFailures.OpeningDoesnotCutHost);
                Add(ids, BuiltInFailures.OpeningFailures.OpeningDoesnotCutHostDelete);
                Add(ids, BuiltInFailures.OpeningFailures.OpeningRectDoesnotCutHost);
                Add(ids, BuiltInFailures.OpeningFailures.OpeningPartiallyCutsHost);
                Add(ids, BuiltInFailures.OpeningFailures.OpeningCutAll);
                Add(ids, BuiltInFailures.OpeningFailures.OpeningRemovesHost);
                Add(ids, BuiltInFailures.OpeningFailures.InvalidComplexCut);
                Add(ids, BuiltInFailures.OpeningFailures.HostForCutHasNoGeometry);
                Add(ids, BuiltInFailures.OpeningFailures.HostForCutHasNoGeometryWarn);

                return ids;
            }

            private static void Add(ICollection<Guid> ids, FailureDefinitionId id)
            {
                try
                {
                    if (id != null)
                        ids.Add(id.Guid);
                }
                catch (Exception)
                {
                }
            }
        }

        private sealed class ReferenceComparer<T> : IEqualityComparer<T> where T : class
        {
            public bool Equals(T x, T y)
            {
                return ReferenceEquals(x, y);
            }

            public int GetHashCode(T obj)
            {
                return obj == null ? 0 : RuntimeHelpers.GetHashCode(obj);
            }
        }

        private sealed class ParameterWrite
        {
            public string TargetName { get; set; }

            public Parameter Source { get; set; }

            public bool IsDimensional { get; set; }
        }

        private sealed class HostMatch
        {
            /// <summary>Найденная конструкция-основа.</summary>
            public Element Element { get; set; }

            /// <summary>Фактический тип основы — стена или плита.</summary>
            public OpeningHostType HostType { get; set; }

            /// <summary>Грань для face-based вставки.</summary>
            public Reference Reference { get; set; }

            public XYZ FacePoint { get; set; }

            public XYZ Direction { get; set; }

            /// <summary>Нормаль грани — нужна для ориентации face-based экземпляра.</summary>
            public XYZ Normal { get; set; }

            /// <summary>Расстояние от точки задания до точки на грани.</summary>
            public double FaceDistance { get; set; }

            /// <summary>Расстояние в плане (для лимита 100 мм).</summary>
            public double PlanDistance { get; set; }

            /// <summary>Объём габаритной рамки — для выбора самой локальной конструкции.</summary>
            public double Volume { get; set; }

            /// <summary>Точка попала внутрь конструкции, а не просто рядом.</summary>
            public bool IsContained { get; set; }
        }

        private sealed class FaceProjection
        {
            public Reference Reference { get; set; }

            public XYZ Point { get; set; }

            public XYZ Direction { get; set; }

            /// <summary>Нормаль плоской грани (null для непараметризованной грани).</summary>
            public XYZ Normal { get; set; }

            public double Distance { get; set; }
        }
    }
}

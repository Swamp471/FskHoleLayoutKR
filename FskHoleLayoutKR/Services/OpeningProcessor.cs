using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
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

        // Порядок важен: более специфичные маркеры раньше коротких подстрок (АПТ перед ПТ, ОВ-* перед ОВ).
        private static readonly string[] SectionMarkers =
        {
            "АУПТ", "АПТ", "ВНС", "ВК", "ВУ", "ОВ-В", "ОВ-О", "ОВиК", "ОВ", "ПТ"
        };

        /// <summary>
        /// Выполняет обработку всех заданий и возвращает журнал.
        /// </summary>
        public static List<ProcessingLogEntry> Process(Document activeDoc, ProcessingSettings settings)
        {
            if (activeDoc == null)
                throw new ArgumentNullException("activeDoc");

            var entries = new List<ProcessingLogEntry>();

            if (settings == null || settings.Tasks == null)
                return entries;

            if (activeDoc.IsReadOnly)
            {
                throw new InvalidOperationException(
                    "Активная модель открыта только для чтения. Откройте её для редактирования.");
            }

            HashSet<string> processedKeys = CollectProcessedKeys(activeDoc);

            string linkSection = settings.SelectedLinkedModel == null
                ? string.Empty
                : settings.SelectedLinkedModel.Section;

            foreach (TransferTaskSettings task in settings.Tasks)
            {
                if (task == null || task.TaskSymbol == null || task.TaskSymbol.Symbol == null)
                {
                    entries.Add(new ProcessingLogEntry
                    {
                        Section = linkSection,
                        Status = ProcessingStatus.InvalidParameters,
                        Reason = "Не выбрано семейство задания ОВиВК.",
                        TestReason = "В настройках задания не выбрано семейство задания ОВиВК."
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
                        Section = linkSection,
                        OpeningType = task.TaskSymbol.DisplayName,
                        Status = ProcessingStatus.InvalidParameters,
                        Reason = "Не удалось получить документ связанной модели с заданием.",
                        TestReason = "Не удалось получить Document связанной модели для выбранного семейства задания."
                    });
                    continue;
                }

                RevitLinkInstance linkInstance = FindLinkInstance(
                    activeDoc, settings.SelectedLinkedModel, taskDocument);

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
                        Section = linkSection,
                        OpeningType = task.TaskSymbol.DisplayName,
                        Status = ProcessingStatus.PlacementFailed,
                        Reason = transformError,
                        TestReason = transformError + string.Format(
                            CultureInfo.CurrentCulture,
                            " Связь: «{0}».",
                            settings.SelectedLinkedModel == null
                                ? "не выбрана"
                                : settings.SelectedLinkedModel.Name)
                    });
                    continue;
                }

                string sourceModelName = GetSourceModelName(
                    taskDocument, settings.SelectedLinkedModel, task);
                string section = GetSection(
                    settings.SelectedLinkedModel, taskDocument, sourceModelName);

                ProcessTaskSymbol(
                    activeDoc,
                    taskDocument,
                    task,
                    transform,
                    sourceModelName,
                    section,
                    settings.SearchRadiusMm,
                    processedKeys,
                    entries);
            }

            return entries;
        }

        private static void ProcessTaskSymbol(
            Document activeDoc,
            Document taskDocument,
            TransferTaskSettings task,
            Transform transform,
            string sourceModelName,
            string section,
            double searchRadiusMm,
            HashSet<string> processedKeys,
            List<ProcessingLogEntry> entries)
        {
            FamilySymbol taskSymbol = task.TaskSymbol.Symbol;

            List<FamilyInstance> instances;
            try
            {
                instances = new FilteredElementCollector(taskDocument)
                    .OfClass(typeof(FamilyInstance))
                    .Cast<FamilyInstance>()
                    .Where(fi => fi.Symbol != null &&
                                 fi.Symbol.Id.IntegerValue == taskSymbol.Id.IntegerValue)
                    .ToList();
            }
            catch (Exception ex)
            {
                entries.Add(new ProcessingLogEntry
                {
                    Section = section,
                    OpeningType = task.TaskSymbol.DisplayName,
                    Status = ProcessingStatus.InvalidParameters,
                    Reason = "Не удалось прочитать экземпляры задания: " + ex.Message,
                    TestReason = "Не удалось прочитать экземпляры задания: " + ex
                });
                return;
            }

            foreach (FamilyInstance taskInstance in instances)
            {
                var entry = new ProcessingLogEntry
                {
                    TaskElementId = taskInstance.Id.IntegerValue.ToString(CultureInfo.InvariantCulture),
                    Identifier = taskInstance.UniqueId ?? string.Empty,
                    Section = section,
                    OpeningType = GetTaskTypeName(taskInstance),
                    OpeningElementId = string.Empty,
                    Status = ProcessingStatus.Success,
                    Reason = string.Empty
                };

                try
                {
                    ProcessInstance(
                        activeDoc,
                        taskInstance,
                        task,
                        transform,
                        sourceModelName,
                        section,
                        searchRadiusMm * FeetPerMm,
                        processedKeys,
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
            Document activeDoc,
            FamilyInstance taskInstance,
            TransferTaskSettings task,
            Transform transform,
            string sourceModelName,
            string section,
            double searchRadiusFeet,
            HashSet<string> processedKeys,
            ProcessingLogEntry entry)
        {
            var notes = new List<string>();
            var diagnostics = new List<string>();

            diagnostics.Add(string.Format(
                CultureInfo.CurrentCulture,
                "Задание: Id {0}; UniqueId «{1}»; тип «{2}».",
                taskInstance.Id.IntegerValue,
                taskInstance.UniqueId,
                GetTaskTypeName(taskInstance)));
            diagnostics.Add(string.Format(
                CultureInfo.CurrentCulture,
                "Связь: «{0}»; раздел: «{1}»; радиус поиска: {2:0} мм.",
                sourceModelName,
                section,
                searchRadiusFeet / FeetPerMm));
            diagnostics.Add("Трансформация связи: " + DescribeTransform(transform));

            try
            {
                ProcessInstanceCore(
                    activeDoc, taskInstance, task, transform, sourceModelName,
                    section, searchRadiusFeet, processedKeys, entry, notes, diagnostics);
            }
            catch (Exception ex)
            {
                diagnostics.Add("Исключение: " + ex);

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
                {
                    if (!string.IsNullOrWhiteSpace(entry.Reason))
                        diagnostics.Add("Итог: " + entry.Reason);

                    if (notes.Count > 0)
                        diagnostics.Add("Примечания: " + string.Join("; ", notes));

                    entry.TestReason = string.Join(" | ", diagnostics);
                }
            }
        }

        private static void ProcessInstanceCore(
            Document activeDoc,
            FamilyInstance taskInstance,
            TransferTaskSettings task,
            Transform transform,
            string sourceModelName,
            string section,
            double searchRadiusFeet,
            HashSet<string> processedKeys,
            ProcessingLogEntry entry,
            List<string> notes,
            List<string> diagnostics)
        {
            string uniqueId = taskInstance.UniqueId ?? string.Empty;
            string key = MakeKey(sourceModelName, uniqueId);

            // Повторный запуск: отверстие с этим заданием уже создано.
            if (!string.IsNullOrEmpty(uniqueId) && processedKeys.Contains(key))
            {
                entry.Status = ProcessingStatus.AlreadyProcessed;
                entry.Reason = "Отверстие для этого задания уже создано ранее.";
                diagnostics.Add(
                    "Проверка повторного запуска: ключ «" + sourceModelName +
                    " / " + uniqueId + "» уже найден среди созданных отверстий.");
                return;
            }

            string hostError;
            OpeningHostType hostType = ResolveHostType(taskInstance, out hostError);
            if (hostType == OpeningHostType.Undefined)
            {
                entry.Status = ProcessingStatus.UndefinedHostType;
                entry.Reason = hostError;
                diagnostics.Add("Определение типа конструкции: " + hostError);
                return;
            }

            diagnostics.Add("Тип конструкции: " + hostType + ".");

            XYZ point;
            double rotation;
            if (!TryGetTaskPoint(taskInstance, transform, out point, out rotation))
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = "Не удалось определить точку вставки семейства задания.";
                diagnostics.Add(
                    "Определение точки вставки: у экземпляра задания нет LocationPoint " +
                    "и не удалось получить габаритную рамку.");
                return;
            }

            diagnostics.Add(
                "Точка в активной модели: " + DescribePoint(point) +
                string.Format(CultureInfo.CurrentCulture, "; поворот {0:0.0}°.", rotation * 180.0 / Math.PI));

            List<ParameterWrite> writes;
            string mappingError;
            if (!TryBuildWriteOperations(taskInstance, task, notes, out writes, out mappingError))
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = mappingError;
                diagnostics.Add("Проверка сопоставлений: " + mappingError);
                return;
            }

            FamilySymbol openingSymbol = task.OpeningSymbol == null
                ? null
                : task.OpeningSymbol.Symbol;

            if (openingSymbol == null)
            {
                entry.Status = ProcessingStatus.InvalidParameters;
                entry.Reason = "Не выбрано семейство отверстия КР.";
                diagnostics.Add("Семейство отверстия КР не выбрано или не загружено.");
                return;
            }

            string matchError;
            string hostDetails;
            HostMatch match = FindHost(activeDoc, point, hostType, searchRadiusFeet, out matchError, out hostDetails);
            if (match == null)
            {
                entry.Status = ProcessingStatus.HostNotFound;
                entry.Reason = matchError;
                diagnostics.Add("Поиск основы: " + matchError);
                if (!string.IsNullOrWhiteSpace(hostDetails))
                {
                    diagnostics.Add("Диагностика поиска: " + hostDetails);
                    notes.Add(hostDetails);
                }
                return;
            }

            diagnostics.Add(string.Format(
                CultureInfo.CurrentCulture,
                "Найдена основа: {0}; Id {1}; расстояние до грани {2:0.0} мм; в плане {3:0.0} мм.",
                hostType,
                match.Element.Id.IntegerValue,
                match.FaceDistance / FeetPerMm,
                match.PlanDistance / FeetPerMm));

            Level level = ResolveLevel(activeDoc, match.Element, point);
            diagnostics.Add(string.Format(
                "Уровень основы: «{0}».",
                level == null ? "не определён" : level.Name));

            FamilyInstance opening = null;

            Transaction transaction = null;
            try
            {
                transaction = new Transaction(activeDoc, "Расстановка отверстия КР");
                transaction.Start();

                if (!openingSymbol.IsActive)
                {
                    openingSymbol.Activate();
                    activeDoc.Regenerate();
                }

                opening = CreateOpeningInstance(
                    activeDoc, openingSymbol, match, point, level, rotation);
                if (opening == null)
                    throw new InvalidOperationException(
                        "Не удалось создать экземпляр выбранного семейства отверстия КР.");

                diagnostics.Add(string.Format(
                    "Создан экземпляр отверстия: Id {0}; семейство «{1}».",
                    opening.Id.IntegerValue,
                    openingSymbol.Name));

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
                if (!IsWorkPlaneBased(openingSymbol))
                    ApplyRotation(activeDoc, opening, point, rotation);
                activeDoc.Regenerate();
                transaction.Commit();

                if (!string.IsNullOrEmpty(uniqueId))
                    processedKeys.Add(key);

                entry.Status = ProcessingStatus.Success;
                entry.OpeningElementId = opening.Id.IntegerValue.ToString(CultureInfo.InvariantCulture);
            }
            catch (Exception ex)
            {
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

                entry.Status = ProcessingStatus.PlacementFailed;
                entry.Reason = "Не удалось разместить отверстие: " + ex.Message;
                entry.OpeningElementId = string.Empty;
                diagnostics.Add("Исключение при создании/заполнении отверстия: " + ex);
            }
            finally
            {
                if (transaction != null)
                    transaction.Dispose();
            }
        }

        private static OpeningHostType ResolveHostType(
            FamilyInstance taskInstance,
            out string error)
        {
            error = string.Empty;

            string typeName = taskInstance.Symbol == null
                ? string.Empty
                : (taskInstance.Symbol.Name ?? string.Empty);

            bool nameSaysFloor = Contains(typeName, "в плите");
            bool nameSaysWall = Contains(typeName, "в стене");

            bool floorParameter = IsYes(taskInstance, "В плите", "плит");
            bool wallParameter = IsYes(taskInstance, "В стене", "стен");

            bool floor = nameSaysFloor && floorParameter;
            bool wall = nameSaysWall && wallParameter;

            if (floor && !wall)
                return OpeningHostType.Floor;

            if (wall && !floor)
                return OpeningHostType.Wall;

            var reason = new List<string>();
            if (!nameSaysFloor && !nameSaysWall)
                reason.Add("в наименовании типоразмера нет подстроки «в плите» или «в стене»");
            if (nameSaysFloor && !floorParameter)
                reason.Add("параметр «В плите» не равен «Да»");
            if (nameSaysWall && !wallParameter)
                reason.Add("параметр «В стене» не равен «Да»");

            error = "Не удалось определить тип конструкции: " +
                    (reason.Count == 0 ? "противоречивые параметры" : string.Join("; ", reason)) + ".";
            return OpeningHostType.Undefined;
        }

        private static string GetTaskTypeName(FamilyInstance taskInstance)
        {
            string symbolName = taskInstance.Symbol == null
                ? string.Empty
                : (taskInstance.Symbol.Name ?? string.Empty);

            if (Contains(symbolName, "в плите"))
                return "Отверстие в плите";
            if (Contains(symbolName, "в стене"))
                return "Отверстие в стене";

            return string.IsNullOrEmpty(symbolName) ? "Отверстие" : symbolName;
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

        private static bool TryBuildWriteOperations(
            FamilyInstance taskInstance,
            TransferTaskSettings task,
            List<string> notes,
            out List<ParameterWrite> writes,
            out string error)
        {
            writes = new List<ParameterWrite>();
            error = string.Empty;

            if (task.OpeningSymbol == null || task.OpeningSymbol.Symbol == null)
            {
                error = "Не выбрано семейство отверстия КР.";
                return false;
            }

            // Те же правила, что в окнах: габаритные строки обязательны,
            // пустые дополнительные строки допустимы.
            if (!MappingValidation.ValidateStructure(task.Mappings, out error))
                return false;

            foreach (ParameterMappingRow mapping in task.Mappings)
            {
                if (MappingValidation.IsEmpty(mapping))
                    continue;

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

                Parameter targetPrototype = FindParameterOnSymbol(
                    task.OpeningSymbol.Symbol, mapping.TargetParameter);

                if (targetPrototype == null)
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

                if (targetPrototype.IsReadOnly)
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
                ParameterType targetType = GetParameterType(targetPrototype);

                if (sourceType != ParameterType.Invalid &&
                    targetType != ParameterType.Invalid &&
                    !ParameterCompatibility.IsCompatible(sourceType, targetType))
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

                if (!CanWriteStorage(source, targetPrototype))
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
            if (IsWorkPlaneBased(symbol) && match.Reference != null)
            {
                // Направление задания лежит в плане; для наклонной/вертикальной грани
                // проецируем его на плоскость грани, чтобы отверстие осталось в основе.
                XYZ direction = GetFaceDirection(match, rotation);
                return document.Create.NewFamilyInstance(
                    match.Reference, match.FacePoint, direction, symbol);
            }

            // Для host-based семейства точка вставки должна лежать в основе: если точка
            // задания смещена по высоте (например, ось трубы над плитой), берём проекцию
            // на грань, иначе экземпляр окажется вне конструкции.
            XYZ insertionPoint = point;
            BoundingBoxXYZ hostBounds = GetWorldBoundingBox(match.Element);
            if (hostBounds != null && !IsInsideBox(hostBounds, point, HostContainmentTolerance))
                insertionPoint = match.FacePoint;

            return document.Create.NewFamilyInstance(
                insertionPoint, symbol, match.Element, level, StructuralType.NonStructural);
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

        private static HostMatch BuildWallMatch(Element element, XYZ point, double searchRadiusFeet)
        {
            var wall = element as Wall;
            if (wall == null)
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
                BoundingBoxXYZ box = GetWorldBoundingBox(element);
                if (box == null)
                    return null;

                axisDistance = DistanceToBox(point, box);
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

            BoundingBoxXYZ bounds = GetWorldBoundingBox(element);

            // Высота: точка должна попадать в пределы стены по Z.
            bool insideHeight = bounds == null ||
                (point.Z >= bounds.Min.Z - HostContainmentTolerance &&
                 point.Z <= bounds.Max.Z + HostContainmentTolerance);

            bool insideThickness =
                axisDistance <= halfWidth + HostContainmentTolerance;

            return new HostMatch
            {
                Element = element,
                Reference = projection.Reference,
                FacePoint = projection.Point,
                Direction = projection.Direction,
                Normal = projection.Normal,
                FaceDistance = projection.Distance,
                PlanDistance = Math.Max(0, axisDistance - halfWidth),
                Volume = bounds == null ? 0 : BoxVolume(bounds),
                IsContained = insideThickness && insideHeight
            };
        }

        private static HostMatch BuildFloorMatch(
            Element element,
            XYZ point,
            double searchRadiusFeet)
        {
            BoundingBoxXYZ bounds = GetWorldBoundingBox(element);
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
            // превышать лимит поиска (ТЗ, п. 5 — предварительное ограничение 500 мм).
            double verticalDistance = Math.Abs(point.Z - projection.Point.Z);
            if (verticalDistance > searchRadiusFeet)
                return null;

            return new HostMatch
            {
                Element = element,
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
            Document document,
            XYZ point,
            OpeningHostType hostType,
            double searchRadiusFeet,
            out string reason,
            out string details)
        {
            reason = string.Empty;
            details = string.Empty;

            BuiltInCategory category = hostType == OpeningHostType.Floor
                ? BuiltInCategory.OST_Floors
                : BuiltInCategory.OST_Walls;

            // Быстрый отсев средствами Revit: в выборку попадают только элементы,
            // габаритная рамка которых пересекает куб «радиус поиска» вокруг точки задания.
            // Для плит куб тоже ограничивает высоту: плита дальше 500 мм по Z не рассматривается.
            double margin = searchRadiusFeet + HostContainmentTolerance;
            var outline = new Outline(
                new XYZ(point.X - margin, point.Y - margin, point.Z - margin),
                new XYZ(point.X + margin, point.Y + margin, point.Z + margin));

            var contained = new List<HostMatch>();
            var nearby = new List<HostMatch>();
            bool anyElement = false;

            FilteredElementCollector collector = new FilteredElementCollector(document)
                .OfCategory(category)
                .WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(outline));

            foreach (Element element in collector)
            {
                anyElement = true;

                HostMatch match = hostType == OpeningHostType.Wall
                    ? BuildWallMatch(element, point, searchRadiusFeet)
                    : BuildFloorMatch(element, point, searchRadiusFeet);

                if (match == null)
                    continue;

                // Для стены проекция точки на грань не должна «уезжать» дальше лимита поиска.
                // У плиты ограничение по Z уже проверено при построении совпадения.
                if (hostType == OpeningHostType.Wall && match.FaceDistance > searchRadiusFeet)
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
                    .ThenBy(candidate => candidate.Volume)
                    .First();
            }
            else if (nearby.Count > 0)
            {
                best = nearby
                    .OrderBy(candidate => candidate.PlanDistance)
                    .ThenBy(candidate => candidate.FaceDistance)
                    .First();
            }

            if (best != null)
                return best;

            string hostName = hostType == OpeningHostType.Floor ? "плита перекрытия" : "стена";
            reason = anyElement
                ? string.Format(
                    CultureInfo.CurrentCulture,
                    "Точка задания не попадает на грань конструкции «{0}» в радиусе {1:0} мм.",
                    hostName,
                    searchRadiusFeet / FeetPerMm)
                : string.Format(
                    CultureInfo.CurrentCulture,
                    "В радиусе {0:0} мм не найдена конструкция «{1}».",
                    searchRadiusFeet / FeetPerMm,
                    hostName);

            details = BuildHostNotFoundDetails(document, hostType, point);
            return null;
        }

        /// <summary>
        /// Диагностика для отчёта: координаты точки задания в активной модели
        /// и фактическое расстояние до ближайшей конструкции нужной категории.
        /// Помогает отличить ограничение радиуса 500 мм от ошибки координат/связи.
        /// </summary>
        private static string BuildHostNotFoundDetails(
            Document document,
            OpeningHostType hostType,
            XYZ point)
        {
            string hostName = hostType == OpeningHostType.Floor ? "плита" : "стена";
            BuiltInCategory category = hostType == OpeningHostType.Floor
                ? BuiltInCategory.OST_Floors
                : BuiltInCategory.OST_Walls;

            string pointText = string.Format(
                CultureInfo.CurrentCulture,
                "Точка задания в активной модели: X={0:0} мм, Y={1:0} мм, Z={2:0} мм.",
                point.X / FeetPerMm,
                point.Y / FeetPerMm,
                point.Z / FeetPerMm);

            double[] marginsMm = { 1000, 5000, 10000, 25000, 50000, 100000 };
            foreach (double marginMm in marginsMm)
            {
                double margin = marginMm * FeetPerMm;
                var outline = new Outline(
                    new XYZ(point.X - margin, point.Y - margin, point.Z - margin),
                    new XYZ(point.X + margin, point.Y + margin, point.Z + margin));

                Element nearest = null;
                double nearestDistance = double.MaxValue;

                try
                {
                    FilteredElementCollector collector = new FilteredElementCollector(document)
                        .OfCategory(category)
                        .WhereElementIsNotElementType()
                        .WherePasses(new BoundingBoxIntersectsFilter(outline));

                    foreach (Element element in collector)
                    {
                        BoundingBoxXYZ bounds = GetWorldBoundingBox(element);
                        if (bounds == null)
                            continue;

                        double distance = DistanceToBox(point, bounds);
                        if (distance < nearestDistance)
                        {
                            nearestDistance = distance;
                            nearest = element;
                        }
                    }
                }
                catch (Exception)
                {
                    return pointText;
                }

                if (nearest != null)
                {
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
            }

            return pointText + " " + string.Format(
                CultureInfo.CurrentCulture,
                "Конструкций «{0}» в радиусе 100 м от точки не найдено.",
                hostName);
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

        private static Level ResolveLevel(Document document, Element host, XYZ point)
        {
            if (host != null && host.LevelId != ElementId.InvalidElementId)
            {
                var hostLevel = document.GetElement(host.LevelId) as Level;
                if (hostLevel != null)
                    return hostLevel;
            }

            List<Level> levels = new FilteredElementCollector(document)
                .OfClass(typeof(Level))
                .Cast<Level>()
                .OrderBy(level => level.Elevation)
                .ToList();

            if (levels.Count == 0)
                return null;

            return levels
                .OrderBy(level => Math.Abs(level.Elevation - point.Z))
                .First();
        }

        private static HashSet<string> CollectProcessedKeys(Document document)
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
                    keys.Add(MakeKey(sourceValue, uniqueIdValue));
            }

            return keys;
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

                foreach (string marker in SectionMarkers)
                {
                    if (candidate.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                        return marker;
                }
            }

            return string.Empty;
        }

        private static string MakeKey(string sourceModelName, string uniqueId)
        {
            return (sourceModelName ?? string.Empty).Trim() +
                   "\u0001" +
                   (uniqueId ?? string.Empty).Trim();
        }

        private static bool IsYes(FamilyInstance instance, string exactName, string keyword)
        {
            Parameter parameter = FindParameter(instance, exactName);
            if (parameter == null)
                parameter = FindParameterByKeyword(instance, keyword);

            return parameter != null && IsTruthy(parameter);
        }

        private static bool IsTruthy(Parameter parameter)
        {
            if (parameter == null)
                return false;

            switch (parameter.StorageType)
            {
                case StorageType.Integer:
                    return parameter.AsInteger() != 0;

                case StorageType.Double:
                    return Math.Abs(parameter.AsDouble()) > 1e-9;

                case StorageType.String:
                    string text = parameter.AsString();
                    return string.Equals(text, "Да", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(text, "Yes", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(text, "True", StringComparison.OrdinalIgnoreCase) ||
                           text == "1";

                default:
                    return false;
            }
        }

        private static Parameter FindParameterByKeyword(Element element, string keyword)
        {
            if (element == null || string.IsNullOrEmpty(keyword))
                return null;

            foreach (Parameter parameter in element.Parameters)
            {
                if (parameter.Definition == null)
                    continue;

                string name = parameter.Definition.Name;
                if (!string.IsNullOrEmpty(name) &&
                    name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return parameter;
                }
            }

            return null;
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

        private static Parameter FindParameterOnSymbol(FamilySymbol symbol, string name)
        {
            if (symbol == null)
                return null;

            Parameter parameter = FindParameterInCollection(symbol.Parameters, name);
            if (parameter != null)
                return parameter;

            if (symbol.Family != null)
            {
                parameter = FindParameterInCollection(symbol.Family.Parameters, name);
                if (parameter != null)
                    return parameter;
            }

            // Параметры экземпляра: берём с размещённого образца или временного экземпляра.
            return FindParameterOnSampleInstance(symbol, name);
        }

        private static Parameter FindParameterOnSampleInstance(FamilySymbol symbol, string name)
        {
            if (symbol == null || symbol.Document == null)
                return null;

            FamilyInstance sample = FindSampleInstance(symbol);
            Transaction tempTx = null;

            if (sample == null && CanCreateTemporaryInstance(symbol))
            {
                tempTx = new Transaction(symbol.Document, "FSK: чтение параметров экземпляра отверстия");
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
                if (sample == null)
                    return null;

                Parameter parameter = sample.LookupParameter(name);
                if (parameter != null)
                    return parameter;

                return FindParameterInCollection(sample.Parameters, name);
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

        private static bool CanWriteStorage(Parameter source, Parameter target)
        {
            if (source == null || target == null)
                return false;

            switch (target.StorageType)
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

        private static bool Contains(string text, string value)
        {
            return !string.IsNullOrEmpty(text) &&
                   text.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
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

            /// <summary>Грань для face-based вставки.</summary>
            public Reference Reference { get; set; }

            public XYZ FacePoint { get; set; }

            public XYZ Direction { get; set; }

            /// <summary>Нормаль грани — нужна для ориентации face-based экземпляра.</summary>
            public XYZ Normal { get; set; }

            /// <summary>Расстояние от точки задания до точки на грани.</summary>
            public double FaceDistance { get; set; }

            /// <summary>Расстояние в плане (для лимита 500 мм).</summary>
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

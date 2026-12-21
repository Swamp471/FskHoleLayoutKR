using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using FskHoleLayoutKR.Models;
using FskHoleLayoutKR.Services;
using FskHoleLayoutKR.Views;

namespace FskHoleLayoutKR.Commands
{
    /// <summary>
    /// Главная команда плагина: настройка пар семейств, маппинг и обработка заданий.
    /// </summary>
    [Transaction(TransactionMode.Manual)]
    [Regeneration(RegenerationOption.Manual)]
    public class PlaceOpeningsCommand : IExternalCommand
    {
        // Немодальное окно журнала должно оставаться доступным после завершения команды.
        private static ResultsWindow _resultsWindow;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            UIDocument uidoc = commandData.Application.ActiveUIDocument;
            if (uidoc == null || uidoc.Document == null)
            {
                message = "Откройте проект Revit КЖ перед запуском плагина.";
                return Result.Failed;
            }

            Document doc = uidoc.Document;

            List<LinkedModelInfo> linkedModels = RevitModelExplorer.GetLinkedModels(doc);
            List<FamilyOption> taskSymbols = RevitModelExplorer.GetTaskSymbols(doc, linkedModels);
            List<FamilyOption> openingSymbols = RevitModelExplorer.GetOpeningSymbols(doc);

            var window = new MainWindow(linkedModels, taskSymbols, openingSymbols, doc.Title);
            var helper = new WindowInteropHelper(window)
            {
                Owner = commandData.Application.MainWindowHandle
            };

            if (window.ShowDialog() != true)
                return Result.Succeeded;

            ProcessingSettings settings;
            if (!window.TryGetSettings(out settings) || settings.Tasks == null)
            {
                message = "Не удалось прочитать настройки плагина.";
                return Result.Failed;
            }

            // Этап 2: обработка заданий в активной модели КР.
            List<ProcessingLogEntry> log;

            try
            {
                Mouse.OverrideCursor = Cursors.Wait;
                log = OpeningProcessor.Process(doc, settings);
            }
            catch (Exception ex)
            {
                message = "Не удалось выполнить обработку заданий:\n" + ex.Message;
                return Result.Failed;
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            if (log.Count == 0)
            {
                TaskDialog.Show("Расстановка отверстий",
                    "В выбранной связанной модели не найдено экземпляров выбранных типов заданий.");
                return Result.Succeeded;
            }

            string linkedModelName = settings.SelectedLinkedModel == null
                ? null
                : settings.SelectedLinkedModel.Name;
            var resultsWindow = new ResultsWindow(log, doc.Title, linkedModelName);
            var resultsHelper = new WindowInteropHelper(resultsWindow)
            {
                Owner = commandData.Application.MainWindowHandle
            };

            // Журнал открывается немодально: Revit остаётся доступным для работы.
            _resultsWindow = resultsWindow;
            resultsWindow.Show();

            return Result.Succeeded;
        }
    }
}

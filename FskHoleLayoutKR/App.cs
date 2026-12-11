using Autodesk.Revit.UI;

namespace FskHoleLayoutKR
{
    /// <summary>
    /// Точка входа аддина: создаёт вкладку и кнопку на ленте Revit.
    /// </summary>
    public class App : IExternalApplication
    {
        public const string TabName = "КЖ";
        public const string PanelName = "Отверстия";

        private const string CommandClassName = "FskHoleLayoutKR.Commands.PlaceOpeningsCommand";
        private const string ButtonName = "PlaceOpeningsButton";
        private const string ButtonText = "Отверстия\nиз ОВиВК";

        public Result OnStartup(UIControlledApplication application)
        {
            // Вкладка может уже существовать (например, после перезапуска Revit
            // или если её создал другой аддин) — CreateRibbonTab в этом случае
            // выбрасывает ArgumentException.
            try
            {
                application.CreateRibbonTab(TabName);
            }
            catch (System.ArgumentException)
            {
                // Вкладка уже есть, используем её.
            }

            RibbonPanel panel = GetOrCreatePanel(application);

            // После перезагрузки аддина в той же сессии Revit панель уже существует,
            // и повторное добавление кнопки привело бы к дубликату.
            foreach (RibbonItem item in panel.GetItems())
            {
                if (string.Equals(item.Name, ButtonName, System.StringComparison.Ordinal))
                    return Result.Succeeded;
            }

            var buttonData = new PushButtonData(
                ButtonName,
                ButtonText,
                typeof(App).Assembly.Location,
                CommandClassName)
            {
                ToolTip = "Расстановка отверстий КЖ по заданиям из связанных моделей ИОС",
                LongDescription = "Позволяет выбрать модель ИОС, семейства задания и отверстия, настроить сопоставление параметров и выполнить обработку."
            };

            panel.AddItem(buttonData);
            return Result.Succeeded;
        }

        public Result OnShutdown(UIControlledApplication application)
        {
            return Result.Succeeded;
        }

        /// <summary>
        /// Возвращает существующую панель вкладки «КЖ» или создаёт её.
        /// </summary>
        private static RibbonPanel GetOrCreatePanel(UIControlledApplication application)
        {
            foreach (RibbonPanel panel in application.GetRibbonPanels(TabName))
            {
                if (string.Equals(panel.Name, PanelName, System.StringComparison.Ordinal))
                    return panel;
            }

            return application.CreateRibbonPanel(TabName, PanelName);
        }
    }
}

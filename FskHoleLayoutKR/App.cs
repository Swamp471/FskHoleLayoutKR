using System;
using Autodesk.Revit.UI;

namespace FskHoleLayoutKR
{
    /// <summary>
    /// Точка входа аддина: создаёт вкладку и кнопку на ленте Revit.
    /// </summary>
    public class App : IExternalApplication
    {
        public const string TabName = "1ДСК";
        public const string PanelName = "Отверстия";

        private const string CommandClassName = "FskHoleLayoutKR.Commands.PlaceOpeningsCommand";
        private const string ButtonName = "PlaceOpeningsButton";
        private const string ButtonText = "Расстановка\nотверстий";

        public Result OnStartup(UIControlledApplication application)
        {
            CreateTab(application);

            RibbonPanel panel = GetOrCreatePanel(application);
            if (panel == null)
                return Result.Succeeded;

            // После перезагрузки аддина в той же сессии Revit панель уже
            // существует, и повторное добавление кнопки привело бы к дубликату.
            if (HasButton(panel))
                return Result.Succeeded;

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
        /// Создаёт вкладку, если её ещё нет. Повторный вызов в той же сессии
        /// Revit (перезагрузка аддина через Add-In Manager) не должен падать.
        /// </summary>
        private static void CreateTab(UIControlledApplication application)
        {
            try
            {
                application.CreateRibbonTab(TabName);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // Вкладка уже существует — используем её.
            }
        }

        /// <summary>
        /// Возвращает существующую панель вкладки «1ДСК» или создаёт её.
        /// </summary>
        private static RibbonPanel GetOrCreatePanel(UIControlledApplication application)
        {
            RibbonPanel existing = FindPanel(application, TabName, PanelName);
            if (existing != null)
                return existing;

            try
            {
                return application.CreateRibbonPanel(TabName, PanelName);
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException)
            {
                // Панель с таким именем уже есть, но GetRibbonPanels её не
                // вернул (так бывает после перезагрузки аддина). Создаём
                // панель с другим именем, чтобы не ронять запуск плагина.
                try
                {
                    return application.CreateRibbonPanel(TabName, PanelName + " (КР)");
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException)
                {
                    return null;
                }
            }
        }

        private static RibbonPanel FindPanel(UIControlledApplication application, string tabName, string panelName)
        {
            try
            {
                foreach (RibbonPanel panel in application.GetRibbonPanels(tabName))
                {
                    if (string.Equals(panel.Name, panelName, StringComparison.Ordinal))
                        return panel;
                }
            }
            catch (Exception)
            {
                // Вкладка могла быть недоступна — ниже попробуем создать панель.
            }

            return null;
        }

        private static bool HasButton(RibbonPanel panel)
        {
            foreach (RibbonItem item in panel.GetItems())
            {
                if (string.Equals(item.Name, ButtonName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }
    }
}

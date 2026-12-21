using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace FskHoleLayoutKR.Views
{
    /// <summary>
    /// Белая шапка окна в стиле dskPlacementOfLintels:
    /// логотип, название, модель и кнопки управления окном.
    /// </summary>
    public partial class TitleBar : UserControl
    {
        private const string InfoUrl = "https://wiki.fsk.ru/pages/viewpage.action?pageId=398730930";
        private const string QuestionUrl =
            "https://sd.fsk.ru/portal/navigator-fields.html?service=slmService$28243108" +
            "&category=serviceCateg$24688306&route=serviceCall$pluginProblem";

        private const int WmGetMinMaxInfo = 0x0024;
        private const uint MonitorDefaultToNearest = 2;

        private Window _window;
        private HwndSource _hwndSource;
        private SizeToContent _sizeToContentBeforeMaximize;
        private bool _sizeToContentPending;

        public TitleBar()
        {
            InitializeComponent();
            Loaded += TitleBar_Loaded;
            Unloaded += TitleBar_Unloaded;
        }

        public static readonly DependencyProperty TitleTextProperty = DependencyProperty.Register(
            "TitleText",
            typeof(string),
            typeof(TitleBar),
            new PropertyMetadata("Расстановка отверстий"));

        public static readonly DependencyProperty ModelNameProperty = DependencyProperty.Register(
            "ModelName",
            typeof(string),
            typeof(TitleBar),
            new PropertyMetadata("—"));

        public string TitleText
        {
            get { return (string)GetValue(TitleTextProperty); }
            set { SetValue(TitleTextProperty, value); }
        }

        public string ModelName
        {
            get { return (string)GetValue(ModelNameProperty); }
            set { SetValue(ModelNameProperty, value); }
        }

        private void TitleBar_Loaded(object sender, RoutedEventArgs e)
        {
            _window = Window.GetWindow(this);
            if (_window == null)
                return;

            _window.StateChanged += Window_StateChanged;

            WindowInteropHelper helper = new WindowInteropHelper(_window);
            _hwndSource = HwndSource.FromHwnd(helper.Handle);
            if (_hwndSource != null)
                _hwndSource.AddHook(WndProc);
        }

        private void TitleBar_Unloaded(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                _window.StateChanged -= Window_StateChanged;

            if (_hwndSource != null)
            {
                _hwndSource.RemoveHook(WndProc);
                _hwndSource = null;
            }
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            if (_window == null || _window.WindowState != WindowState.Normal || !_sizeToContentPending)
                return;

            // Восстанавливаем SizeToContent после возврата из развёрнутого состояния.
            _window.Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_window != null && _window.WindowState == WindowState.Normal && _sizeToContentPending)
                {
                    _window.SizeToContent = _sizeToContentBeforeMaximize;
                    _sizeToContentPending = false;
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_window == null || e.ChangedButton != MouseButton.Left)
                return;

            // Кнопки шапки обрабатывают щелчок сами — не запускаем перетаскивание окна.
            if (HasButtonAncestor(e.OriginalSource as DependencyObject))
                return;

            if (e.ClickCount == 2)
            {
                ToggleMaximize();
                return;
            }

            if (_window.WindowState == WindowState.Maximized)
            {
                Point positionInWindow = e.GetPosition(_window);
                Point screenPoint = _window.PointToScreen(positionInWindow);
                double ratio = _window.ActualWidth > 0
                    ? positionInWindow.X / _window.ActualWidth
                    : 0.5;
                Rect restoreBounds = _window.RestoreBounds;

                RestoreWindow();

                if (restoreBounds.Width > 0)
                {
                    _window.Left = screenPoint.X - restoreBounds.Width * ratio;
                    _window.Top = Math.Max(SystemParameters.WorkArea.Top, screenPoint.Y - 20);
                }
            }

            try
            {
                _window.DragMove();
            }
            catch (InvalidOperationException)
            {
                // Перетаскивание недоступно, если кнопка мыши уже отпущена.
            }
        }

        private static bool HasButtonAncestor(DependencyObject element)
        {
            while (element != null)
            {
                if (element is Button)
                    return true;

                element = VisualTreeHelper.GetParent(element);
            }

            return false;
        }

        private void CollapseButton_Click(object sender, RoutedEventArgs e)
        {
            if (_window == null)
                return;

            _window.WindowState = WindowState.Minimized;
        }

        private void MaxRestoreButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleMaximize();
        }

        private void QuitButton_Click(object sender, RoutedEventArgs e)
        {
            if (_window != null)
                _window.Close();
        }

        private void InfoButton_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl(InfoUrl);
        }

        private void QuestionButton_Click(object sender, RoutedEventArgs e)
        {
            OpenUrl(QuestionUrl);
        }

        private static void OpenUrl(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Не удалось открыть страницу:\n" + url + "\n\n" + ex.Message,
                    "Расстановка отверстий",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
        }

        private void ToggleMaximize()
        {
            if (_window == null)
                return;

            if (_window.WindowState == WindowState.Maximized)
            {
                RestoreWindow();
                return;
            }

            _sizeToContentBeforeMaximize = _window.SizeToContent;
            _sizeToContentPending = _sizeToContentBeforeMaximize != SizeToContent.Manual;
            _window.SizeToContent = SizeToContent.Manual;
            _window.WindowState = WindowState.Maximized;
        }

        private void RestoreWindow()
        {
            if (_window == null)
                return;

            _window.WindowState = WindowState.Normal;

            if (_sizeToContentPending)
            {
                _window.SizeToContent = _sizeToContentBeforeMaximize;
                _sizeToContentPending = false;
            }
        }

        /// <summary>
        /// Безрамочное окно при разворачивании не должно перекрывать панель задач.
        /// </summary>
        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WmGetMinMaxInfo)
            {
                var info = (MINMAXINFO)Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);

                if (monitor != IntPtr.Zero)
                {
                    var monitorInfo = new MONITORINFO
                    {
                        cbSize = Marshal.SizeOf(typeof(MONITORINFO))
                    };

                    if (GetMonitorInfo(monitor, ref monitorInfo))
                    {
                        RECT work = monitorInfo.rcWork;
                        RECT full = monitorInfo.rcMonitor;

                        info.ptMaxPosition.X = work.Left - full.Left;
                        info.ptMaxPosition.Y = work.Top - full.Top;
                        info.ptMaxSize.X = work.Right - work.Left;
                        info.ptMaxSize.Y = work.Bottom - work.Top;

                        Marshal.StructureToPtr(info, lParam, true);
                    }
                }

                handled = true;
            }

            return IntPtr.Zero;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT ptReserved;
            public POINT ptMaxSize;
            public POINT ptMaxPosition;
            public POINT ptMinTrackSize;
            public POINT ptMaxTrackSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }
    }
}

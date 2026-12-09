using System;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Data;
using DesktopDisplayBoard.Services;

namespace DesktopDisplayBoard
{
    public partial class App : Application
    {
        private Mutex _singleInstance;
        private Mutex _runningMarker; // lets the installer know the app is open (Inno Setup AppMutex)

        protected override void OnStartup(StartupEventArgs e)
        {
            // One board per user session — a second launch just exits.
            _singleInstance = new Mutex(true, "DesktopDisplayBoard.SingleInstance." + Environment.UserName + "." + DesktopDisplayBoard.MainWindow.DataFolder.GetHashCode(), out bool isFirst);
            if (!isFirst)
            {
                Shutdown();
                return;
            }

            _runningMarker = new Mutex(false, "DesktopDisplayBoard.Running");
            base.OnStartup(e);
            var window = new MainWindow();
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _singleInstance?.ReleaseMutex(); } catch { }
            base.OnExit(e);
        }
    }

    public class InverseBoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }

    public class EmptyStringToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}

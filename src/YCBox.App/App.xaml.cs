using System.Windows;
using System.Windows.Threading;

namespace YCBox.App
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnUnhandledException;
            base.OnStartup(e);
        }

        private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            MessageBox.Show("程序发生错误：\n" + e.Exception.Message, "YCBox", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}

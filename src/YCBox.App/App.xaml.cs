using System;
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

            // YCBox.exe --capture <输出目录>：把各个界面状态渲染成 PNG（CI 用来检查界面），然后退出
            if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--capture", StringComparison.OrdinalIgnoreCase))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                Capture.CaptureMode.Run(e.Args[1]);
                return;
            }

            MainWindow = new MainWindow();
            MainWindow.Show();
        }

        private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            if (Current?.ShutdownMode == ShutdownMode.OnExplicitShutdown)
            {
                Console.Error.WriteLine(e.Exception);
                Current.Shutdown(1);
                e.Handled = true;
                return;
            }
            MessageBox.Show("程序发生错误：\n" + e.Exception.Message, "YCBox", MessageBoxButton.OK, MessageBoxImage.Error);
            e.Handled = true;
        }
    }
}

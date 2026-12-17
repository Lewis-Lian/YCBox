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

            // YCBox.exe --apply-update <旧进程号> <程序目录>：由旧版启动的新版，等旧版退出后覆盖安装，再打开新版
            if (e.Args.Length >= 1 && string.Equals(e.Args[0], Core.Update.UpdateInstaller.ApplyArg, StringComparison.OrdinalIgnoreCase))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var error = Core.Update.UpdateInstaller.RunApply(e.Args, AppDomain.CurrentDomain.BaseDirectory);
                if (error != null)
                    MessageBox.Show(error + "\n\n也可以到 " + Core.Update.UpdateChecker.ReleasesPage + " 手动下载新版本。",
                        "YCBox 更新", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown(error == null ? 0 : 1);
                return;
            }

            MainWindow = new MainWindow();
            MainWindow.Show();
            ((ViewModels.MainViewModel)MainWindow.DataContext).Update.StartAutoCheck();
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

using System;
using System.Windows;
using System.Windows.Threading;

using YCBox.App.Infrastructure;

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

            // YCBox.exe --context-title-probe <CLSID> <类型> <组件> <结果文件>：
            // 流氓软件克星读取右键扩展的动态命令文字时，会用本程序起一个子进程隔离加载第三方组件（见 ContextMenuTitleProbe）
            if (e.Args.Length >= 5 && string.Equals(e.Args[0], "--context-title-probe", StringComparison.OrdinalIgnoreCase))
            {
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                var code = 10;
                try
                {
                    code = RogueCleanerV2.ContextCommandTitleProbe.RunChild(e.Args[1], e.Args[2], e.Args[3], e.Args[4]);
                }
                catch (Exception)
                {
                }
                Shutdown(code);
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

            // 0.1.0 的数据在 %LocalAppData%\YCBox，搬进程序文件夹的 Data（要在读设置之前）
            Core.AppPaths.MigrateLegacyData();
            // 安装版在线更新后，把“应用和功能”里的版本号改成当前版本
            Core.Update.InstallRegistration.SyncVersion(Core.AppPaths.AppDir,
                Core.Update.UpdateChecker.Format(Core.Update.UpdateChecker.CurrentVersion));

            MainWindow = new MainWindow();
            var main = (ViewModels.MainViewModel)MainWindow.DataContext;
            main.OpenPage(Infrastructure.Settings.Current.StartPage);
            MainWindow.Show();
            Infrastructure.Dialog.HostReady = true;
            main.Update.StartAutoCheck();
            main.Settings.StartAutoRulesUpdate();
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
            _ = Infrastructure.Dialog.AlertAsync("程序发生错误", "这一步没有完成，可以再试一次；如果反复出现，请把下面的内容反馈给我们。",
                Infrastructure.DialogKind.Error, e.Exception.Message);
            e.Handled = true;
        }
    }
}

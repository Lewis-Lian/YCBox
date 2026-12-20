using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

using YCBox.App.Infrastructure;

namespace YCBox.App
{
    public partial class App : Application
    {
        /// <summary>同一个登录会话里只运行一个 YCBox：两个窗口同时清理同一批文件会互相打架。</summary>
        private const string InstanceName = @"Local\YCBox-SingleInstance-7F3A2C1E";
        private const string ShowEventName = InstanceName + "-Show";

        private static Mutex _instance;
        private static EventWaitHandle _showEvent;

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        private const int AnyProcess = -1;

        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnFatalException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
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

            if (!TakeInstance())
            {
                Shutdown(0);
                return;
            }

            try
            {
                StartMain();
            }
            catch (Exception ex)
            {
                // 启动就失败：主窗口还没有，用系统自带的消息框说明，并把详情写进日志
                Core.CrashLog.Write(ex, "启动");
                MessageBox.Show("YCBox 启动失败：" + ex.Message + "\n\n" + LogHint(), "YCBox", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        private void StartMain()
        {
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

        /// <summary>
        /// 抢“只运行一个”的名额。已经有一个在运行时，通知它把窗口调到前面，自己退出。
        /// </summary>
        private bool TakeInstance()
        {
            try
            {
                _instance = new Mutex(true, InstanceName, out var created);
                if (!created)
                {
                    try
                    {
                        // 刚被用户点开的程序才有权把别的窗口调到前面，先把这个权利让给已经开着的那个
                        AllowSetForegroundWindow(AnyProcess);
                        using (var show = EventWaitHandle.OpenExisting(ShowEventName))
                            show.Set();
                    }
                    catch (Exception)
                    {
                    }
                    _instance.Dispose();
                    _instance = null;
                    return false;
                }
                _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                var listener = new Thread(ListenForShow) { IsBackground = true, Name = "YCBox show listener" };
                listener.Start();
            }
            catch (Exception ex)
            {
                // 判断不了就照常打开，不能因为这个打不开软件
                Core.CrashLog.Write(ex, "单实例检查");
            }
            return true;
        }

        private void ListenForShow()
        {
            while (true)
            {
                try
                {
                    _showEvent.WaitOne();
                }
                catch (Exception)
                {
                    return;
                }
                Dispatcher.BeginInvoke(new Action(BringToFront));
            }
        }

        private void BringToFront()
        {
            var window = MainWindow;
            if (window == null)
                return;
            if (!window.IsVisible)
                window.Show();
            if (window.WindowState == WindowState.Minimized)
                window.WindowState = WindowState.Normal;
            window.Activate();
            // 有的系统 Activate 只会让任务栏按钮闪烁：临时置顶一下再取消
            window.Topmost = true;
            window.Topmost = false;
            window.Focus();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try
            {
                _instance?.ReleaseMutex();
            }
            catch (Exception)
            {
            }
            base.OnExit(e);
        }

        private static string LogHint() => "详细信息已经记到 " + Core.CrashLog.FilePath + "，可以把这个文件发给我们。";

        /// <summary>后台线程上没人接住的错误：程序马上要退出了，记下来并说明一声。</summary>
        private static void OnFatalException(object sender, UnhandledExceptionEventArgs e)
        {
            var written = Core.CrashLog.Write(e.ExceptionObject as Exception, "后台线程");
            if (!e.IsTerminating || Current?.ShutdownMode == ShutdownMode.OnExplicitShutdown)
                return;
            try
            {
                MessageBox.Show("YCBox 出错了，需要关闭。" + (written ? "\n\n" + LogHint() : ""), "YCBox", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>后台任务里没人看的错误：不影响使用，只记下来。</summary>
        private static void OnUnobservedTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            Core.CrashLog.Write(e.Exception, "后台任务");
            e.SetObserved();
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
            var written = Core.CrashLog.Write(e.Exception, "界面");
            _ = Infrastructure.Dialog.AlertAsync("程序发生错误", "操作未完成，请重试。" + (written ? "详细信息已记到 " + Core.CrashLog.FilePath + "。" : ""),
                Infrastructure.DialogKind.Error, e.Exception.Message);
            e.Handled = true;
        }
    }
}

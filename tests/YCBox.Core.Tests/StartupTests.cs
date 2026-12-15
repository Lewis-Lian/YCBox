using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using Microsoft.Win32;
using Xunit;
using YCBox.Core.Startup;

namespace YCBox.Core.Tests
{
    /// <summary>启动项。会真的写当前用户的 Run 键和启动文件夹（用随机名字，结束时删掉）；计划任务和服务只在 CI 上测。</summary>
    [Collection("Startup")]
    public class StartupTests : IDisposable
    {
        private readonly string _temp = Path.Combine(Path.GetTempPath(), "ycbox-startup-" + Guid.NewGuid().ToString("N"));
        private readonly bool _approved = StartupManager.UseApproved;

        public StartupTests()
        {
            Directory.CreateDirectory(_temp);
        }

        public void Dispose()
        {
            StartupManager.UseApproved = _approved;
            try
            {
                Directory.Delete(_temp, true);
            }
            catch (IOException)
            {
            }
        }

        private static bool OnCi => Environment.GetEnvironmentVariable("CI") == "true";

        [Fact]
        public void CommandLine_FindsTheProgram()
        {
            var dir = Path.Combine(_temp, "My App");
            Directory.CreateDirectory(dir);
            var exe = Path.Combine(dir, "tool.exe");
            File.WriteAllText(exe, "");

            Assert.Equal(exe, CommandLine.ResolveFile("\"" + exe + "\" --silent"));
            Assert.Equal(exe, CommandLine.ResolveFile(exe + " --silent")); // 带空格却没加引号
            Assert.Equal(exe, CommandLine.ResolveFile(Path.Combine(dir, "tool") + " /min")); // 省略了 .exe

            Environment.SetEnvironmentVariable("YCBOX_TEST_DIR", dir);
            Assert.Equal(exe, CommandLine.ResolveFile("%YCBOX_TEST_DIR%\\tool.exe -a"));

            var dll = Path.Combine(dir, "helper.dll");
            File.WriteAllText(dll, "");
            Assert.Equal(dll, CommandLine.ResolveFile("rundll32.exe \"" + dll + "\",Start"));

            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            Assert.Equal(Path.Combine(windows, @"System32\svchost.exe"), CommandLine.ResolveFile(@"\SystemRoot\System32\svchost.exe -k netsvcs"),
                StringComparer.OrdinalIgnoreCase);
            Assert.Equal(Path.Combine(Environment.SystemDirectory, "notepad.exe"), CommandLine.ResolveFile("notepad.exe"), StringComparer.OrdinalIgnoreCase);
            Assert.Equal(@"C:\gone away\app.exe", CommandLine.ResolveFile(@"C:\gone away\app.exe -x"));
            Assert.Null(CommandLine.ResolveFile("  "));
        }

        [Fact]
        public void Run_DisableEnableDelete_TaskManagerWay()
        {
            StartupManager.UseApproved = true;
            RunRoundTrip(expectStore: false);
        }

        [Fact]
        public void Run_DisableEnableDelete_Win7Way()
        {
            StartupManager.UseApproved = false;
            RunRoundTrip(expectStore: true);
        }

        private void RunRoundTrip(bool expectStore)
        {
            var name = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var exe = Path.Combine(_temp, "app.exe");
            using (var run = Registry.CurrentUser.CreateSubKey(StartupManager.RunPath))
                run.SetValue(name, "\"" + exe + "\" /background");
            try
            {
                var item = Find(name);
                Assert.Equal(StartupKind.Run, item.Kind);
                Assert.True(item.Enabled);
                Assert.True(item.FileMissing); // 文件还没建
                Assert.False(item.AllUsers);

                File.WriteAllText(exe, "");
                item = Find(name);
                Assert.False(item.FileMissing);
                Assert.False(item.CanDelete);
                Assert.Throws<StartupException>(() => StartupManager.Delete(item));

                StartupManager.SetEnabled(item, false);
                item = Find(name);
                Assert.False(item.Enabled);
                using (var run = Registry.CurrentUser.OpenSubKey(StartupManager.RunPath))
                    Assert.Equal(!expectStore, run.GetValue(name) != null); // Win7 的做法会把值挪走

                StartupManager.SetEnabled(item, true);
                item = Find(name);
                Assert.True(item.Enabled);
                using (var run = Registry.CurrentUser.OpenSubKey(StartupManager.RunPath))
                    Assert.Equal("\"" + exe + "\" /background", run.GetValue(name));

                // 禁用后程序被卸载：仍能删除
                StartupManager.SetEnabled(item, false);
                File.Delete(exe);
                item = Find(name);
                Assert.True(item.CanDelete);
                StartupManager.Delete(item);
                Assert.Null(StartupManager.Scan(true, false, false).FirstOrDefault(i => i.Name == name));
                using (var approved = Registry.CurrentUser.OpenSubKey(StartupManager.ApprovedPath + "\\Run"))
                    Assert.Null(approved?.GetValue(name));
            }
            finally
            {
                using (var run = Registry.CurrentUser.CreateSubKey(StartupManager.RunPath))
                {
                    run.DeleteValue(name, false);
                    using (var store = run.OpenSubKey(StartupManager.DisabledStore, true))
                        store?.DeleteValue(name, false);
                }
                using (var approved = Registry.CurrentUser.OpenSubKey(StartupManager.ApprovedPath + "\\Run", true))
                    approved?.DeleteValue(name, false);
            }
        }

        [Fact]
        public void Run_AppRewritesValueAfterUpdate_StaysDisabled()
        {
            StartupManager.UseApproved = true;
            var name = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            using (var run = Registry.CurrentUser.CreateSubKey(StartupManager.RunPath))
                run.SetValue(name, "C:\\Windows\\notepad.exe");
            try
            {
                StartupManager.SetEnabled(Find(name), false);
                // 软件更新时重新写一遍自己的启动项
                using (var run = Registry.CurrentUser.CreateSubKey(StartupManager.RunPath))
                    run.SetValue(name, "C:\\Windows\\notepad.exe /new");
                Assert.False(Find(name).Enabled);
            }
            finally
            {
                using (var run = Registry.CurrentUser.CreateSubKey(StartupManager.RunPath))
                    run.DeleteValue(name, false);
                using (var approved = Registry.CurrentUser.OpenSubKey(StartupManager.ApprovedPath + "\\Run", true))
                    approved?.DeleteValue(name, false);
            }
        }

        [Fact]
        public void Folder_ShortcutDisableEnableDelete()
        {
            foreach (var approved in new[] { true, false })
            {
                StartupManager.UseApproved = approved;
                var folder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                Directory.CreateDirectory(folder);
                var file = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".lnk";
                var lnk = Path.Combine(folder, file);
                var target = Path.Combine(_temp, "Some App", "app.exe");
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.WriteAllText(target, "");
                ShellLink.Create(lnk, target, "--tray");
                try
                {
                    var item = Find(file);
                    Assert.Equal(StartupKind.Folder, item.Kind);
                    // 快捷方式可能把临时目录的短文件名（RUNNER~1）存成长文件名，只比较后半段
                    Assert.EndsWith(@"Some App\app.exe", item.FilePath);
                    Assert.Contains("--tray", item.Command);
                    Assert.True(item.Enabled);

                    StartupManager.SetEnabled(item, false);
                    Assert.Equal(approved, File.Exists(lnk));
                    item = Find(file);
                    Assert.False(item.Enabled);

                    StartupManager.SetEnabled(item, true);
                    Assert.True(File.Exists(lnk));
                    Assert.True(Find(file).Enabled);

                    StartupManager.SetEnabled(Find(file), false);
                    File.Delete(target);
                    item = Find(file);
                    Assert.True(item.CanDelete);
                    StartupManager.Delete(item);
                    Assert.Null(StartupManager.Scan(true, false, false).FirstOrDefault(i => i.Name == file));
                }
                finally
                {
                    File.Delete(lnk);
                    var stored = Path.Combine(folder, StartupManager.DisabledStore, file);
                    if (File.Exists(stored))
                        File.Delete(stored);
                    using (var key = Registry.CurrentUser.OpenSubKey(StartupManager.ApprovedPath + "\\StartupFolder", true))
                        key?.DeleteValue(file, false);
                }
            }
        }

        [Fact]
        public void ApprovedBytes_OddMeansDisabled()
        {
            var name = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            using (var key = Registry.CurrentUser.CreateSubKey(StartupManager.ApprovedPath + "\\Run"))
            {
                try
                {
                    Assert.False(StartupManager.IsApprovedDisabled(key, name));
                    key.SetValue(name, new byte[] { 3, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 }, RegistryValueKind.Binary);
                    Assert.True(StartupManager.IsApprovedDisabled(key, name));
                    key.SetValue(name, new byte[] { 6, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }, RegistryValueKind.Binary);
                    Assert.False(StartupManager.IsApprovedDisabled(key, name));
                    StartupManager.WriteApproved(RegistryHive.CurrentUser, "Run", name, false);
                    var data = (byte[])key.GetValue(name);
                    Assert.Equal(12, data.Length);
                    Assert.Equal(3, data[0]);
                    Assert.NotEqual(0L, BitConverter.ToInt64(data, 4)); // 记下了禁用时间
                }
                finally
                {
                    key.DeleteValue(name, false);
                }
            }
        }

        [Fact]
        public void Advice_KnowsSecuritySoftwareAndUpdaters()
        {
            var av = new StartupItem { Name = "HipsTray", FilePath = @"C:\Program Files\Huorong\Sysdiag\bin\HipsTray.exe" };
            StartupAdvice.Apply(av);
            Assert.NotNull(av.KeepAdvice);

            var update = new StartupItem { Name = "GoogleUpdateTaskMachineUA", DisplayName = "Google Update", FilePath = @"C:\x\GoogleUpdate.exe" };
            StartupAdvice.Apply(update);
            Assert.Null(update.KeepAdvice);
            Assert.True(update.IsUpdater);

            var plain = new StartupItem { Name = "Steam", DisplayName = "Steam", FilePath = @"C:\Steam\steam.exe" };
            StartupAdvice.Apply(plain);
            Assert.Null(plain.KeepAdvice);
            Assert.False(plain.IsUpdater);
        }

        [Fact]
        public void Task_LogonTask_DisableEnable()
        {
            if (!OnCi)
                return; // 要管理员权限注册任务，只在 CI 上跑
            var name = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            var service = StartupTasks.Connect();
            var root = service.GetFolder("\\");
            var definition = service.NewTask(0);
            definition.RegistrationInfo.Description = "YCBox test";
            definition.Triggers.Create(9); // 登录时
            var action = definition.Actions.Create(0);
            action.Path = @"C:\YCBox missing\updater.exe";
            action.Arguments = "/check";
            root.RegisterTaskDefinition(name, definition, 6, "SYSTEM", null, 5);
            try
            {
                var item = StartupManager.Scan(false, true, false).Single(i => i.Name == name);
                Assert.Equal(StartupKind.Task, item.Kind);
                Assert.True(item.Enabled);
                Assert.True(item.FileMissing);
                Assert.False(item.CanDelete); // 计划任务不删，只开关
                Assert.True(item.IsUpdater);
                Assert.Equal("YCBox test", item.Description);

                StartupManager.SetEnabled(item, false);
                Assert.False(StartupManager.Scan(false, true, false).Single(i => i.Name == name).Enabled);
                StartupManager.SetEnabled(item, true);
                Assert.True(StartupManager.Scan(false, true, false).Single(i => i.Name == name).Enabled);
            }
            finally
            {
                root.DeleteTask(name, 0);
            }
        }

        [Fact]
        public void Service_AutoToManualAndBack()
        {
            if (!OnCi)
                return; // 要管理员权限创建服务，只在 CI 上跑
            var name = "YCBoxTest" + Guid.NewGuid().ToString("N").Substring(0, 8);
            StartupServices.RecordFile = Path.Combine(_temp, "services.txt");
            Sc("create " + name + " binPath= \"C:\\YCBox missing\\svc.exe\" start= auto DisplayName= \"YCBox Test Service\"");
            try
            {
                var item = StartupManager.Scan(false, false, true).Single(i => i.Name == name);
                Assert.Equal(StartupKind.Service, item.Kind);
                Assert.Equal("YCBox Test Service", item.DisplayName);
                Assert.True(item.Enabled);
                Assert.True(item.FileMissing);

                StartupManager.SetEnabled(item, false);
                using (var sc = new ServiceController(name))
                    Assert.Equal(ServiceStartMode.Manual, sc.StartType);
                item = StartupManager.Scan(false, false, true).Single(i => i.Name == name); // 记录让它留在列表里
                Assert.False(item.Enabled);

                StartupManager.SetEnabled(item, true);
                using (var sc = new ServiceController(name))
                    Assert.Equal(ServiceStartMode.Automatic, sc.StartType);
                Assert.True(StartupManager.Scan(false, false, true).Single(i => i.Name == name).Enabled);
                Assert.DoesNotContain(name, File.ReadAllText(StartupServices.RecordFile));

                // 微软的服务不列出
                Assert.DoesNotContain(StartupManager.Scan(false, false, true), i => i.Name.Equals("Spooler", StringComparison.OrdinalIgnoreCase)
                                                                                   || i.Name.Equals("EventLog", StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                Sc("delete " + name);
            }
        }

        [Fact]
        public void BootTime_DoesNotThrow()
        {
            var boot = BootTime.ReadLatest(); // CI 机器上可能没有记录
            if (boot != null)
                Assert.True(boot.Duration > TimeSpan.Zero);
        }

        private static StartupItem Find(string name) =>
            StartupManager.Scan(true, false, false).Single(i => i.Name == name);

        private static void Sc(string args)
        {
            using (var p = Process.Start(new ProcessStartInfo("sc.exe", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }))
            {
                var output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Assert.True(p.ExitCode == 0, "sc " + args + " → " + output);
            }
        }
    }
}

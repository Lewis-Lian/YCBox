using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace YCBox.Core.Startup
{
    /// <summary>
    /// 开机或登录时触发的计划任务（多是软件的自动更新）。用系统自带的任务计划程序组件（Vista 起都有）读取和开关；
    /// Windows 自己的任务（\Microsoft\ 文件夹下）不列出，避免误关系统维护。
    /// </summary>
    internal static class StartupTasks
    {
        private const int TaskEnumHidden = 1;
        private const int TriggerBoot = 8;
        private const int TriggerLogon = 9;
        private const int ActionExec = 0;

        public static List<StartupItem> Scan()
        {
            var items = new List<StartupItem>();
            var service = Connect();
            if (service == null)
                return items;
            try
            {
                Walk(service.GetFolder("\\"), items);
            }
            finally
            {
                Release(service);
            }
            return items;
        }

        public static void SetEnabled(StartupItem item, bool enabled)
        {
            var service = Connect() ?? throw new StartupException("这台电脑的任务计划程序不可用。");
            try
            {
                dynamic task;
                try
                {
                    task = service.GetFolder("\\").GetTask(item.TaskPath);
                }
                catch (COMException)
                {
                    throw new StartupException("找不到计划任务“" + item.TaskPath + "”，可能已经被删除，请刷新列表。");
                }
                task.Enabled = enabled;
                Release(task);
            }
            finally
            {
                Release(service);
            }
        }

        internal static dynamic Connect()
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type == null)
                return null;
            dynamic service = Activator.CreateInstance(type);
            service.Connect();
            return service;
        }

        private static void Walk(dynamic folder, List<StartupItem> items)
        {
            string path = folder.Path;
            if (path.Equals(@"\Microsoft", StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase))
                return;
            try
            {
                foreach (var task in folder.GetTasks(TaskEnumHidden))
                {
                    try
                    {
                        var item = FromTask(task);
                        if (item != null)
                            items.Add(item);
                    }
                    catch (Exception)
                    {
                        // 个别任务定义读不出来（权限、损坏），跳过
                    }
                }
                foreach (var sub in folder.GetFolders(0))
                    Walk(sub, items);
            }
            catch (COMException)
            {
                // 没有权限打开的文件夹
            }
        }

        private static StartupItem FromTask(dynamic task)
        {
            var definition = task.Definition;
            var atStartup = false;
            foreach (var trigger in definition.Triggers)
            {
                int type = trigger.Type;
                if (type == TriggerBoot || type == TriggerLogon)
                    atStartup = true;
            }
            if (!atStartup)
                return null;

            string command = null;
            foreach (var action in definition.Actions)
            {
                int type = action.Type;
                if (type != ActionExec)
                    continue;
                string exe = action.Path;
                string args = action.Arguments;
                command = StartupManager.Quote(Environment.ExpandEnvironmentVariables(exe ?? "").Trim('"'))
                          + (string.IsNullOrWhiteSpace(args) ? "" : " " + args);
                break;
            }

            string name = task.Name;
            string taskPath = task.Path;
            var item = new StartupItem
            {
                Kind = StartupKind.Task,
                Name = name,
                Command = command ?? "（由系统组件执行，没有程序文件）",
                Enabled = (bool)task.Enabled,
                AllUsers = true,
                LocationText = "计划任务 · " + taskPath,
                TaskPath = taskPath,
                Description = Clean((string)definition.RegistrationInfo.Description),
            };
            if (command == null)
            {
                item.DisplayName = name;
                return item;
            }
            return StartupManager.Describe(item, name);
        }

        private static string Clean(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return null;
            text = text.Trim();
            // 用资源引用写的说明（$(@%SystemRoot%\...,-101)）读不出来，不显示
            return text.StartsWith("$(@", StringComparison.Ordinal) || text.StartsWith("@", StringComparison.Ordinal) ? null : text;
        }

        private static void Release(object com)
        {
            try
            {
                if (com != null && Marshal.IsComObject(com))
                    Marshal.ReleaseComObject(com);
            }
            catch (Exception)
            {
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace YCBox.Core.Optimize
{
    /// <summary>注册表读写（测试时换成内存里的假注册表）。</summary>
    public interface IRegistryAccess
    {
        /// <summary>读一个值；键或值不存在返回 false。</summary>
        bool TryGetValue(RegistryHive hive, string path, string name, out object value, out RegistryValueKind kind);

        void SetValue(RegistryHive hive, string path, string name, object value, RegistryValueKind kind);

        /// <summary>删一个值；不存在时什么也不做。</summary>
        void DeleteValue(RegistryHive hive, string path, string name);

        bool KeyExists(RegistryHive hive, string path);

        /// <summary>删除键和它的子键；不存在时什么也不做。</summary>
        void DeleteKeyTree(RegistryHive hive, string path);

        /// <summary>键存在，并且没有值也没有子键。</summary>
        bool IsKeyEmpty(RegistryHive hive, string path);
    }

    /// <summary>真正的注册表：64 位系统上读写 64 位视图（和 regedit 看到的一样）。</summary>
    public sealed class WindowsRegistryAccess : IRegistryAccess
    {
        private static RegistryKey Root(RegistryHive hive) =>
            RegistryKey.OpenBaseKey(hive, Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Registry32);

        public bool TryGetValue(RegistryHive hive, string path, string name, out object value, out RegistryValueKind kind)
        {
            value = null;
            kind = RegistryValueKind.Unknown;
            using (var root = Root(hive))
            using (var key = root.OpenSubKey(path))
            {
                if (key == null || !key.GetValueNames().Contains(name ?? "", StringComparer.OrdinalIgnoreCase))
                    return false;
                value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                kind = key.GetValueKind(name);
                return value != null;
            }
        }

        public void SetValue(RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
        {
            using (var root = Root(hive))
            using (var key = root.CreateSubKey(path))
                key.SetValue(name ?? "", value, kind);
        }

        public void DeleteValue(RegistryHive hive, string path, string name)
        {
            using (var root = Root(hive))
            using (var key = root.OpenSubKey(path, true))
                key?.DeleteValue(name ?? "", false);
        }

        public bool KeyExists(RegistryHive hive, string path)
        {
            using (var root = Root(hive))
            using (var key = root.OpenSubKey(path))
                return key != null;
        }

        public void DeleteKeyTree(RegistryHive hive, string path)
        {
            using (var root = Root(hive))
                root.DeleteSubKeyTree(path, false);
        }

        public bool IsKeyEmpty(RegistryHive hive, string path)
        {
            using (var root = Root(hive))
            using (var key = root.OpenSubKey(path))
                return key != null && key.SubKeyCount == 0 && key.ValueCount == 0;
        }
    }

    /// <summary>改之前的原值，用来原样还原。</summary>
    public sealed class SavedValue
    {
        public string Hive { get; set; }
        public string Path { get; set; }
        public string Name { get; set; }
        public bool Existed { get; set; }

        /// <summary>RegistryValueKind 的名字；Key 类型的优化项是 "Key"。</summary>
        public string Kind { get; set; }

        public string Data { get; set; }
    }

    /// <summary>
    /// 检测、应用、还原优化项。应用前把每个值的原样（有没有、什么类型、什么值）记到数据目录的
    /// Optimize\backup.json；还原时按记录原样写回，没有记录（比如以前就改过）就改回 Windows 默认值。
    /// 备份文件放在程序目录，电脑上所有账号共用：同一项里，当前用户的值按账号（SID）记在“编号@SID”下，
    /// 本机和登录界面的值记在“编号”下，所有账号共用。
    /// </summary>
    public sealed class Optimizer
    {
        private readonly IRegistryAccess _registry;
        private readonly string _backupFile;
        private readonly string _userId;
        private readonly Action<string> _powercfg;
        private Dictionary<string, List<SavedValue>> _backup;

        /// <param name="powercfg">运行 powercfg 的方法；不给时，用真注册表才真的运行，测试用的假注册表不运行。</param>
        public Optimizer(IRegistryAccess registry = null, string backupFile = null, string userId = null, Action<string> powercfg = null)
        {
            _powercfg = powercfg ?? (registry == null ? RunPowercfg : (Action<string>)(_ => { }));
            _registry = registry ?? new WindowsRegistryAccess();
            _backupFile = backupFile ?? AppPaths.Data("Optimize", "backup.json");
            _userId = userId ?? CurrentUserSid();
            _backup = LoadBackup(_backupFile);
        }

        private static string CurrentUserSid()
        {
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return id.User?.Value ?? "user";
            }
            catch (Exception)
            {
                return "user";
            }
        }

        /// <summary>备份里的记录名：当前用户的值带上账号 SID，本机的值不带。</summary>
        internal string BackupKey(OptimizeItem item, bool perUser) => perUser ? item.Id + "@" + _userId : item.Id;

        /// <summary>这一项按范围分组：(记录名, 这一组的值)。</summary>
        private IEnumerable<KeyValuePair<string, List<OptimizeSetting>>> Groups(OptimizeItem item) =>
            item.Settings.GroupBy(s => s.IsPerUser)
                .Select(g => new KeyValuePair<string, List<OptimizeSetting>>(BackupKey(item, g.Key), g.ToList()));

        /// <summary>重新读备份文件（同一台电脑上别的账号可能也改过）。</summary>
        public void Reload() => _backup = LoadBackup(_backupFile);

        /// <summary>这一项是 YCBox 优化过、还没还原的（当前账号或本机有记录）。</summary>
        public bool HasBackup(OptimizeItem item) => Groups(item).Any(g => _backup.ContainsKey(g.Key));

        public OptimizeState Detect(OptimizeItem item)
        {
            var matched = item.Settings.Count(IsOptimized);
            return matched == 0 ? OptimizeState.NotOptimized : matched == item.Settings.Count ? OptimizeState.Optimized : OptimizeState.Partial;
        }

        private bool IsOptimized(OptimizeSetting s)
        {
            try
            {
                if (s.Kind == OptimizeValueKind.Key)
                    return _registry.KeyExists(s.Hive, s.Path);
                if (!_registry.TryGetValue(s.Hive, s.Path, s.Name, out var value, out var kind))
                    return false;
                return Same(s, value, kind);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool Same(OptimizeSetting s, object value, RegistryValueKind kind)
        {
            if (s.FlagsOff != 0)
                return (kind == RegistryValueKind.String || kind == RegistryValueKind.ExpandString)
                       && int.TryParse(Convert.ToString(value, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags)
                       && (flags & s.FlagsOff) == 0;
            if (s.Kind == OptimizeValueKind.DWord)
                return kind == RegistryValueKind.DWord && Convert.ToInt32(value, CultureInfo.InvariantCulture) == (int)s.Optimized;
            return (kind == RegistryValueKind.String || kind == RegistryValueKind.ExpandString)
                   && string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), (string)s.Optimized, StringComparison.Ordinal);
        }

        /// <summary>
        /// 应用：先记下原值（已经记过就不再覆盖，保留最早的原样），再写入优化值。
        /// 写到一半失败时，把这次已经改的值按刚记下的原值撤回，并删掉这次新建的记录，再把错误抛出去。
        /// </summary>
        public void Apply(OptimizeItem item)
        {
            Reload();
            var created = new List<string>();
            foreach (var g in Groups(item))
            {
                if (_backup.ContainsKey(g.Key))
                    continue;
                _backup[g.Key] = g.Value.Select(Save).ToList();
                created.Add(g.Key);
            }
            if (created.Count > 0)
                SaveBackup();
            try
            {
                foreach (var s in item.Settings)
                    Write(s);
                if (item.ApplyCommand != null)
                    _powercfg(item.ApplyCommand);
            }
            catch (Exception)
            {
                if (created.Count > 0)
                {
                    try
                    {
                        foreach (var key in created)
                        {
                            foreach (var saved in _backup[key])
                            {
                                var s = item.Settings.FirstOrDefault(x => Matches(saved, x));
                                if (s != null)
                                    Put(s, saved);
                            }
                            _backup.Remove(key);
                        }
                        SaveBackup();
                    }
                    catch (Exception)
                    {
                        // 撤回也失败了：保留记录，以后还能按它还原
                    }
                }
                throw;
            }
        }

        private void Write(OptimizeSetting s)
        {
            if (s.Kind == OptimizeValueKind.Key)
                _registry.SetValue(s.Hive, s.Path, "", "", RegistryValueKind.String);
            else if (s.Kind == OptimizeValueKind.DWord)
                _registry.SetValue(s.Hive, s.Path, s.Name, (int)s.Optimized, RegistryValueKind.DWord);
            else if (s.FlagsOff != 0)
                _registry.SetValue(s.Hive, s.Path, s.Name, ClearFlags(s), RegistryValueKind.String);
            else
                _registry.SetValue(s.Hive, s.Path, s.Name, (string)s.Optimized, RegistryValueKind.String);
        }

        /// <summary>标志位值：在现在的值（没有就用 Windows 默认值）上清掉要关的那几位。</summary>
        private string ClearFlags(OptimizeSetting s)
        {
            var text = _registry.TryGetValue(s.Hive, s.Path, s.Name, out var value, out _)
                ? Convert.ToString(value, CultureInfo.InvariantCulture)
                : (string)s.Default;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var flags))
                return (string)s.Optimized;
            return (flags & ~s.FlagsOff).ToString(CultureInfo.InvariantCulture);
        }

        private static bool Matches(SavedValue v, OptimizeSetting s) =>
            v.Hive == s.Hive.ToString()
            && string.Equals(v.Path, s.Path, StringComparison.OrdinalIgnoreCase)
            && string.Equals(v.Name ?? "", s.Kind == OptimizeValueKind.Key ? "" : s.Name ?? "", StringComparison.OrdinalIgnoreCase);

        /// <summary>还原：有记录按记录原样写回；没有记录、而现在是优化后的值，就改回 Windows 默认值。</summary>
        public void Restore(OptimizeItem item)
        {
            Reload();
            var removed = false;
            foreach (var g in Groups(item))
            {
                _backup.TryGetValue(g.Key, out var saved);
                foreach (var s in g.Value)
                {
                    var match = saved?.FirstOrDefault(v => Matches(v, s));
                    if (match != null)
                        Put(s, match);
                    else if (IsOptimized(s))
                        RestoreDefault(s); // 没有记录：只把现在确实是优化值的改回默认，别的账号已经还原过的不再动

                }
                removed |= _backup.Remove(g.Key);
            }
            if (removed)
                SaveBackup();
            if (item.RestoreCommand != null)
                _powercfg(item.RestoreCommand);
        }

        /// <summary>运行系统自带的 powercfg；失败时抛出带原因的异常。</summary>
        internal static void RunPowercfg(string arguments)
        {
            var exe = Path.Combine(Environment.SystemDirectory, "powercfg.exe");
            var info = new ProcessStartInfo(exe, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var process = Process.Start(info))
            {
                var error = process.StandardError.ReadToEndAsync();
                var output = process.StandardOutput.ReadToEnd();
                if (!process.WaitForExit(60000))
                {
                    try { process.Kill(); } catch (Exception) { }
                    throw new InvalidOperationException("powercfg 超时没有完成。");
                }
                if (process.ExitCode != 0)
                {
                    var text = (error.Result + " " + output).Trim();
                    throw new InvalidOperationException(string.IsNullOrEmpty(text) ? "powercfg 执行失败（" + process.ExitCode + "）。" : text);
                }
            }
        }

        private SavedValue Save(OptimizeSetting s)
        {
            var saved = new SavedValue { Hive = s.Hive.ToString(), Path = s.Path, Name = s.Kind == OptimizeValueKind.Key ? "" : s.Name };
            if (s.Kind == OptimizeValueKind.Key)
            {
                saved.Kind = "Key";
                saved.Existed = _registry.KeyExists(s.Hive, s.Path);
                return saved;
            }
            if (_registry.TryGetValue(s.Hive, s.Path, s.Name, out var value, out var kind))
            {
                saved.Existed = true;
                saved.Kind = kind.ToString();
                saved.Data = Encode(value, kind);
            }
            return saved;
        }

        private void Put(OptimizeSetting s, SavedValue saved)
        {
            if (s.Kind == OptimizeValueKind.Key)
            {
                if (!saved.Existed)
                    DeleteCreatedKey(s);
                return;
            }
            if (!saved.Existed || !Enum.TryParse(saved.Kind, out RegistryValueKind kind))
            {
                _registry.DeleteValue(s.Hive, s.Path, s.Name);
                return;
            }
            _registry.SetValue(s.Hive, s.Path, s.Name, Decode(saved.Data, kind), kind);
        }

        private void RestoreDefault(OptimizeSetting s)
        {
            if (s.Kind == OptimizeValueKind.Key)
                DeleteCreatedKey(s);
            else if (s.Default == null)
                _registry.DeleteValue(s.Hive, s.Path, s.Name);
            else if (s.Kind == OptimizeValueKind.DWord)
                _registry.SetValue(s.Hive, s.Path, s.Name, (int)s.Default, RegistryValueKind.DWord);
            else
                _registry.SetValue(s.Hive, s.Path, s.Name, (string)s.Default, RegistryValueKind.String);
        }

        /// <summary>
        /// 删掉 Key 类型建出来的键，再往上删到 DeleteKeyPath 为止，但只删已经空了的键：
        /// 父键原来就有别的内容（值或其他子键）时保留。
        /// </summary>
        private void DeleteCreatedKey(OptimizeSetting s)
        {
            _registry.DeleteKeyTree(s.Hive, s.Path);
            if (string.IsNullOrEmpty(s.DeleteKeyPath))
                return;
            var path = s.Path;
            while (true)
            {
                var cut = path.LastIndexOf('\\');
                if (cut <= 0)
                    return;
                path = path.Substring(0, cut);
                if (path.Length < s.DeleteKeyPath.Length || !_registry.IsKeyEmpty(s.Hive, path))
                    return;
                _registry.DeleteKeyTree(s.Hive, path);
                if (string.Equals(path, s.DeleteKeyPath, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        internal static string Encode(object value, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    return Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    return Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary:
                    return Convert.ToBase64String((byte[])value);
                case RegistryValueKind.MultiString:
                    return JsonSerializer.Serialize((string[])value);
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        internal static object Decode(string data, RegistryValueKind kind)
        {
            switch (kind)
            {
                case RegistryValueKind.DWord:
                    return int.Parse(data, CultureInfo.InvariantCulture);
                case RegistryValueKind.QWord:
                    return long.Parse(data, CultureInfo.InvariantCulture);
                case RegistryValueKind.Binary:
                    return Convert.FromBase64String(data ?? "");
                case RegistryValueKind.MultiString:
                    return JsonSerializer.Deserialize<string[]>(data ?? "[]");
                default:
                    return data ?? "";
            }
        }

        private static Dictionary<string, List<SavedValue>> LoadBackup(string file)
        {
            try
            {
                if (File.Exists(file))
                    return JsonSerializer.Deserialize<Dictionary<string, List<SavedValue>>>(File.ReadAllText(file))
                           ?? new Dictionary<string, List<SavedValue>>();
            }
            catch (Exception)
            {
                // 备份文件坏了：当作没有备份（还原时改回 Windows 默认值）
            }
            return new Dictionary<string, List<SavedValue>>();
        }

        private void SaveBackup()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_backupFile));
            var temp = _backupFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_backup, new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(_backupFile))
                File.Replace(temp, _backupFile, null);
            else
                File.Move(temp, _backupFile);
        }
    }
}

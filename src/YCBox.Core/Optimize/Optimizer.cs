using System;
using System.Collections.Generic;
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
    /// 备份文件放在程序目录，电脑上所有账号共用，所以改“当前用户”设置的项按账号（SID）分开记，
    /// 只改整台电脑设置的项才共用一条记录。
    /// </summary>
    public sealed class Optimizer
    {
        private readonly IRegistryAccess _registry;
        private readonly string _backupFile;
        private readonly string _userId;
        private Dictionary<string, List<SavedValue>> _backup;

        public Optimizer(IRegistryAccess registry = null, string backupFile = null, string userId = null)
        {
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

        /// <summary>备份里的记录名：改当前用户设置的项带上账号 SID。</summary>
        internal string BackupKey(OptimizeItem item) =>
            item.Settings.Any(s => s.Hive == RegistryHive.CurrentUser) ? item.Id + "@" + _userId : item.Id;

        /// <summary>重新读备份文件（同一台电脑上别的账号可能也改过）。</summary>
        public void Reload() => _backup = LoadBackup(_backupFile);

        /// <summary>这一项是 YCBox 优化过、还没还原的。</summary>
        public bool HasBackup(OptimizeItem item) => _backup.ContainsKey(BackupKey(item));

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
            if (s.Kind == OptimizeValueKind.DWord)
                return kind == RegistryValueKind.DWord && Convert.ToInt32(value, CultureInfo.InvariantCulture) == (int)s.Optimized;
            return (kind == RegistryValueKind.String || kind == RegistryValueKind.ExpandString)
                   && string.Equals(Convert.ToString(value, CultureInfo.InvariantCulture), (string)s.Optimized, StringComparison.Ordinal);
        }

        /// <summary>应用：先记下原值（已经记过就不再覆盖，保留最早的原样），再写入优化值。</summary>
        public void Apply(OptimizeItem item)
        {
            Reload();
            var key = BackupKey(item);
            if (!_backup.ContainsKey(key))
            {
                _backup[key] = item.Settings.Select(Save).ToList();
                SaveBackup();
            }
            foreach (var s in item.Settings)
            {
                if (s.Kind == OptimizeValueKind.Key)
                    _registry.SetValue(s.Hive, s.Path, "", "", RegistryValueKind.String);
                else if (s.Kind == OptimizeValueKind.DWord)
                    _registry.SetValue(s.Hive, s.Path, s.Name, (int)s.Optimized, RegistryValueKind.DWord);
                else
                    _registry.SetValue(s.Hive, s.Path, s.Name, (string)s.Optimized, RegistryValueKind.String);
            }
        }

        /// <summary>还原：有记录按记录原样写回，没有就改回 Windows 默认值。</summary>
        public void Restore(OptimizeItem item)
        {
            Reload();
            var key = BackupKey(item);
            if (_backup.TryGetValue(key, out var saved))
            {
                foreach (var s in item.Settings)
                {
                    var match = saved.FirstOrDefault(v => v.Hive == s.Hive.ToString()
                                                          && string.Equals(v.Path, s.Path, StringComparison.OrdinalIgnoreCase)
                                                          && string.Equals(v.Name ?? "", s.Kind == OptimizeValueKind.Key ? "" : s.Name ?? "", StringComparison.OrdinalIgnoreCase));
                    if (match == null)
                        RestoreDefault(s);
                    else
                        Put(s, match);
                }
                _backup.Remove(key);
                SaveBackup();
                return;
            }
            foreach (var s in item.Settings)
                RestoreDefault(s);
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
                    _registry.DeleteKeyTree(s.Hive, s.DeleteKeyPath ?? s.Path);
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
                _registry.DeleteKeyTree(s.Hive, s.DeleteKeyPath ?? s.Path);
            else if (s.Default == null)
                _registry.DeleteValue(s.Hive, s.Path, s.Name);
            else if (s.Kind == OptimizeValueKind.DWord)
                _registry.SetValue(s.Hive, s.Path, s.Name, (int)s.Default, RegistryValueKind.DWord);
            else
                _registry.SetValue(s.Hive, s.Path, s.Name, (string)s.Default, RegistryValueKind.String);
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

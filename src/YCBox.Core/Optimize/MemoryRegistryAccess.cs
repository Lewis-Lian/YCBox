using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace YCBox.Core.Optimize
{
    /// <summary>内存里的假注册表：单元测试和界面截图用，不碰真系统。</summary>
    public sealed class MemoryRegistryAccess : IRegistryAccess
    {
        private readonly Dictionary<string, Dictionary<string, KeyValuePair<object, RegistryValueKind>>> _keys =
            new Dictionary<string, Dictionary<string, KeyValuePair<object, RegistryValueKind>>>(StringComparer.OrdinalIgnoreCase);

        private static string K(RegistryHive hive, string path) => hive + "\\" + path.Trim('\\');

        public bool TryGetValue(RegistryHive hive, string path, string name, out object value, out RegistryValueKind kind)
        {
            value = null;
            kind = RegistryValueKind.Unknown;
            if (!_keys.TryGetValue(K(hive, path), out var values) || !values.TryGetValue(name ?? "", out var v))
                return false;
            value = v.Key;
            kind = v.Value;
            return true;
        }

        public void SetValue(RegistryHive hive, string path, string name, object value, RegistryValueKind kind)
        {
            var key = K(hive, path);
            if (!_keys.TryGetValue(key, out var values))
                _keys[key] = values = new Dictionary<string, KeyValuePair<object, RegistryValueKind>>(StringComparer.OrdinalIgnoreCase);
            values[name ?? ""] = new KeyValuePair<object, RegistryValueKind>(value, kind);
        }

        public void DeleteValue(RegistryHive hive, string path, string name)
        {
            if (_keys.TryGetValue(K(hive, path), out var values))
                values.Remove(name ?? "");
        }

        public bool KeyExists(RegistryHive hive, string path) => _keys.ContainsKey(K(hive, path));

        /// <summary>建一个空键（测试用）。</summary>
        public void CreateKey(RegistryHive hive, string path)
        {
            var key = K(hive, path);
            if (!_keys.ContainsKey(key))
                _keys[key] = new Dictionary<string, KeyValuePair<object, RegistryValueKind>>(StringComparer.OrdinalIgnoreCase);
        }

        public bool IsKeyEmpty(RegistryHive hive, string path)
        {
            var key = K(hive, path);
            return _keys.TryGetValue(key, out var values) && values.Count == 0
                   && !_keys.Keys.Any(k => k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase));
        }

        public void DeleteKeyTree(RegistryHive hive, string path)
        {
            var key = K(hive, path);
            foreach (var k in _keys.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
                _keys.Remove(k);
        }
    }
}

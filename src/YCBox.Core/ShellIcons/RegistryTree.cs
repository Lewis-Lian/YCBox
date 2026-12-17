using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace YCBox.Core.ShellIcons
{
    /// <summary>注册表项的完整快照（值 + 子项），用来备份后整体删除、再原样恢复。</summary>
    public sealed class RegistryTreeNode
    {
        public string Name { get; set; }
        public List<RegistryValueData> Values { get; set; } = new List<RegistryValueData>();
        public List<RegistryTreeNode> Children { get; set; } = new List<RegistryTreeNode>();

        public static RegistryTreeNode Capture(RegistryKey key, string name)
        {
            var node = new RegistryTreeNode { Name = name };
            foreach (var valueName in key.GetValueNames())
                node.Values.Add(RegistryValueData.Read(key, valueName));
            foreach (var childName in key.GetSubKeyNames())
            {
                using (var child = key.OpenSubKey(childName))
                {
                    if (child != null)
                        node.Children.Add(Capture(child, childName));
                }
            }
            return node;
        }

        /// <summary>在 parent 下按快照重建（已有的值会被覆盖）。</summary>
        public void Restore(RegistryKey parent)
        {
            using (var key = parent.CreateSubKey(Name, true))
            {
                foreach (var value in Values)
                    value.Write(key);
                foreach (var child in Children)
                    child.Restore(key);
            }
        }
    }

    /// <summary>一个注册表值：类型 + 数据（按类型存成字符串、数字、字符串数组或 Base64）。</summary>
    public sealed class RegistryValueData
    {
        public string Name { get; set; }
        public string Kind { get; set; }
        public string Text { get; set; }
        public long Number { get; set; }
        public string[] Lines { get; set; }
        public string Bytes { get; set; }

        public static RegistryValueData Read(RegistryKey key, string name)
        {
            var kind = key.GetValueKind(name);
            // 不展开 %变量%：恢复时要和原来一模一样
            var raw = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            var data = new RegistryValueData { Name = name, Kind = kind.ToString() };
            switch (kind)
            {
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    data.Text = raw as string ?? "";
                    break;
                case RegistryValueKind.DWord:
                    data.Number = unchecked((uint)(int)raw);
                    break;
                case RegistryValueKind.QWord:
                    data.Number = (long)raw;
                    break;
                case RegistryValueKind.MultiString:
                    data.Lines = raw as string[] ?? new string[0];
                    break;
                default:
                    data.Kind = RegistryValueKind.Binary.ToString();
                    data.Bytes = Convert.ToBase64String(raw as byte[] ?? new byte[0]);
                    break;
            }
            return data;
        }

        public void Write(RegistryKey key)
        {
            if (!Enum.TryParse<RegistryValueKind>(Kind, out var kind))
                kind = RegistryValueKind.Binary;
            switch (kind)
            {
                case RegistryValueKind.String:
                case RegistryValueKind.ExpandString:
                    key.SetValue(Name, Text ?? "", kind);
                    break;
                case RegistryValueKind.DWord:
                    key.SetValue(Name, unchecked((int)(uint)Number), kind);
                    break;
                case RegistryValueKind.QWord:
                    key.SetValue(Name, Number, kind);
                    break;
                case RegistryValueKind.MultiString:
                    key.SetValue(Name, Lines ?? new string[0], kind);
                    break;
                default:
                    key.SetValue(Name, string.IsNullOrEmpty(Bytes) ? new byte[0] : Convert.FromBase64String(Bytes), RegistryValueKind.Binary);
                    break;
            }
        }
    }
}

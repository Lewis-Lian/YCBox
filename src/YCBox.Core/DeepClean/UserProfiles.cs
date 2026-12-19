using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace YCBox.Core.DeepClean
{
    /// <summary>这台电脑上的一个 Windows 账户（有自己的用户文件夹）。</summary>
    public sealed class UserProfile
    {
        public UserProfile(string sid, string name, string path, DateTime? lastUse, bool isCurrent)
        {
            Sid = sid;
            Name = name;
            Path = path;
            LastUse = lastUse;
            IsCurrent = isCurrent;
        }

        public string Sid { get; }

        /// <summary>用户文件夹的名字，通常就是账户名。</summary>
        public string Name { get; }

        /// <summary>用户文件夹，如 C:\Users\张三。</summary>
        public string Path { get; }

        /// <summary>上次登录或注销的时间，查不到为 null。</summary>
        public DateTime? LastUse { get; }

        /// <summary>YCBox 正以这个账户运行。</summary>
        public bool IsCurrent { get; }

        /// <summary>超过半年没登录。</summary>
        public bool IsDormant(DateTime now) => !IsCurrent && LastUse.HasValue && now - LastUse.Value > UserProfiles.DormantAfter;
    }

    /// <summary>列出本机所有账户的用户文件夹（读 ProfileList，不只是当前登录的账户）。</summary>
    public static class UserProfiles
    {
        internal static readonly TimeSpan DormantAfter = TimeSpan.FromDays(180);
        private const string ProfileListKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

        public static List<UserProfile> Load()
        {
            var result = new List<UserProfile>();
            string current = null;
            try
            {
                using (var id = WindowsIdentity.GetCurrent())
                    current = id.User?.Value;
            }
            catch (Exception)
            {
            }
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var list = hklm.OpenSubKey(ProfileListKey))
                {
                    if (list == null)
                        return result;
                    foreach (var sid in list.GetSubKeyNames())
                    {
                        // 本机账户和域账户是 S-1-5-21-…，微软/Azure AD 账户是 S-1-12-1-…；SYSTEM、LOCAL SERVICE 这些跳过
                        if (!sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.StartsWith("S-1-12-1-", StringComparison.Ordinal))
                            continue;
                        if (sid.EndsWith(".bak", StringComparison.OrdinalIgnoreCase))
                            continue;
                        try
                        {
                            using (var key = list.OpenSubKey(sid))
                            {
                                var raw = key?.GetValue("ProfileImagePath") as string;
                                if (string.IsNullOrEmpty(raw))
                                    continue;
                                var path = Environment.ExpandEnvironmentVariables(raw).TrimEnd('\\');
                                if (!Directory.Exists(path))
                                    continue;
                                var lastUse = Latest(
                                    FileTime(key.GetValue("LocalProfileLoadTimeHigh"), key.GetValue("LocalProfileLoadTimeLow")),
                                    FileTime(key.GetValue("LocalProfileUnloadTimeHigh"), key.GetValue("LocalProfileUnloadTimeLow")),
                                    HiveTime(path));
                                result.Add(new UserProfile(sid, System.IO.Path.GetFileName(path), path, lastUse,
                                    string.Equals(sid, current, StringComparison.OrdinalIgnoreCase)));
                            }
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
            }
            catch (Exception)
            {
            }
            result.Sort((a, b) => a.IsCurrent != b.IsCurrent ? (a.IsCurrent ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return result;
        }

        /// <summary>“3 年没登录”“8 个月没登录”。</summary>
        public static string IdleText(DateTime lastUse, DateTime now)
        {
            var days = (now - lastUse).TotalDays;
            if (days >= 365)
                return (int)(days / 365) + " 年没登录";
            return Math.Max(1, (int)(days / 30)) + " 个月没登录";
        }

        internal static DateTime? FileTime(object high, object low)
        {
            if (!(high is int h) || !(low is int l))
                return null;
            var ticks = ((long)(uint)h << 32) | (uint)l;
            if (ticks <= 0)
                return null;
            try
            {
                return DateTime.FromFileTime(ticks);
            }
            catch (ArgumentOutOfRangeException)
            {
                return null;
            }
        }

        private static DateTime? HiveTime(string profile)
        {
            try
            {
                var hive = System.IO.Path.Combine(profile, "NTUSER.DAT");
                return File.Exists(hive) ? File.GetLastWriteTime(hive) : (DateTime?)null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        internal static DateTime? Latest(params DateTime?[] times)
        {
            DateTime? best = null;
            foreach (var t in times)
            {
                // 2000 年以前或者在未来的时间是坏数据
                if (t.HasValue && t.Value.Year >= 2000 && t.Value < DateTime.Now.AddDays(1) && (!best.HasValue || t.Value > best.Value))
                    best = t;
            }
            return best;
        }
    }
}

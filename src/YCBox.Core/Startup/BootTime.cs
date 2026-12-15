using System;
using System.Diagnostics.Eventing.Reader;
using System.Text.RegularExpressions;

namespace YCBox.Core.Startup
{
    /// <summary>最近一次开机用时（Windows 自己记录在“诊断-性能”日志里，Win7 起都有）。</summary>
    public sealed class BootTime
    {
        /// <summary>从按下电源到桌面空闲下来的时间，包括启动项拖慢的部分。</summary>
        public TimeSpan Duration { get; private set; }

        /// <summary>这次开机发生的时间。</summary>
        public DateTime When { get; private set; }

        /// <summary>读不到（日志被关闭、没有权限、还没记录过）时返回 null。</summary>
        public static BootTime ReadLatest()
        {
            try
            {
                var query = new EventLogQuery("Microsoft-Windows-Diagnostics-Performance/Operational", PathType.LogName, "*[System[(EventID=100)]]")
                {
                    ReverseDirection = true,
                };
                using (var reader = new EventLogReader(query))
                using (var record = reader.ReadEvent())
                {
                    if (record == null)
                        return null;
                    var match = Regex.Match(record.ToXml(), @"<Data Name=['""]BootTime['""]>(\d+)</Data>");
                    if (!match.Success)
                        return null;
                    var ms = long.Parse(match.Groups[1].Value);
                    if (ms <= 0 || ms > 3600 * 1000L)
                        return null;
                    return new BootTime
                    {
                        Duration = TimeSpan.FromMilliseconds(ms),
                        When = record.TimeCreated ?? DateTime.Now,
                    };
                }
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}

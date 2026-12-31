using System;

namespace YCBox.Core
{
    /// <summary>
    /// 限流的进度：两次汇报之间至少隔一段时间，中间的丢掉。
    /// 清理时每删一个文件都会汇报，几万个文件全送到界面会让窗口卡住。只在一个线程上用。
    /// </summary>
    internal sealed class ThrottledProgress : IProgress<string>
    {
        private readonly IProgress<string> _inner;
        private readonly int _intervalMs;
        private readonly Func<int> _clock;
        private int? _last;

        public ThrottledProgress(IProgress<string> inner, int intervalMs = 100, Func<int> clock = null)
        {
            _inner = inner;
            _intervalMs = intervalMs;
            _clock = clock ?? (() => Environment.TickCount);
        }

        public void Report(string value)
        {
            if (_inner == null)
                return;
            var now = _clock();
            // TickCount 约 25 天会从头来，用不检查溢出的减法
            if (_last.HasValue && unchecked(now - _last.Value) < _intervalMs)
                return;
            _last = now;
            _inner.Report(value);
        }
    }
}

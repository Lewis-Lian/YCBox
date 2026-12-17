using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace YCBox.App.Infrastructure
{
    /// <summary>对话框的图标和语气。</summary>
    public enum DialogKind
    {
        /// <summary>普通说明（蓝色圆圈 i）。</summary>
        Info,
        /// <summary>要你确认的操作（蓝色圆圈 ?）。</summary>
        Question,
        /// <summary>有风险、要看清楚再点（琥珀色圆圈 !）。</summary>
        Warning,
        /// <summary>出错了（琥珀色圆圈 ×）。</summary>
        Error,
    }

    /// <summary>
    /// 软件自己的对话框（代替系统原生的 MessageBox）：盖在主窗口上，样式和其他页面一致，Win7 到 Win11 一样。
    /// 主窗口还没出来时（例如启动前的更新安装）退回系统对话框。
    /// </summary>
    public sealed class Dialog : ObservableObject
    {
        public static Dialog Current { get; } = new Dialog();

        private readonly Queue<Pending> _queue = new Queue<Pending>();
        private Pending _shown;

        private Dialog()
        {
            PrimaryCommand = new RelayCommand(_ => Close(true));
            CancelCommand = new RelayCommand(_ => Close(false));
        }

        private sealed class Pending
        {
            public string Title;
            public string Message;
            public string Detail;
            public string PrimaryText;
            public string CancelText;
            public DialogKind Kind;
            public bool Danger;
            public TaskCompletionSource<bool> Result;
        }

        /// <summary>主窗口已经显示，可以用软件自己的对话框。</summary>
        public static bool HostReady { get; set; }

        // ---- 调用 ----

        /// <summary>问一句，点主按钮返回 true，点取消、按 Esc 返回 false。</summary>
        /// <param name="danger">删除这类不能撤销的操作：确认按钮用琥珀色字的普通按钮，蓝色主按钮给“取消”，回车默认取消。</param>
        public static Task<bool> ConfirmAsync(string title, string message, string primaryText = "确定", string cancelText = "取消",
            DialogKind kind = DialogKind.Question, bool danger = false, string detail = null)
        {
            return Current.Enqueue(new Pending
            {
                Title = title, Message = message, Detail = detail, PrimaryText = primaryText, CancelText = cancelText,
                Kind = kind, Danger = danger,
            });
        }

        /// <summary>只有一个“知道了”按钮的提示。</summary>
        public static Task AlertAsync(string title, string message, DialogKind kind = DialogKind.Info, string detail = null)
        {
            return Current.Enqueue(new Pending { Title = title, Message = message, Detail = detail, PrimaryText = "知道了", Kind = kind });
        }

        private Task<bool> Enqueue(Pending p)
        {
            p.Result = new TaskCompletionSource<bool>();
            if (!HostReady)
            {
                p.Result.SetResult(Native(p));
                return p.Result.Task;
            }
            _queue.Enqueue(p);
            if (_shown == null)
                ShowNext();
            return p.Result.Task;
        }

        private static bool Native(Pending p)
        {
            var image = p.Kind == DialogKind.Error ? MessageBoxImage.Error
                : p.Kind == DialogKind.Warning ? MessageBoxImage.Warning
                : p.Kind == DialogKind.Question ? MessageBoxImage.Question
                : MessageBoxImage.Information;
            var text = p.Message + (string.IsNullOrEmpty(p.Detail) ? "" : "\n\n" + p.Detail);
            if (p.CancelText == null)
            {
                MessageBox.Show(text, p.Title, MessageBoxButton.OK, image);
                return true;
            }
            return MessageBox.Show(text, p.Title, MessageBoxButton.YesNo, image, p.Danger ? MessageBoxResult.No : MessageBoxResult.Yes) == MessageBoxResult.Yes;
        }

        private void ShowNext()
        {
            _shown = _queue.Count > 0 ? _queue.Dequeue() : null;
            foreach (var name in new[]
                     {
                         nameof(IsOpen), nameof(Title), nameof(Message), nameof(Detail), nameof(HasDetail), nameof(PrimaryText), nameof(CancelText),
                         nameof(HasCancel), nameof(ShowCancel), nameof(IsDanger), nameof(IsNormal), nameof(IsWarning), nameof(IconData),
                     })
                OnPropertyChanged(name);
            CommandManager.InvalidateRequerySuggested();
        }

        private void Close(bool ok)
        {
            var p = _shown;
            if (p == null)
                return;
            ShowNext();
            p.Result.TrySetResult(ok);
        }

        // ---- 绑定 ----

        public bool IsOpen => _shown != null;
        public string Title => _shown?.Title;
        public string Message => _shown?.Message;

        /// <summary>灰色小字的补充（路径、清单等），可以没有。</summary>
        public string Detail => _shown?.Detail;
        public bool HasDetail => !string.IsNullOrEmpty(_shown?.Detail);

        public string PrimaryText => _shown?.PrimaryText;
        public string CancelText => _shown?.CancelText;
        public bool HasCancel => _shown?.CancelText != null;

        /// <summary>危险操作：确认按钮是琥珀色字的普通按钮。</summary>
        public bool IsDanger => _shown != null && _shown.Danger && _shown.CancelText != null;
        public bool IsNormal => !IsDanger;
        public bool ShowCancel => HasCancel && IsNormal;

        public bool IsWarning => _shown != null && (_shown.Kind == DialogKind.Warning || _shown.Kind == DialogKind.Error);

        /// <summary>圆圈里的符号（24×24 坐标）。</summary>
        public string IconData
        {
            get
            {
                switch (_shown?.Kind)
                {
                    case DialogKind.Question: return "M 9.3,9.6 A 2.8,2.8 0 1 1 13.6,12 C 12.6,12.6 12,13.2 12,14.3 M 12,17.2 V 17.4";
                    case DialogKind.Warning: return "M 12,7 V 13.6 M 12,16.8 V 17";
                    case DialogKind.Error: return "M 8.8,8.8 L 15.2,15.2 M 15.2,8.8 L 8.8,15.2";
                    default: return "M 12,10.8 V 16.8 M 12,7.4 V 7.6";
                }
            }
        }

        public ICommand PrimaryCommand { get; }
        public ICommand CancelCommand { get; }

        /// <summary>Esc：有取消就取消，只有一个按钮就关掉。</summary>
        internal void Escape() => Close(!HasCancel);
    }
}

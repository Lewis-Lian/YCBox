using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Rogue;

namespace YCBox.App.ViewModels
{
    /// <summary>
    /// 流氓软件克星的厂商规则：“流氓软件”“右键菜单”两页共用一份，所以只有一个实例（Shared）。
    /// 显示现在用的规则版本，“更新规则”从上游获取最新规则；更新后通知两页（Updated）。
    /// </summary>
    public sealed class RogueRulesViewModel : ObservableObject
    {
        public static RogueRulesViewModel Shared { get; } = new RogueRulesViewModel();

        private RogueRuleSource _source;
        private bool _updating;
        private string _resultText;
        private bool _resultIsWarning;

        private RogueRulesViewModel()
        {
            UpdateCommand = new AsyncCommand(UpdateAsync, () => !_updating && !IsPageBusy());
            DismissCommand = new RelayCommand(_ => ResultText = null);

            // 加载下载过的规则要跑一遍检查（一两秒），放到后台；界面启动时先显示随程序发布的版本
            if (Application.Current != null && !Capture.CaptureMode.IsActive)
                Task.Run(() => RogueRules.EnsureLoaded()).ContinueWith(_ =>
                {
                    _source = RogueRules.Current;
                    OnSourceChanged();
                    if (RogueRules.LoadProblem != null)
                        ShowResult(RogueRules.LoadProblem, true);
                }, TaskScheduler.FromCurrentSynchronizationContext());
        }

        /// <summary>扫描、清理、读取右键菜单时不要换规则：两页把自己的忙碌状态告诉这里。</summary>
        public Func<bool> IsPageBusy { get; set; } = () => false;

        /// <summary>规则换了（参数是给用户看的结果）。</summary>
        public event EventHandler Updated;

        public ICommand UpdateCommand { get; }
        public ICommand DismissCommand { get; }

        public bool IsUpdating => _updating;

        public string SourceText
        {
            get
            {
                if (_updating)
                    return "正在获取最新规则…";
                var source = _source;
                if (source == null)
                    return "规则 v" + RogueRules.BundledVersion + " · " + RogueRules.BundledDate.LocalDateTime.ToString("yyyy-MM-dd");
                return "规则 " + (source.Version != null ? "v" + source.Version + " · " : "") + source.Date.LocalDateTime.ToString("yyyy-MM-dd") +
                       (source.IsDownloaded ? "（已更新）" : "");
            }
        }

        public string SourceToolTip
        {
            get
            {
                var commit = _source?.Commit ?? RogueRules.BundledCommit;
                return "规则来自流氓软件克星（github.com/" + RogueRuleUpdater.Repository + "，MIT），提交 " +
                       (commit.Length > 7 ? commit.Substring(0, 7) : commit) + "。\n" +
                       "“流氓软件”和“右键菜单”页共用。";
            }
        }

        /// <summary>上次更新的结果（或加载规则时的问题）；没有是 null。</summary>
        public string ResultText
        {
            get => _resultText;
            private set
            {
                if (SetProperty(ref _resultText, value))
                    OnPropertyChanged(nameof(HasResult));
            }
        }

        public bool HasResult => !string.IsNullOrEmpty(_resultText);

        public bool ResultIsWarning
        {
            get => _resultIsWarning;
            private set => SetProperty(ref _resultIsWarning, value);
        }

        private void ShowResult(string text, bool warning)
        {
            ResultIsWarning = warning;
            ResultText = text;
        }

        private void OnSourceChanged()
        {
            OnPropertyChanged(nameof(SourceText));
            OnPropertyChanged(nameof(SourceToolTip));
            OnPropertyChanged(nameof(IsUpdating));
            CommandManager.InvalidateRequerySuggested();
        }

        /// <summary>更新规则，返回是否成功（已是最新也算）。</summary>
        internal async Task<bool> UpdateAsync()
        {
            _updating = true;
            ResultText = null;
            OnSourceChanged();
            RogueRuleUpdateResult result = null;
            try
            {
                result = await Task.Run(() => RogueRuleUpdater.UpdateAsync());
            }
            catch (Exception ex)
            {
                if (ex is AggregateException agg && agg.InnerException != null)
                    ex = agg.InnerException;
                ShowResult("没能更新规则：" + (ex is System.IO.InvalidDataException ? ex.Message
                    : ex is TaskCanceledException ? "连接 GitHub 超时，请检查网络后重试。"
                    : ex is System.Net.Http.HttpRequestException ? "连不上 GitHub，请检查网络后重试。"
                    : ex.Message), true);
            }
            finally
            {
                _updating = false;
                _source = RogueRules.Current;
                OnSourceChanged();
            }
            if (result == null)
                return false;
            if (result.UpToDate)
            {
                ShowResult("规则已是最新（" + SourceText.Replace("（已更新）", "") + "）。", false);
                return true;
            }
            ShowResult(Describe(result), false);
            Updated?.Invoke(this, EventArgs.Empty);
            return true;
        }

        internal static string Describe(RogueRuleUpdateResult result)
        {
            var text = "规则已更新到 " + (result.Source.Version != null ? "v" + result.Source.Version + "（" : "") +
                       result.Source.Date.LocalDateTime.ToString("yyyy-MM-dd") + (result.Source.Version != null ? "）" : "") +
                       "：" + result.RuleCount + " 类厂商、" + result.PatternCount + " 个关键词";
            if (result.AddedPatterns == 0 && result.AddedVendors.Count == 0)
                return text + "，识别规则没有变化。";
            text += "，新增 " + result.AddedPatterns + " 个关键词";
            if (result.AddedVendors.Count > 0)
                text += "（新厂商：" + string.Join("、", result.AddedVendors.Take(5)) + "）";
            return text + "。重新扫描后生效。";
        }

        // ---- 截图模式 ----

        internal void ShowPreview(RogueRuleSource source, string result, bool warning)
        {
            _source = source;
            OnSourceChanged();
            if (result == null)
                ResultText = null;
            else
                ShowResult(result, warning);
        }
    }
}

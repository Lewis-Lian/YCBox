using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Printing;

namespace YCBox.App.ViewModels
{
    /// <summary>打印修复里的一项。</summary>
    public sealed class PrinterFixItemViewModel : ObservableObject
    {
        private readonly Action _changed;
        private bool _isChecked;
        private bool? _previewApplied;

        internal PrinterFixItemViewModel(PrinterFix fix, Action changed)
        {
            Fix = fix;
            _changed = changed;
            _isChecked = fix.Id == PrinterFixes.SpoolerId;
        }

        internal PrinterFix Fix { get; }

        public string Title => Fix.Title;
        public string Description => Fix.Description;
        public string Code => Fix.Code;
        public bool HasCode => Fix.Code != null;
        public string Risk => Fix.Risk;
        public bool HasRisk => Fix.Risk != null;
        public bool IsApplicable => Fix.IsApplicable;

        public bool IsChecked
        {
            get => _isChecked && IsApplicable;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    _changed();
            }
        }

        private bool IsApplied => _previewApplied ?? Fix.IsApplied;

        /// <summary>右边的状态：本机不需要 / 本机已改过。</summary>
        public string State => !IsApplicable ? "本机不需要" : IsApplied ? "本机已改过" : null;
        public bool HasState => State != null;
        public string StateToolTip => Fix.NotApplicable ?? "这台电脑已经是修复后的设置";

        internal void Refresh()
        {
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(HasState));
            OnPropertyChanged(nameof(IsChecked));
        }

        internal void ShowPreview(bool applied, bool isChecked)
        {
            _previewApplied = applied;
            _isChecked = isChecked;
            Refresh();
        }
    }

    /// <summary>按“在哪台电脑上做”分的一组。</summary>
    public sealed class PrinterFixGroupViewModel
    {
        public string Title { get; internal set; }
        public string Subtitle { get; internal set; }
        public string Badge { get; internal set; }
        public IReadOnlyList<PrinterFixItemViewModel> Items { get; internal set; }
    }

    /// <summary>打印修复页：共享打印机常见报错的修复，改前备份、可以还原。</summary>
    public sealed class PrinterFixViewModel : ObservableObject
    {
        private bool _busy;
        private string _result;
        private bool _resultGood;
        private bool _loaded;
        private bool? _previewBackup;

        public PrinterFixViewModel()
        {
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !_busy && SelectedCount > 0);
            RestoreCommand = new AsyncCommand(RestoreAsync, () => !_busy && HasBackup);
        }

        public ObservableCollection<PrinterFixGroupViewModel> Groups { get; } = new ObservableCollection<PrinterFixGroupViewModel>();

        private IEnumerable<PrinterFixItemViewModel> Items => Groups.SelectMany(g => g.Items);

        public ICommand ApplyCommand { get; }
        public ICommand RestoreCommand { get; }

        internal void OnShown()
        {
            if (!_loaded)
            {
                _loaded = true;
                Load();
                return;
            }
            foreach (var item in Items)
                item.Refresh();
            Raise();
        }

        private void Load()
        {
            Groups.Clear();
            var all = PrinterFixes.All().Select(f => new PrinterFixItemViewModel(f, Raise)).ToList();
            Groups.Add(new PrinterFixGroupViewModel
            {
                Title = "先试这个", Badge = "两台电脑都可以",
                Subtitle = "不改任何安全设置，打印出问题时都可以先做一次。",
                Items = all.Where(i => i.Fix.Side == PrinterSide.Any).ToList(),
            });
            Groups.Add(new PrinterFixGroupViewModel
            {
                Title = "共享打印机的电脑", Badge = "打印机接在这台电脑上",
                Subtitle = "别的电脑连过来报错时，在接着打印机、开了共享的那台电脑上做。",
                Items = all.Where(i => i.Fix.Side == PrinterSide.Host).ToList(),
            });
            Groups.Add(new PrinterFixGroupViewModel
            {
                Title = "连接打印机的电脑", Badge = "要用别人共享的打印机",
                Subtitle = "添加共享打印机时报错，在点“添加打印机”的这台电脑上做。",
                Items = all.Where(i => i.Fix.Side == PrinterSide.Client).ToList(),
            });
            Raise();
        }

        private void Raise()
        {
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(ApplyText));
            OnPropertyChanged(nameof(SelectionText));
            OnPropertyChanged(nameof(HasBackup));
            CommandManager.InvalidateRequerySuggested();
        }

        public int SelectedCount => Items.Count(i => i.IsChecked);

        public string ApplyText => _busy ? "正在修复…" : SelectedCount > 0 ? "修复选中的 " + SelectedCount + " 项" : "修复";

        public string SelectionText
        {
            get
            {
                var risky = Items.Count(i => i.IsChecked && i.HasRisk);
                if (SelectedCount == 0)
                    return "按报错代码勾选要做的项。";
                return "已选 " + SelectedCount + " 项" + (risky > 0 ? "，其中 " + risky + " 项会降低安全性" : "") + "。打印服务会重启一下。";
            }
        }

        public bool HasBackup => _previewBackup ?? PrinterFixes.HasBackup;

        public string Result
        {
            get => _result;
            private set
            {
                if (SetProperty(ref _result, value))
                    OnPropertyChanged(nameof(HasResult));
            }
        }

        public bool HasResult => !string.IsNullOrEmpty(Result);

        public bool ResultGood
        {
            get => _resultGood;
            private set => SetProperty(ref _resultGood, value);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            Raise();
        }

        private async Task ApplyAsync()
        {
            var chosen = Items.Where(i => i.IsChecked).ToList();
            var risky = chosen.Where(i => i.HasRisk).ToList();
            var ask = "要做这几项吗？\n\n" + string.Join("\n", chosen.Select(i => "· " + i.Title));
            if (risky.Count > 0)
                ask += "\n\n注意：\n" + string.Join("\n", risky.Select(i => "· " + i.Risk)) +
                       "\n\n改之前会记下原来的设置，之后可以点“还原”改回去。";
            ask += "\n\n打印服务会重启一下，正在打印的任务会中断。";
            if (MessageBox.Show(ask, "打印修复", MessageBoxButton.YesNo, risky.Count > 0 ? MessageBoxImage.Warning : MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            SetBusy(true);
            Result = null;
            try
            {
                var results = await Task.Run(() => PrinterFixes.Apply(chosen.Select(i => i.Fix)));
                var failed = results.Where(r => r.Value != null).ToList();
                ResultGood = failed.Count == 0;
                Result = failed.Count == 0
                    ? "已完成 " + results.Count + " 项。再试一次连接或打印；还不行的话重启一下电脑，并确认两台电脑都做了各自那一侧的修复。"
                    : "有 " + failed.Count + " 项没做成：" + string.Join("；", failed.Select(r => r.Key.Title + "（" + r.Value + "）"));
            }
            catch (Exception ex)
            {
                ResultGood = false;
                Result = "修复时出错：" + ex.Message;
            }
            finally
            {
                foreach (var item in Items)
                {
                    item.IsChecked = false;
                    item.Refresh();
                }
                SetBusy(false);
            }
        }

        private async Task RestoreAsync()
        {
            if (MessageBox.Show("把 YCBox 改过的打印设置全部改回原来的值吗？打印服务会重启一下。", "还原打印设置",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes) != MessageBoxResult.Yes)
                return;
            SetBusy(true);
            try
            {
                var error = await Task.Run(() => PrinterFixes.Restore());
                ResultGood = error == null;
                Result = error == null ? "已还原成原来的设置。" : "有的没能还原：" + error.Replace("\n", "；");
            }
            catch (Exception ex)
            {
                ResultGood = false;
                Result = "还原时出错：" + ex.Message;
            }
            finally
            {
                foreach (var item in Items)
                    item.Refresh();
                SetBusy(false);
            }
        }

        /// <summary>截图用。</summary>
        internal void ShowPreview(string result = null, bool good = true)
        {
            if (!_loaded)
            {
                _loaded = true;
                Load();
            }
            var items = Items.ToList();
            for (var i = 0; i < items.Count; i++)
                items[i].ShowPreview(applied: i == 3, isChecked: i == 0 || i == 1);
            _previewBackup = true;
            ResultGood = good;
            Result = result;
            Raise();
        }
    }
}

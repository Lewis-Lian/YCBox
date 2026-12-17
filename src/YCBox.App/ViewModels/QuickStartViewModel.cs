using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using YCBox.App.Infrastructure;

namespace YCBox.App.ViewModels
{
    /// <summary>快速开始顶部的步骤条里的一步。</summary>
    public sealed class QuickStepViewModel : ObservableObject
    {
        private bool _isCurrent;
        private bool _isDone;

        public QuickStepViewModel(int number, string title)
        {
            Number = number;
            Title = title;
        }

        public int Number { get; }
        public string Title { get; }
        public bool IsFirst => Number == 1;

        public bool IsCurrent
        {
            get => _isCurrent;
            set => SetProperty(ref _isCurrent, value);
        }

        public bool IsDone
        {
            get => _isDone;
            set => SetProperty(ref _isDone, value);
        }
    }

    /// <summary>
    /// 快速开始：给不熟悉电脑的用户一步一步做完 ① 清理垃圾文件 ② 清除流氓软件。
    /// 每一步都只默认勾选没有风险的项目（垃圾清理页的“可以放心清理”、流氓软件的低风险项目），
    /// 动手前照样弹出确认；每一步都可以跳过。扫描和清理直接用那两页的逻辑，结果两边是同一份。
    /// </summary>
    public sealed class QuickStartViewModel : ObservableObject
    {
        public const int WelcomeStep = 0;
        public const int JunkStep = 1;
        public const int RogueStep = 2;
        public const int FinishStep = 3;

        private readonly MainViewModel _main;
        private int _step;
        private bool _rogueScanned;
        private string _junkResult;
        private string _rogueResult;

        public QuickStartViewModel(MainViewModel main)
        {
            _main = main;
            Steps = new[]
            {
                new QuickStepViewModel(1, "清理垃圾文件"),
                new QuickStepViewModel(2, "清除流氓软件"),
                new QuickStepViewModel(3, "完成"),
            };

            StartCommand = new RelayCommand(_ => GoTo(JunkStep), _ => !IsBusy);
            NextCommand = new RelayCommand(_ => GoTo(_step + 1), _ => !IsBusy && _step > WelcomeStep && _step < FinishStep);
            RestartCommand = new RelayCommand(_ => Restart(), _ => !IsBusy);
            JunkScanCommand = new AsyncCommand(() => _main.ScanForQuickStartAsync(), () => !IsBusy);
            JunkCleanCommand = new AsyncCommand(CleanJunkAsync, () => !IsBusy && _main.SelectedCount > 0);
            RogueScanCommand = new AsyncCommand(ScanRogueAsync, () => !IsBusy);
            RogueCleanCommand = new AsyncCommand(CleanRogueAsync, () => !IsBusy && RogueSelectedCount > 0);
            OpenPageCommand = new RelayCommand(p => _main.OpenPage(int.Parse((string)p)), _ => !IsBusy);

            _main.PropertyChanged += Main_PropertyChanged;
            Rogue.PropertyChanged += Rogue_PropertyChanged;
            UpdateSteps();
        }

        public MainViewModel Main => _main;
        private RogueViewModel Rogue => _main.Rogue;

        public IReadOnlyList<QuickStepViewModel> Steps { get; }

        public ICommand StartCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand RestartCommand { get; }
        public ICommand JunkScanCommand { get; }
        public ICommand JunkCleanCommand { get; }
        public ICommand RogueScanCommand { get; }
        public ICommand RogueCleanCommand { get; }

        /// <summary>参数是 AppSettings.StartPage 的页面编号（字符串）：1 空间分析、2 启动项、3 软件卸载、5 流氓软件…</summary>
        public ICommand OpenPageCommand { get; }

        public bool IsBusy => _main.IsBusy || Rogue.IsBusy;

        // ---- 第几步 ----

        public bool IsWelcome => _step == WelcomeStep;
        public bool IsJunkStep => _step == JunkStep;
        public bool IsRogueStep => _step == RogueStep;
        public bool IsFinishStep => _step == FinishStep;
        public bool ShowStepBar => _step != WelcomeStep;
        public bool ShowFooter => _step == JunkStep || _step == RogueStep;

        /// <summary>这一步做完了（或者没什么可做的）。</summary>
        private bool StepFinished => _step == JunkStep ? JunkFinished : _step == RogueStep && RogueFinished;

        /// <summary>底部按钮：没做完是次要的“跳过这一步”，有结果时主按钮是“清理 / 处理”，做完了主按钮变成“下一步”。</summary>
        public bool ShowSkip => ShowFooter && !StepFinished;
        public bool ShowNext => ShowFooter && StepFinished;
        public string NextText => _step == RogueStep ? "完成" : "下一步";
        public bool ShowJunkAction => _step == JunkStep && JunkResults;
        public bool ShowRogueAction => _step == RogueStep && RogueResults;

        public string StepHint => _step == JunkStep ? "第 1 步，共 2 步" : _step == RogueStep ? "第 2 步，共 2 步" : null;

        private void GoTo(int step)
        {
            if (step < WelcomeStep || step > FinishStep)
                return;
            _step = step;
            UpdateSteps();
            RaiseAll();

            // 进到哪一步就自动开始扫描：扫描只读取信息，不会改动任何东西
            if (step == JunkStep && !_main.IsBusy)
                JunkScanCommand.Execute(null);
            else if (step == RogueStep && !Rogue.IsBusy)
                RogueScanCommand.Execute(null);
        }

        private void Restart()
        {
            _junkResult = null;
            _rogueResult = null;
            _rogueScanned = false;
            LowRows.Clear();
            _step = WelcomeStep;
            UpdateSteps();
            RaiseAll();
        }

        private void UpdateSteps()
        {
            for (var i = 0; i < Steps.Count; i++)
            {
                var number = i + 1;
                Steps[i].IsCurrent = number == _step;
                Steps[i].IsDone = number < _step || (_step == FinishStep && number == FinishStep);
            }
        }

        // ---- 第 1 步：垃圾清理 ----

        public bool JunkIdle => _main.Phase == Phase.Idle && !_main.IsWorking;
        public bool JunkWorking => _main.IsWorking;
        public bool JunkResults => _main.Phase == Phase.Results && _main.HasItems;
        public bool JunkEmpty => _main.Phase == Phase.Empty;
        public bool JunkDone => _main.Phase == Phase.Done;
        private bool JunkFinished => JunkEmpty || JunkDone;

        public string JunkWorkingTitle => _main.Phase == Phase.Cleaning ? "正在清理，请稍等…" : "正在找出可以清理的垃圾文件…";

        public string JunkCleanText => "清理 " + _main.SelectedSizeText;

        private async Task CleanJunkAsync()
        {
            await _main.CleanForQuickStartAsync();
            if (_main.Phase == Phase.Done)
                _junkResult = "释放了 " + _main.FreedText + " 空间";
            RaiseAll();
        }

        // ---- 第 2 步：流氓软件 ----

        /// <summary>扫描结果里可以放心处理的低风险项目（默认全部勾选）。</summary>
        public ObservableCollection<FindingRowViewModel> LowRows { get; } = new ObservableCollection<FindingRowViewModel>();

        public bool RogueIdle => !_rogueScanned && !Rogue.IsBusy;
        public bool RogueWorking => Rogue.IsBusy;
        public bool RogueResults => _rogueScanned && !Rogue.IsBusy && _rogueResult == null && LowRows.Count > 0;
        public bool RogueNone => _rogueScanned && !Rogue.IsBusy && _rogueResult == null && LowRows.Count == 0;
        public bool RogueDone => _rogueResult != null && !Rogue.IsBusy;
        private bool RogueFinished => RogueNone || RogueDone;

        public string RogueWorkingTitle => Rogue.Phase == RoguePhase.Cleaning ? "正在处理：先备份，再动手…" : "正在检查流氓软件留下的痕迹…";
        public string RogueStageText => Rogue.StageText;

        public int RogueSelectedCount => LowRows.Count(r => r.IsChecked);
        public string RogueCleanText => "处理 " + RogueSelectedCount + " 项";
        public string RogueResultText => _rogueResult;

        /// <summary>没有默认勾选的项目（中、高风险，或者只能提示的）。</summary>
        public int RogueOtherCount => Rogue.Items.Count - LowRows.Count;
        public bool HasRogueOther => _rogueScanned && RogueOtherCount > 0;

        private async Task ScanRogueAsync()
        {
            _rogueResult = null;
            RaiseRogue();
            await Rogue.ScanForQuickStartAsync();
            _rogueScanned = true;
            FillLowRows();
        }

        private async Task CleanRogueAsync()
        {
            // 向导里取消勾选的低风险项目，在流氓软件页那份列表里也跟着取消了（是同一行），这里只需确认没有别的
            await Rogue.CleanForQuickStartAsync();
            if (Rogue.LastCleanedCount >= 0)
                _rogueResult = Rogue.StatusText;
            FillLowRows();
        }

        private void FillLowRows()
        {
            LowRows.Clear();
            foreach (var row in Rogue.Items.Where(r => RogueViewModel.IsQuickStartSafe(r.Finding)))
                LowRows.Add(row);
            RaiseRogue();
        }

        // ---- 完成 ----

        public string JunkSummary => _junkResult ?? (JunkEmpty ? "没有发现需要清理的垃圾文件" : "跳过了");
        public bool JunkSummaryGood => _junkResult != null || JunkEmpty;
        public string RogueSummary => _rogueResult ?? (RogueNone ? "没有发现可以放心处理的项目" : "跳过了");
        public bool RogueSummaryGood => _rogueResult != null || RogueNone;

        // ---- 通知 ----

        private void Main_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.Phase):
                case nameof(MainViewModel.SelectedSizeText):
                case nameof(MainViewModel.HasItems):
                case nameof(MainViewModel.IsBusy):
                    RaiseJunk();
                    break;
            }
        }

        private void Rogue_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(RogueViewModel.Phase):
                case nameof(RogueViewModel.IsBusy):
                case nameof(RogueViewModel.SelectedCount):
                case nameof(RogueViewModel.StageText):
                    RaiseRogue();
                    break;
            }
        }

        private void RaiseJunk()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(JunkIdle));
            OnPropertyChanged(nameof(JunkWorking));
            OnPropertyChanged(nameof(JunkResults));
            OnPropertyChanged(nameof(JunkEmpty));
            OnPropertyChanged(nameof(JunkDone));
            OnPropertyChanged(nameof(JunkWorkingTitle));
            OnPropertyChanged(nameof(JunkCleanText));
            OnPropertyChanged(nameof(JunkSummary));
            OnPropertyChanged(nameof(JunkSummaryGood));
            RaiseFooter();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RaiseRogue()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(RogueIdle));
            OnPropertyChanged(nameof(RogueWorking));
            OnPropertyChanged(nameof(RogueResults));
            OnPropertyChanged(nameof(RogueNone));
            OnPropertyChanged(nameof(RogueDone));
            OnPropertyChanged(nameof(RogueWorkingTitle));
            OnPropertyChanged(nameof(RogueStageText));
            OnPropertyChanged(nameof(RogueSelectedCount));
            OnPropertyChanged(nameof(RogueCleanText));
            OnPropertyChanged(nameof(RogueResultText));
            OnPropertyChanged(nameof(RogueOtherCount));
            OnPropertyChanged(nameof(HasRogueOther));
            OnPropertyChanged(nameof(RogueSummary));
            OnPropertyChanged(nameof(RogueSummaryGood));
            RaiseFooter();
            CommandManager.InvalidateRequerySuggested();
        }

        private void RaiseFooter()
        {
            OnPropertyChanged(nameof(ShowSkip));
            OnPropertyChanged(nameof(ShowNext));
            OnPropertyChanged(nameof(NextText));
            OnPropertyChanged(nameof(ShowJunkAction));
            OnPropertyChanged(nameof(ShowRogueAction));
        }

        private void RaiseAll()
        {
            OnPropertyChanged(nameof(IsWelcome));
            OnPropertyChanged(nameof(IsJunkStep));
            OnPropertyChanged(nameof(IsRogueStep));
            OnPropertyChanged(nameof(IsFinishStep));
            OnPropertyChanged(nameof(ShowStepBar));
            OnPropertyChanged(nameof(ShowFooter));
            OnPropertyChanged(nameof(StepHint));
            RaiseJunk();
            RaiseRogue();
        }

        // ---- 截图模式 ----

        /// <summary>直接摆到某一步（示例数据由调用方先放进垃圾清理页 / 流氓软件页）。</summary>
        internal void ShowPreview(int step, bool rogueScanned = false, string junkResult = null, string rogueResult = null)
        {
            _step = step;
            _rogueScanned = rogueScanned;
            _junkResult = junkResult;
            _rogueResult = rogueResult;
            if (rogueScanned)
                FillLowRows();
            else
                LowRows.Clear();
            UpdateSteps();
            RaiseAll();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Optimize;
using YCBox.Core.ShellIcons;

namespace YCBox.App.ViewModels
{
    /// <summary>快速优化对话框顶部步骤条里的一步（首页上也列出来）。</summary>
    public sealed class QuickStepViewModel : ObservableObject
    {
        private bool _isCurrent;
        private bool _isDone;

        public QuickStepViewModel(int number, string title, string description, string heading = null, string intro = null, string safety = null, string icon = null)
        {
            Number = number;
            Title = title;
            Description = description;
            Heading = heading;
            Intro = intro;
            Safety = safety;
            Icon = icon;
        }

        public int Number { get; }
        public string Title { get; }
        public string Description { get; }

        /// <summary>对话框里这一步的大标题（说清楚要做什么）。</summary>
        public string Heading { get; }

        /// <summary>为什么要做这一步，用大白话说。</summary>
        public string Intro { get; }

        /// <summary>底部的安心提示：能不能撤销、会不会动别的东西。</summary>
        public string Safety { get; }

        /// <summary>20×20 线条图标（和左侧导航一致）。</summary>
        public string Icon { get; }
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

    /// <summary>系统设置 / 软件拦截 / 右键菜单几步里可以勾选的一行。</summary>
    public sealed class QuickPickViewModel : ObservableObject
    {
        private readonly Action _changed;
        private bool _isChecked;

        public QuickPickViewModel(object source, string title, string detail, string tag, bool isChecked, Action changed)
        {
            Source = source;
            Title = title;
            Detail = detail;
            Tag = tag;
            _isChecked = isChecked;
            _changed = changed;
        }

        internal object Source { get; }
        public string Title { get; }
        public string Detail { get; }
        public bool HasDetail => !string.IsNullOrEmpty(Detail);

        /// <summary>行尾的小标签（“本机装了它的软件”“已失效”等），没有是 null。</summary>
        public string Tag { get; }
        public bool HasTag => !string.IsNullOrEmpty(Tag);

        public bool IsChecked
        {
            get => _isChecked;
            set
            {
                if (SetProperty(ref _isChecked, value))
                    _changed();
            }
        }
    }

    /// <summary>完成页上一步的结果。</summary>
    public sealed class QuickSummaryViewModel
    {
        public QuickSummaryViewModel(string title, string text, bool good)
        {
            Title = title;
            Text = text;
            IsGood = good;
        }

        public string Title { get; }
        public string Text { get; }
        public bool IsGood { get; }
    }

    /// <summary>
    /// 快速优化：在首页点“开始快速优化”弹出对话框，一步一步做完 ① 清理垃圾文件 ② 推荐的系统设置 ③ 清除流氓软件
    /// ④ 拦截流氓厂商 ⑤ 整理右键菜单和此电脑图标。
    /// 每一步都只默认勾选没有风险的项目，动手前照样弹出确认；每一步都可以跳过，中途关掉对话框下次接着做。
    /// 扫描和处理直接用对应页面的逻辑，结果两边是同一份。
    /// </summary>
    public sealed class QuickStartViewModel : ObservableObject
    {
        /// <summary>还没开始（对话框没打开过，或者上次做完了）。</summary>
        public const int WelcomeStep = 0;
        public const int JunkStep = 1;
        public const int OptimizeStep = 2;
        public const int RogueStep = 3;
        public const int CertStep = 4;
        public const int MenuStep = 5;
        public const int FinishStep = 6;
        private const int ActionSteps = 5;

        private readonly MainViewModel _main;
        private int _step;
        private bool _working;
        private string _workingText;
        private bool _rogueScanned;
        private bool _certLoaded;
        private bool _menuLoaded;
        private bool _optLoaded;
        private bool _isOpen;
        private string _junkResult;
        private string _optResult;
        private string _rogueResult;
        private string _certResult;
        private string _menuResult;
        private int _certAlreadyBlocked;

        public QuickStartViewModel(MainViewModel main)
        {
            _main = main;
            Steps = new[]
            {
                new QuickStepViewModel(1, "清理垃圾", "扫描缓存、日志和临时文件，释放 C 盘空间。",
                    "清理垃圾文件",
                    "电脑用久了会攒下很多缓存、日志和临时文件，白白占着 C 盘。删掉后软件会自动重新生成，不影响使用。",
                    "只勾选可以放心删的；删之前还会再问你一次",
                    "M 4,6 H 16 M 8,6 V 4 H 12 V 6 M 5.5,6 L 6.3,16 H 13.7 L 14.5,6 M 8.5,9 V 13.5 M 11.5,9 V 13.5"),
                new QuickStepViewModel(2, "系统设置", "关掉广告、推荐内容等打扰人的设置，改前记下原值，可以还原。",
                    "关掉打扰人的系统设置",
                    "Windows 默认会推送广告、推荐应用和各种提示。下面是推荐关掉的设置，改的都是系统自带的开关。",
                    "改之前记下原来的设置，随时可以到“系统优化”页还原",
                    "M 3.5,14.5 A 6.5,6.5 0 1 1 16.5,14.5 M 10,14.5 L 13,9.5 M 5.5,14.5 H 6.5 M 13.5,14.5 H 14.5"),
                new QuickStepViewModel(3, "流氓软件", "检查可疑的启动项、计划任务和右键菜单，处理前先备份。",
                    "清除流氓软件留下的东西",
                    "有些软件会偷偷加开机启动、定时任务，在后台弹广告或自己升级。这里只勾选低风险、可以放心处理的项目。",
                    "处理前先备份，可以到“流氓软件”页的恢复中心还原",
                    "M 7,6 A 3,3 0 0 1 13,6 M 6,8 H 14 V 12 A 4,4 0 0 1 6,12 Z M 10,8 V 16 M 6,10.5 H 3 M 14,10.5 H 17 M 6.3,13.8 L 3.8,15.8 M 13.7,13.8 L 16.2,15.8 M 7.2,6.6 L 5,4.4 M 12.8,6.6 L 15,4.4"),
                new QuickStepViewModel(4, "软件拦截", "拦截指定厂商的捆绑软件，随时可以取消拦截。",
                    "不让捆绑软件偷偷装上",
                    "下载软件时经常被捆绑装上别的软件。拦截后，这些厂商的安装程序会被 Windows 直接拦下。勾上的都是以捆绑、弹广告为主的厂商。",
                    "随时可以到“软件拦截”页取消拦截",
                    "M 10,2.5 L 16,4.8 V 9.5 C 16,13.3 13.4,16.2 10,17.5 C 6.6,16.2 4,13.3 4,9.5 V 4.8 Z M 7.4,7.4 L 12.6,12.6"),
                new QuickStepViewModel(5, "右键菜单", "隐藏失效的右键菜单项和“此电脑”中的多余图标，隐藏前先备份。",
                    "去掉多余的图标和菜单",
                    "有些软件会往“此电脑”、资源管理器左边一栏和右键菜单里塞自己的图标，卸载后还会留下点不开的空图标。勾上的会被隐藏起来。",
                    "只是不显示，不卸载软件、不删文件；可以到“右键菜单”页恢复",
                    "M 5,3.5 H 15 A 1.5,1.5 0 0 1 16.5,5 V 15 A 1.5,1.5 0 0 1 15,16.5 H 5 A 1.5,1.5 0 0 1 3.5,15 V 5 A 1.5,1.5 0 0 1 5,3.5 Z M 6.5,7 H 13.5 M 6.5,10 H 13.5 M 6.5,13 H 11"),
                new QuickStepViewModel(6, "完成", null),
            };

            StartCommand = new RelayCommand(_ => Open(), _ => !IsBusy);
            CloseCommand = new RelayCommand(_ => IsOpen = false, _ => !IsBusy);
            OptLoadCommand = new AsyncCommand(LoadOptAsync, () => !IsBusy);
            OptApplyCommand = new AsyncCommand(ApplyOptAsync, () => !IsBusy && OptSelectedCount > 0);
            OptAllCommand = new RelayCommand(_ => SetAll(OptRows, true), _ => !IsBusy && OptRows.Count > 0);
            OptNoneCommand = new RelayCommand(_ => SetAll(OptRows, false), _ => !IsBusy && OptRows.Count > 0);
            NextCommand = new RelayCommand(_ => GoTo(_step + 1), _ => !IsBusy && _step > WelcomeStep && _step < FinishStep);
            RestartCommand = new RelayCommand(_ => Restart(), _ => !IsBusy);
            JunkScanCommand = new AsyncCommand(() => _main.ScanForQuickStartAsync(), () => !IsBusy);
            JunkCleanCommand = new AsyncCommand(CleanJunkAsync, () => !IsBusy && _main.SelectedCount > 0);
            RogueScanCommand = new AsyncCommand(ScanRogueAsync, () => !IsBusy);
            RogueCleanCommand = new AsyncCommand(CleanRogueAsync, () => !IsBusy && RogueSelectedCount > 0);
            CertLoadCommand = new AsyncCommand(LoadCertAsync, () => !IsBusy);
            CertBlockCommand = new AsyncCommand(BlockCertAsync, () => !IsBusy && CertSelectedCount > 0);
            MenuLoadCommand = new AsyncCommand(LoadMenuAsync, () => !IsBusy);
            MenuHideCommand = new AsyncCommand(HideMenuAsync, () => !IsBusy && MenuSelectedCount > 0);
            CertAllCommand = new RelayCommand(_ => SetAll(CertRows, true), _ => !IsBusy && CertRows.Count > 0);
            CertNoneCommand = new RelayCommand(_ => SetAll(CertRows, false), _ => !IsBusy && CertRows.Count > 0);
            MenuAllCommand = new RelayCommand(_ => SetAll(MenuRows, true), _ => !IsBusy && MenuRows.Count > 0);
            MenuNoneCommand = new RelayCommand(_ => SetAll(MenuRows, false), _ => !IsBusy && MenuRows.Count > 0);
            OpenPageCommand = new RelayCommand(p =>
            {
                IsOpen = false;
                _main.OpenPage(int.Parse((string)p));
            }, _ => !IsBusy);

            _main.PropertyChanged += Main_PropertyChanged;
            Rogue.PropertyChanged += Rogue_PropertyChanged;
            _main.Optimize.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(OptimizeViewModel.IsBusy))
                    RaiseOpt();
            };
            UpdateSteps();
        }

        public MainViewModel Main => _main;
        private RogueViewModel Rogue => _main.Rogue;

        public IReadOnlyList<QuickStepViewModel> Steps { get; }

        /// <summary>首页列出的几步（不含“完成”）。</summary>
        public IEnumerable<QuickStepViewModel> WelcomeSteps => Steps.Take(ActionSteps);

        /// <summary>首页的“开始快速优化”：没做过或上次做完了从第 1 步开始，做到一半关掉的接着做。</summary>
        public ICommand StartCommand { get; }
        public ICommand CloseCommand { get; }
        public ICommand OptLoadCommand { get; }
        public ICommand OptApplyCommand { get; }
        public ICommand OptAllCommand { get; }
        public ICommand OptNoneCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand RestartCommand { get; }
        public ICommand JunkScanCommand { get; }
        public ICommand JunkCleanCommand { get; }
        public ICommand RogueScanCommand { get; }
        public ICommand RogueCleanCommand { get; }
        public ICommand CertLoadCommand { get; }
        public ICommand CertBlockCommand { get; }
        public ICommand CertAllCommand { get; }
        public ICommand CertNoneCommand { get; }
        public ICommand MenuLoadCommand { get; }
        public ICommand MenuHideCommand { get; }
        public ICommand MenuAllCommand { get; }
        public ICommand MenuNoneCommand { get; }

        /// <summary>关掉对话框再打开某一页。参数是 AppSettings.StartPage 的页面编号（字符串）：0 垃圾清理、1 空间分析、2 启动项、3 软件卸载、4 软件拦截、5 流氓软件、6 右键菜单、10 系统优化。</summary>
        public ICommand OpenPageCommand { get; }

        public bool IsBusy => _main.IsBusy || Rogue.IsBusy || _main.Optimize.IsBusy || _working;

        /// <summary>快速优化对话框开着。</summary>
        public bool IsOpen
        {
            get => _isOpen;
            set
            {
                if (SetProperty(ref _isOpen, value))
                    OnPropertyChanged(nameof(StartText));
            }
        }

        /// <summary>首页按钮上的字。</summary>
        public string StartText => _step > WelcomeStep && _step < FinishStep ? "继续快速优化" : "开始快速优化";

        /// <summary>首页上的说明：做到一半时提示到了第几步，做完了显示上次的结果。</summary>
        public string HomeStatus
        {
            get
            {
                if (_step > WelcomeStep && _step < FinishStep)
                    return "上次做到第 " + _step + " 步“" + Steps[_step - 1].Title + "”，点按钮接着做。";
                if (_step == FinishStep)
                {
                    var done = new[] { _junkResult, _optResult, _rogueResult, _certResult, _menuResult }.Where(r => r != null).ToList();
                    return done.Count == 0 ? "上次快速优化没有需要处理的项目。" : "上次快速优化：" + string.Join("；", done.Take(3)) + "。";
                }
                return null;
            }
        }

        public bool HasHomeStatus => HomeStatus != null;

        private void Open()
        {
            if (_step == WelcomeStep || _step == FinishStep)
            {
                Restart();
                IsOpen = true;
                GoTo(JunkStep);
            }
            else
                IsOpen = true;
        }

        // ---- 第几步 ----

        public bool IsWelcome => _step == WelcomeStep;
        public bool IsJunkStep => _step == JunkStep;
        public bool IsOptimizeStep => _step == OptimizeStep;
        public bool IsRogueStep => _step == RogueStep;
        public bool IsCertStep => _step == CertStep;
        public bool IsMenuStep => _step == MenuStep;
        public bool IsFinishStep => _step == FinishStep;
        public bool ShowStepBar => _step != WelcomeStep;
        public bool ShowFooter => _step > WelcomeStep && _step < FinishStep;

        /// <summary>完成页底部只有一个“完成”按钮（关掉对话框）。</summary>
        public bool ShowFinishFooter => _step == FinishStep;

        public string StepHint => ShowFooter ? "第 " + _step + " 步，共 " + ActionSteps + " 步" : null;

        /// <summary>当前这一步（完成页、还没开始是 null）。</summary>
        public QuickStepViewModel CurrentStep => _step > WelcomeStep && _step < FinishStep ? Steps[_step - 1] : null;
        public bool HasCurrentStep => CurrentStep != null;

        /// <summary>这一步做完了（或者没什么可做的）。</summary>
        private bool StepFinished
        {
            get
            {
                switch (_step)
                {
                    case JunkStep: return JunkFinished;
                    case OptimizeStep: return OptFinished;
                    case RogueStep: return RogueFinished;
                    case CertStep: return CertFinished;
                    case MenuStep: return MenuFinished;
                    default: return false;
                }
            }
        }

        /// <summary>底部按钮：没做完是次要的“跳过这一步”，有结果时主按钮是“清理 / 处理”，做完了主按钮变成“下一步”。</summary>
        public bool ShowSkip => ShowFooter && !StepFinished;
        public bool ShowNext => ShowFooter && StepFinished;
        public string NextText => _step == MenuStep ? "完成" : "下一步";
        public bool ShowJunkAction => _step == JunkStep && JunkResults;
        public bool ShowOptAction => _step == OptimizeStep && OptResults;
        public bool ShowRogueAction => _step == RogueStep && RogueResults;
        public bool ShowCertAction => _step == CertStep && CertResults;
        public bool ShowMenuAction => _step == MenuStep && MenuResults;

        /// <summary>软件拦截、右键菜单两步读取和处理时的进度说明。</summary>
        public bool IsWorking => _working;
        public string WorkingText => _workingText;

        private void GoTo(int step)
        {
            if (step < WelcomeStep || step > FinishStep)
                return;
            _step = step;
            UpdateSteps();
            RaiseAll();

            // 进到哪一步就自动开始检查：检查只读取信息，不会改动任何东西
            if (step == JunkStep && !_main.IsBusy)
                JunkScanCommand.Execute(null);
            else if (step == OptimizeStep)
                OptLoadCommand.Execute(null);
            else if (step == RogueStep && !Rogue.IsBusy)
                RogueScanCommand.Execute(null);
            else if (step == CertStep)
                CertLoadCommand.Execute(null);
            else if (step == MenuStep)
                MenuLoadCommand.Execute(null);
        }

        private void Restart()
        {
            _junkResult = _optResult = _rogueResult = _certResult = _menuResult = null;
            _rogueScanned = _certLoaded = _menuLoaded = _optLoaded = false;
            OptRows.Clear();
            LowRows.Clear();
            CertRows.Clear();
            MenuRows.Clear();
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

        private void SetWorking(bool working, string text = null)
        {
            _working = working;
            _workingText = text;
            OnPropertyChanged(nameof(IsWorking));
            OnPropertyChanged(nameof(WorkingText));
            RaiseAll();
        }

        private void SetAll(IEnumerable<QuickPickViewModel> rows, bool value)
        {
            foreach (var row in rows)
                row.IsChecked = value;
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

        // ---- 第 2 步：系统设置 ----

        /// <summary>还没优化的推荐项：没有注意事项的默认勾选，有注意事项的列出来不勾。</summary>
        public ObservableCollection<QuickPickViewModel> OptRows { get; } = new ObservableCollection<QuickPickViewModel>();

        public bool OptWorking => _step == OptimizeStep && (_working || _main.Optimize.IsBusy);
        public bool OptResults => _optLoaded && !OptWorking && _optResult == null && OptRows.Count > 0;
        public bool OptNone => _optLoaded && !OptWorking && _optResult == null && OptRows.Count == 0;
        public bool OptDone => _optResult != null && !OptWorking;
        private bool OptFinished => OptNone || OptDone;

        public int OptSelectedCount => OptRows.Count(r => r.IsChecked);
        public string OptActionText => "优化 " + OptSelectedCount + " 项";
        public string OptResultText => _optResult;
        public string OptNotice => _main.Optimize.NoticeText;
        public bool HasOptNotice => _step == OptimizeStep && !string.IsNullOrEmpty(OptNotice);

        /// <summary>改完后要重启资源管理器、注销或重启才生效的提示。</summary>
        public string OptEffectText { get; private set; }
        public bool HasOptEffect => OptDone && OptEffectText != null;

        private async Task LoadOptAsync()
        {
            _optResult = null;
            SetWorking(true, "正在读取系统设置…");
            try
            {
                await _main.Optimize.LoadForQuickStartAsync();
                FillOptRows();
            }
            finally
            {
                SetWorking(false);
            }
        }

        private void FillOptRows()
        {
            OptRows.Clear();
            foreach (var row in _main.Optimize.QuickStartRows().OrderBy(r => r.HasNote))
            {
                var detail = row.HasNote ? "注意：" + row.Note : row.Description;
                OptRows.Add(new QuickPickViewModel(row, row.Title, detail, row.HasNote ? "看清说明再改" : row.EffectText == null ? null : EffectTag(row.Item.Effect),
                    !row.HasNote, RaiseOpt));
            }
            _optLoaded = true;
            RaiseOpt();
        }

        private static string EffectTag(OptimizeEffect effect) =>
            effect == OptimizeEffect.Explorer ? "重启资源管理器生效" : effect == OptimizeEffect.SignOut ? "重新登录生效" : effect == OptimizeEffect.Reboot ? "重启电脑生效" : null;

        private async Task ApplyOptAsync()
        {
            var rows = OptRows.Where(r => r.IsChecked).Select(r => (OptimizeItemViewModel)r.Source).ToList();
            var result = await _main.Optimize.ApplyForQuickStartAsync(rows);
            if (result == null)
                return;
            var (done, failed, effect) = result.Value;
            _optResult = "优化了 " + done + " 项设置" + (failed > 0 ? "，" + failed + " 项没有改成功" : "");
            OptEffectText = effect == OptimizeEffect.Explorer ? "有几项要重启资源管理器才生效：到“系统优化”页点“重启资源管理器”，或者下次开机自动生效。"
                : effect == OptimizeEffect.SignOut ? "有几项要注销重新登录后才生效。"
                : effect == OptimizeEffect.Reboot ? "有几项要重启电脑后才生效。"
                : null;
            FillOptRows();
        }

        // ---- 第 3 步：流氓软件 ----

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

        // ---- 第 4 步：软件拦截 ----

        /// <summary>还没拦截的厂商：以捆绑、弹广告为主、本机又没装的默认勾选，其余列出来不勾。</summary>
        public ObservableCollection<QuickPickViewModel> CertRows { get; } = new ObservableCollection<QuickPickViewModel>();

        public bool CertWorking => _step == CertStep && _working;
        public bool CertResults => _certLoaded && !_working && _certResult == null && CertRows.Count > 0;
        public bool CertNone => _certLoaded && !_working && _certResult == null && CertRows.Count == 0;
        public bool CertDone => _certResult != null && !_working;
        private bool CertFinished => CertNone || CertDone;

        public int CertSelectedCount => CertRows.Count(r => r.IsChecked);
        public string CertActionText => "拦截 " + CertSelectedCount + " 个厂商";
        public string CertResultText => _certResult;
        public string CertNoneText => _certAlreadyBlocked > 0 ? "名单里的 " + _certAlreadyBlocked + " 个厂商都已经拦截了。" : "没有读到厂商名单。";
        public string CertNotice => _main.CertBlock.NoticeText;
        public bool HasCertNotice => _step == CertStep && !string.IsNullOrEmpty(CertNotice);

        private async Task LoadCertAsync()
        {
            _certResult = null;
            SetWorking(true, "正在读取厂商名单和本机装的软件…");
            try
            {
                await _main.CertBlock.LoadForQuickStartAsync();
                FillCertRows();
            }
            finally
            {
                SetWorking(false);
            }
        }

        private void FillCertRows()
        {
            CertRows.Clear();
            var vendors = _main.CertBlock.Vendors;
            _certAlreadyBlocked = vendors.Count(v => v.IsBlocked);
            var rows = vendors.Where(v => !v.IsBlocked)
                .Select(v => new { Row = v, Default = CertBlockViewModel.IsQuickStartDefault(v) })
                .OrderByDescending(x => x.Default)
                .ThenBy(x => x.Row.InstalledCount > 0)
                .ThenBy(x => x.Row.Name, StringComparer.CurrentCulture);
            foreach (var x in rows)
            {
                var installed = x.Row.InstalledCount;
                var detail = x.Default ? null
                    : installed > 0 ? "本机装了它的 " + installed + " 个软件，拦截后可能没法升级，所以没勾"
                    : "不全是捆绑软件，所以没勾";
                CertRows.Add(new QuickPickViewModel(x.Row, x.Row.Name, detail, x.Row.IsPartial ? "已拦截一部分" : null, x.Default, RaiseCert));
            }
            _certLoaded = true;
            RaiseCert();
        }

        private async Task BlockCertAsync()
        {
            var rows = CertRows.Where(r => r.IsChecked).Select(r => (BlockVendorViewModel)r.Source).ToList();
            SetWorking(true, "正在拦截 " + rows.Count + " 个厂商…");
            int blocked;
            try
            {
                blocked = await _main.CertBlock.BlockForQuickStartAsync(rows);
            }
            finally
            {
                SetWorking(false);
            }
            if (blocked < 0)
                return;
            _certResult = blocked == rows.Count
                ? "拦截了 " + blocked + " 个厂商"
                : "拦截了 " + blocked + " 个厂商，" + (rows.Count - blocked) + " 个没有成功";
            FillCertRows();
        }

        // ---- 第 5 步：右键菜单 ----

        /// <summary>还显示着的“此电脑”/导航栏图标和第三方右键菜单：失效的、流氓厂商的图标默认勾选。</summary>
        public ObservableCollection<QuickPickViewModel> MenuRows { get; } = new ObservableCollection<QuickPickViewModel>();

        public bool MenuWorking => _step == MenuStep && _working;
        public bool MenuResults => _menuLoaded && !_working && _menuResult == null && MenuRows.Count > 0;
        public bool MenuNone => _menuLoaded && !_working && _menuResult == null && MenuRows.Count == 0;
        public bool MenuDone => _menuResult != null && !_working;
        private bool MenuFinished => MenuNone || MenuDone;

        /// <summary>“此电脑”和资源管理器左边一栏里的图标。</summary>
        public IList<QuickPickViewModel> MenuIconRows => MenuRows.Where(r => ((MenuItemViewModel)r.Source).IsShellIcon).ToList();

        /// <summary>右键菜单里的项目。</summary>
        public IList<QuickPickViewModel> MenuCommandRows => MenuRows.Where(r => !((MenuItemViewModel)r.Source).IsShellIcon).ToList();

        public bool HasMenuIcons => MenuRows.Any(r => ((MenuItemViewModel)r.Source).IsShellIcon);
        public bool HasMenuCommands => MenuRows.Any(r => !((MenuItemViewModel)r.Source).IsShellIcon);

        public int MenuSelectedCount => MenuRows.Count(r => r.IsChecked);
        public string MenuActionText => "隐藏 " + MenuSelectedCount + " 项";
        public string MenuResultText => _menuResult;

        private async Task LoadMenuAsync()
        {
            _menuResult = null;
            SetWorking(true, "正在读取右键菜单和“此电脑”里的图标…");
            try
            {
                FillMenuRows(await _main.ContextMenu.LoadForQuickStartAsync());
            }
            finally
            {
                SetWorking(false);
            }
        }

        private void FillMenuRows(IEnumerable<MenuItemViewModel> rows)
        {
            MenuRows.Clear();
            var ordered = rows.Select(r => new { Row = r, Default = ContextMenuViewModel.IsQuickStartDefault(r) })
                .OrderByDescending(x => x.Default)
                .ThenBy(x => x.Row.Entry is ShellIconEntry ? 0 : 1)
                .ThenBy(x => x.Row.Name, StringComparer.CurrentCulture);
            foreach (var x in ordered)
            {
                string tag = null;
                if (x.Row.Entry is ShellIconEntry shell)
                    tag = shell.IsBroken ? "软件已卸载，点不开" : !string.IsNullOrEmpty(shell.Vendor) ? "推广图标" : null;
                var owner = x.Row.PlainOwner;
                var detail = x.Row.PlainWhere + (owner == null ? "" : " · " + owner + " 加的");
                MenuRows.Add(new QuickPickViewModel(x.Row, x.Row.Name, detail, tag, x.Default, RaiseMenu));
            }
            _menuLoaded = true;
            RaiseMenu();
        }

        private async Task HideMenuAsync()
        {
            var rows = MenuRows.Where(r => r.IsChecked).Select(r => (MenuItemViewModel)r.Source).ToList();
            SetWorking(true, "正在备份并隐藏 " + rows.Count + " 项…");
            (int Done, int Failed)? result;
            try
            {
                result = await _main.ContextMenu.HideForQuickStartAsync(rows);
            }
            finally
            {
                SetWorking(false);
            }
            if (result == null)
                return;
            var (done, failed) = result.Value;
            _menuResult = "隐藏了 " + done + " 项" + (failed > 0 ? "，" + failed + " 项没有成功" : "");
            RaiseMenu();
        }

        // ---- 完成 ----

        public IReadOnlyList<QuickSummaryViewModel> Summary => new[]
        {
            new QuickSummaryViewModel("清理垃圾文件", _junkResult ?? (JunkEmpty ? "没有发现需要清理的垃圾文件" : "跳过了"), _junkResult != null || JunkEmpty),
            new QuickSummaryViewModel("系统设置", _optResult ?? (OptNone ? "推荐的设置都已经优化好了" : "跳过了"), _optResult != null || OptNone),
            new QuickSummaryViewModel("清除流氓软件", _rogueResult ?? (RogueNone ? "没有发现可以放心处理的项目" : "跳过了"), _rogueResult != null || RogueNone),
            new QuickSummaryViewModel("软件拦截", _certResult ?? (CertNone ? "名单里的厂商都已经拦截了" : "跳过了"), _certResult != null || CertNone),
            new QuickSummaryViewModel("右键菜单", _menuResult ?? (MenuNone ? "没有需要整理的项目" : "跳过了"), _menuResult != null || MenuNone),
        };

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
            RaiseFooter();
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
            RaiseFooter();
        }

        private void RaiseOpt()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(OptWorking));
            OnPropertyChanged(nameof(OptResults));
            OnPropertyChanged(nameof(OptNone));
            OnPropertyChanged(nameof(OptDone));
            OnPropertyChanged(nameof(OptSelectedCount));
            OnPropertyChanged(nameof(OptActionText));
            OnPropertyChanged(nameof(OptResultText));
            OnPropertyChanged(nameof(OptNotice));
            OnPropertyChanged(nameof(HasOptNotice));
            OnPropertyChanged(nameof(OptEffectText));
            OnPropertyChanged(nameof(HasOptEffect));
            RaiseFooter();
        }

        private void RaiseCert()
        {
            OnPropertyChanged(nameof(CertWorking));
            OnPropertyChanged(nameof(CertResults));
            OnPropertyChanged(nameof(CertNone));
            OnPropertyChanged(nameof(CertDone));
            OnPropertyChanged(nameof(CertSelectedCount));
            OnPropertyChanged(nameof(CertActionText));
            OnPropertyChanged(nameof(CertResultText));
            OnPropertyChanged(nameof(CertNoneText));
            OnPropertyChanged(nameof(CertNotice));
            OnPropertyChanged(nameof(HasCertNotice));
            RaiseFooter();
        }

        private void RaiseMenu()
        {
            OnPropertyChanged(nameof(MenuIconRows));
            OnPropertyChanged(nameof(MenuCommandRows));
            OnPropertyChanged(nameof(HasMenuIcons));
            OnPropertyChanged(nameof(HasMenuCommands));
            OnPropertyChanged(nameof(MenuWorking));
            OnPropertyChanged(nameof(MenuResults));
            OnPropertyChanged(nameof(MenuNone));
            OnPropertyChanged(nameof(MenuDone));
            OnPropertyChanged(nameof(MenuSelectedCount));
            OnPropertyChanged(nameof(MenuActionText));
            OnPropertyChanged(nameof(MenuResultText));
            RaiseFooter();
        }

        private void RaiseFooter()
        {
            OnPropertyChanged(nameof(ShowSkip));
            OnPropertyChanged(nameof(ShowNext));
            OnPropertyChanged(nameof(NextText));
            OnPropertyChanged(nameof(ShowJunkAction));
            OnPropertyChanged(nameof(ShowOptAction));
            OnPropertyChanged(nameof(ShowRogueAction));
            OnPropertyChanged(nameof(ShowCertAction));
            OnPropertyChanged(nameof(ShowMenuAction));
            OnPropertyChanged(nameof(Summary));
            OnPropertyChanged(nameof(StartText));
            OnPropertyChanged(nameof(HomeStatus));
            OnPropertyChanged(nameof(HasHomeStatus));
            CommandManager.InvalidateRequerySuggested();
        }

        private void RaiseAll()
        {
            OnPropertyChanged(nameof(IsWelcome));
            OnPropertyChanged(nameof(IsJunkStep));
            OnPropertyChanged(nameof(IsOptimizeStep));
            OnPropertyChanged(nameof(IsRogueStep));
            OnPropertyChanged(nameof(IsCertStep));
            OnPropertyChanged(nameof(IsMenuStep));
            OnPropertyChanged(nameof(IsFinishStep));
            OnPropertyChanged(nameof(ShowStepBar));
            OnPropertyChanged(nameof(ShowFooter));
            OnPropertyChanged(nameof(ShowFinishFooter));
            OnPropertyChanged(nameof(StepHint));
            OnPropertyChanged(nameof(CurrentStep));
            OnPropertyChanged(nameof(HasCurrentStep));
            RaiseJunk();
            RaiseOpt();
            RaiseRogue();
            RaiseCert();
            RaiseMenu();
        }

        // ---- 截图模式 ----

        /// <summary>直接摆到某一步（示例数据由调用方先放进对应页面）；不是“还没开始”就打开对话框。</summary>
        internal void ShowPreview(int step, bool rogueScanned = false, bool certLoaded = false, bool menuLoaded = false,
            string junkResult = null, string rogueResult = null, string certResult = null, string menuResult = null,
            bool optLoaded = false, string optResult = null, bool open = true)
        {
            _step = step;
            IsOpen = open && step != WelcomeStep;
            _optResult = optResult;
            OptEffectText = optResult == null ? null : "有几项要重启资源管理器才生效：到“系统优化”页点“重启资源管理器”，或者下次开机自动生效。";
            if (optLoaded)
                FillOptRows();
            else
            {
                OptRows.Clear();
                _optLoaded = false;
            }
            _rogueScanned = rogueScanned;
            _junkResult = junkResult;
            _rogueResult = rogueResult;
            _certResult = certResult;
            _menuResult = menuResult;
            if (rogueScanned)
                FillLowRows();
            else
                LowRows.Clear();
            if (certLoaded)
                FillCertRows();
            else
            {
                CertRows.Clear();
                _certLoaded = false;
            }
            if (menuLoaded)
                FillMenuRows(_main.ContextMenu.RowsForQuickStart());
            else
            {
                MenuRows.Clear();
                _menuLoaded = false;
            }
            UpdateSteps();
            RaiseAll();
        }
    }
}

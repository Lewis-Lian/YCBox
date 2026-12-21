using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Optimize;

namespace YCBox.App.ViewModels
{
    /// <summary>向导第一步“你的情况”里的一个选项。</summary>
    public sealed class WizardProfileOption : ObservableObject
    {
        private bool _isChecked;

        public WizardProfileOption(OptimizeProfile flag, string title, string detail)
        {
            Flag = flag;
            Title = title;
            Detail = detail;
        }

        public OptimizeProfile Flag { get; }
        public string Title { get; }

        /// <summary>选了以后会多勾哪些，用大白话说。</summary>
        public string Detail { get; }

        public bool IsChecked
        {
            get => _isChecked;
            set => SetProperty(ref _isChecked, value);
        }
    }

    /// <summary>向导里可以勾选的一项（对应系统优化清单里的一行）。</summary>
    public sealed class WizardRowViewModel : ObservableObject
    {
        private readonly Action _changed;
        private bool _isChecked;
        private bool _suitsYou;

        public WizardRowViewModel(OptimizeItemViewModel row, GuideStep step, GuideEntry entry, Action changed)
        {
            Row = row;
            StepTitle = step.Title;
            Group = entry.Group;
            Advice = OptimizeGuide.AdviceFor(row.Item);
            _changed = changed;
        }

        internal OptimizeItemViewModel Row { get; }

        public string StepTitle { get; }
        public string Group { get; }
        public string Title => Row.Title;
        public string Description => Row.Description;
        public string Advice { get; }
        public bool HasAdvice => !string.IsNullOrEmpty(Advice);
        public string Note => Row.Note;
        public bool HasNote => Row.HasNote;
        public bool IsRecommended => Row.Recommended;
        public bool IsAdvanced => Row.Item.Level == OptimizeLevel.Advanced;
        public bool IsPartial => Row.IsPartial;
        public string ToolTipText => Row.ToolTipText;

        /// <summary>不是推荐项，但按“你的情况”默认勾上了。</summary>
        public bool SuitsYou
        {
            get => _suitsYou;
            set => SetProperty(ref _suitsYou, value);
        }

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

    /// <summary>
    /// 优化向导：系统优化页点“优化向导”弹出。先问“你的情况”，再按主题过一遍全部优化项（基础和进阶都有），
    /// 每项说明适合谁、按回答预先勾好；最后一页列出要改的，确认后一起优化。改法、备份和还原都用系统优化页的逻辑。
    /// </summary>
    public sealed class OptimizeWizardViewModel : ObservableObject
    {
        private const int ProfileStep = 0;

        private readonly OptimizeViewModel _owner;
        private readonly List<ObservableCollection<WizardRowViewModel>> _stepRows = new List<ObservableCollection<WizardRowViewModel>>();
        private readonly List<ICollectionView> _stepViews = new List<ICollectionView>();
        private readonly List<int> _stepAlready = new List<int>();
        private readonly ObservableCollection<WizardRowViewModel> _confirmRows = new ObservableCollection<WizardRowViewModel>();
        private OptimizeProfile? _appliedProfile;
        private bool _isOpen;
        private int _step;
        private bool _working;
        private bool _finished;
        private string _resultText;
        private string _failText;
        private string _effectText;
        private bool _needExplorer;

        public OptimizeWizardViewModel(OptimizeViewModel owner)
        {
            _owner = owner;
            ProfileOptions = new[]
            {
                new WizardProfileOption(OptimizeProfile.Gamer, "常玩游戏", "关掉后台录制，鼠标瞄准更稳，玩的时候不误弹粘滞键。"),
                new WizardProfileOption(OptimizeProfile.OldPc, "电脑比较老，想要更流畅", "关掉窗口动画、透明这类特效，让商店应用别在后台运行。"),
                new WizardProfileOption(OptimizeProfile.Laptop, "用的是笔记本", "让商店应用别在后台运行，更省电。"),
                new WizardProfileOption(OptimizeProfile.Privacy, "在意隐私", "尽量少把诊断数据、使用记录发给微软。"),
                new WizardProfileOption(OptimizeProfile.PowerUser, "懂一些电脑", "显示隐藏文件和完整路径，蓝屏时停住看错误代码。"),
            };

            var steps = new List<QuickStepViewModel>
            {
                new QuickStepViewModel(1, "你的情况", null, "先说说你的情况",
                    "按你的回答预先勾好适合的项目，后面每一步都能再改。可以多选，也可以都不选。", null, Icons[0]),
            };
            for (var k = 0; k < OptimizeGuide.Steps.Count; k++)
            {
                var g = OptimizeGuide.Steps[k];
                steps.Add(new QuickStepViewModel(k + 2, g.Title, null, g.Heading, g.Intro, null, Icons[Math.Min(k + 1, Icons.Length - 2)]));
                var rows = new ObservableCollection<WizardRowViewModel>();
                var view = new ListCollectionView(rows);
                view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WizardRowViewModel.Group)));
                _stepRows.Add(rows);
                _stepViews.Add(view);
                _stepAlready.Add(0);
            }
            steps.Add(new QuickStepViewModel(steps.Count + 1, "确认", null, "确认要改的设置",
                "下面是勾选的全部项目。改之前会备份原设置，以后在“系统优化”页可以一项项还原。", null, Icons[Icons.Length - 1]));
            Steps = steps;

            var confirm = new ListCollectionView(_confirmRows);
            confirm.GroupDescriptions.Add(new PropertyGroupDescription(nameof(WizardRowViewModel.StepTitle)));
            ConfirmView = confirm;

            OpenCommand = new RelayCommand(_ => Open(), _ => !_owner.IsBusy && _owner.ShowList);
            CloseCommand = new RelayCommand(_ => IsOpen = false, _ => !_working);
            BackCommand = new RelayCommand(_ => GoTo(_step - 1), _ => !_working && !_finished && _step > ProfileStep);
            NextCommand = new RelayCommand(_ => GoTo(_step + 1), _ => !_working && _step < ConfirmStep);
            ApplyCommand = new AsyncCommand(ApplyAsync, () => !_working && !_owner.IsBusy && IsConfirmStep && !_finished && CheckedCount > 0);
            StepAllCommand = new RelayCommand(_ => SetStep(true), _ => !_working && IsPickStep && CurrentRows.Count > 0);
            StepNoneCommand = new RelayCommand(_ => SetStep(false), _ => !_working && IsPickStep && CurrentRows.Count > 0);
            RestartExplorerCommand = new AsyncCommand(RestartExplorerAsync, () => !_working && !_owner.IsBusy);
        }

        /// <summary>步骤图标：你的情况、广告、隐私、使用习惯、流畅、更新和系统、确认。</summary>
        private static readonly string[] Icons =
        {
            "M 13,6.5 A 3,3 0 1 1 7,6.5 A 3,3 0 1 1 13,6.5 Z M 4,16.5 C 4.5,13.2 7,11.5 10,11.5 C 13,11.5 15.5,13.2 16,16.5",
            "M 3.5,8 V 12 H 6 L 13,15.5 V 4.5 L 6,8 Z M 6,12 L 7.2,16 H 9 L 8.3,12.9 M 15.8,8 V 12",
            "M 5,9 H 15 V 16.5 H 5 Z M 7,9 V 6.5 A 3,3 0 0 1 13,6.5 V 9 M 10,12 V 13.5",
            "M 3.5,4.5 H 16.5 V 15.5 H 3.5 Z M 3.5,12.5 H 16.5 M 6,14 H 7 M 9,14 H 10",
            "M 3.5,14.5 A 6.5,6.5 0 1 1 16.5,14.5 M 10,14.5 L 13,9.5 M 5.5,14.5 H 6.5 M 13.5,14.5 H 14.5",
            "M 15.5,9 A 5.5,5.5 0 0 0 5,7 M 4.5,11 A 5.5,5.5 0 0 0 15,13 M 5,3.5 V 7 H 8.5 M 15,16.5 V 13 H 11.5",
            "M 4,5.5 L 5.5,7 L 8,4.5 M 10.5,6 H 16 M 4,11 L 5.5,12.5 L 8,10 M 10.5,11.5 H 16 M 4.5,16 H 7.5 M 10.5,16 H 16",
        };

        public IReadOnlyList<QuickStepViewModel> Steps { get; }
        public IReadOnlyList<WizardProfileOption> ProfileOptions { get; }
        public ICollectionView ConfirmView { get; }

        public ICommand OpenCommand { get; }
        public ICommand CloseCommand { get; }
        public ICommand BackCommand { get; }
        public ICommand NextCommand { get; }
        public ICommand ApplyCommand { get; }
        public ICommand StepAllCommand { get; }
        public ICommand StepNoneCommand { get; }
        public ICommand RestartExplorerCommand { get; }

        private int ConfirmStep => Steps.Count - 1;

        public bool IsOpen
        {
            get => _isOpen;
            set => SetProperty(ref _isOpen, value);
        }

        public QuickStepViewModel CurrentStep => Steps[_step];

        /// <summary>说明框：平时是当前这一步的，做完了换成结果。</summary>
        public string Heading => _finished ? "优化好了" : CurrentStep.Heading;
        public string Intro => _finished ? "改过的设置都备份了。用一段时间觉得哪项不合适，到“系统优化”页单独还原就行。" : CurrentStep.Intro;
        public string Icon => CurrentStep.Icon;
        public bool IsProfileStep => _step == ProfileStep;
        public bool IsPickStep => _step > ProfileStep && _step < ConfirmStep;
        public bool IsConfirmStep => _step == ConfirmStep;

        private ObservableCollection<WizardRowViewModel> CurrentRows => IsPickStep ? _stepRows[_step - 1] : new ObservableCollection<WizardRowViewModel>();
        public ICollectionView CurrentView => IsPickStep ? _stepViews[_step - 1] : null;

        public bool ShowPickList => IsPickStep && CurrentRows.Count > 0;
        public bool ShowPickEmpty => IsPickStep && CurrentRows.Count == 0;

        /// <summary>这一步里已经是优化后设置、不用再列出来的项数。</summary>
        public string AlreadyText
        {
            get
            {
                if (!IsPickStep)
                    return null;
                var n = _stepAlready[_step - 1];
                return n == 0 ? null : "另有 " + n + " 项已经优化好了，没有列出。";
            }
        }

        public bool HasAlready => AlreadyText != null;
        public string StepCheckedText => "这一步勾选了 " + CurrentRows.Count(r => r.IsChecked) + " 项，共 " + CurrentRows.Count + " 项";

        public int CheckedCount => _stepRows.Sum(rows => rows.Count(r => r.IsChecked));

        /// <summary>底部左边：一共勾了几项。</summary>
        public string FooterText => _finished ? "改过的设置可以在“系统优化”页还原。"
            : IsProfileStep ? "下一步开始，每项都会说明适合谁。"
            : "已勾选 " + CheckedCount + " 项 · 原设置会备份，可随时还原";

        public string ApplyText => "优化 " + CheckedCount + " 项";

        public bool ShowBack => !_finished && _step > ProfileStep;
        public bool ShowNext => _step < ConfirmStep;
        public bool ShowApply => IsConfirmStep && !_finished;
        public bool ShowDone => _finished;

        public bool ShowConfirmList => IsConfirmStep && !_working && !_finished && CheckedCount > 0;
        public bool ShowConfirmEmpty => IsConfirmStep && !_working && !_finished && CheckedCount == 0;
        public int NoteCount => _confirmRows.Count(r => r.HasNote);
        public bool HasNotes => NoteCount > 0;
        public string NotesText => "其中 " + NoteCount + " 项有需要留意的地方，已用黄字标出。";

        public bool Working
        {
            get => _working;
            private set
            {
                if (SetProperty(ref _working, value))
                    Refresh();
            }
        }

        public bool ShowResult => IsConfirmStep && _finished;
        public string ResultText => _resultText;
        public string FailText => _failText;
        public bool HasFail => !string.IsNullOrEmpty(_failText);
        public string EffectText => _effectText;
        public bool HasEffect => !string.IsNullOrEmpty(_effectText);
        public bool ShowRestartExplorer => _finished && _needExplorer;

        // ---- 打开 ----

        private void Open()
        {
            BuildRows();
            _finished = false;
            _needExplorer = false;
            _appliedProfile = null;
            _step = ProfileStep;
            IsOpen = true;
            Refresh();
        }

        private OptimizeProfile Profile => ProfileOptions.Where(o => o.IsChecked).Aggregate(OptimizeProfile.None, (p, o) => p | o.Flag);

        /// <summary>按指南把系统优化页上还没优化好的项分到每一步（这台电脑不适用的项本来就不在清单里）。</summary>
        private void BuildRows()
        {
            var byId = _owner.Items.ToDictionary(i => i.Item.Id);
            for (var k = 0; k < OptimizeGuide.Steps.Count; k++)
            {
                var step = OptimizeGuide.Steps[k];
                var rows = _stepRows[k];
                rows.Clear();
                var already = 0;
                foreach (var entry in step.Entries)
                {
                    if (!byId.TryGetValue(entry.Id, out var row))
                        continue;
                    if (!row.CanApply)
                    {
                        already++;
                        continue;
                    }
                    rows.Add(new WizardRowViewModel(row, step, entry, OnChecked));
                }
                _stepAlready[k] = already;
            }
        }

        /// <summary>离开“你的情况”时按回答预先勾好；回答没变就保留手动改过的勾选。</summary>
        private void ApplyProfile()
        {
            var profile = Profile;
            if (_appliedProfile == profile)
                return;
            _appliedProfile = profile;
            foreach (var row in _stepRows.SelectMany(r => r))
            {
                row.IsChecked = OptimizeGuide.DefaultOn(row.Row.Item, profile);
                row.SuitsYou = !row.IsRecommended && row.IsChecked;
            }
        }

        private void GoTo(int step)
        {
            if (step < ProfileStep || step > ConfirmStep)
                return;
            if (_step == ProfileStep && step > ProfileStep)
                ApplyProfile();
            _step = step;
            if (IsConfirmStep)
            {
                _confirmRows.Clear();
                foreach (var row in _stepRows.SelectMany(r => r).Where(r => r.IsChecked))
                    _confirmRows.Add(row);
            }
            Refresh();
        }

        private void SetStep(bool on)
        {
            foreach (var row in CurrentRows)
                row.IsChecked = on;
        }

        private void OnChecked()
        {
            OnPropertyChanged(nameof(CheckedCount));
            OnPropertyChanged(nameof(StepCheckedText));
            OnPropertyChanged(nameof(FooterText));
            OnPropertyChanged(nameof(ApplyText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void Refresh()
        {
            for (var k = 0; k < Steps.Count; k++)
            {
                Steps[k].IsCurrent = k == _step;
                Steps[k].IsDone = k < _step || (_finished && k == ConfirmStep);
            }
            foreach (var name in new[]
                     {
                         nameof(CurrentStep), nameof(Heading), nameof(Intro), nameof(Icon), nameof(IsProfileStep), nameof(IsPickStep), nameof(IsConfirmStep), nameof(CurrentView),
                         nameof(ShowPickList), nameof(ShowPickEmpty), nameof(AlreadyText), nameof(HasAlready), nameof(StepCheckedText),
                         nameof(CheckedCount), nameof(FooterText), nameof(ApplyText), nameof(ShowBack), nameof(ShowNext), nameof(ShowApply),
                         nameof(ShowDone), nameof(ShowConfirmList), nameof(ShowConfirmEmpty), nameof(NoteCount), nameof(HasNotes), nameof(NotesText),
                         nameof(ShowResult), nameof(ResultText), nameof(FailText), nameof(HasFail), nameof(EffectText), nameof(HasEffect),
                         nameof(ShowRestartExplorer),
                     })
                OnPropertyChanged(name);
            CommandManager.InvalidateRequerySuggested();
        }

        // ---- 优化 ----

        private async Task ApplyAsync()
        {
            var rows = _confirmRows.Where(r => r.IsChecked && r.Row.CanApply).Select(r => r.Row).ToList();
            if (rows.Count == 0)
                return;
            Working = true;
            try
            {
                await _owner.RunAsync(rows, true);
            }
            finally
            {
                Working = false;
            }
            var done = rows.Where(r => r.IsOptimized).ToList();
            var failed = rows.Count - done.Count;
            _resultText = done.Count > 0 ? "改好了 " + done.Count + " 项设置。" : "没有改成功";
            _failText = failed == 0 ? null : "有 " + failed + " 项没有改成功，原因见“系统优化”页上方的提示。";
            var effects = new HashSet<OptimizeEffect>(done.Select(r => r.Item.Effect));
            _needExplorer = effects.Contains(OptimizeEffect.Explorer);
            var later = effects.Contains(OptimizeEffect.Reboot) ? "重启电脑"
                : effects.Contains(OptimizeEffect.SignOut) ? "注销重新登录"
                : null;
            // 重启电脑、注销都会顺带重启资源管理器；只差资源管理器时点按钮就行
            _effectText = later != null
                ? "有几项要" + later + "后才生效" + (_needExplorer ? "；不想马上" + later + "的话，先点下面的按钮重启资源管理器，任务栏和文件夹的设置马上生效。" : "。")
                : _needExplorer ? "有几项要重启资源管理器后才生效，点下面的按钮就行，桌面和任务栏会闪一下。"
                : done.Count > 0 ? "都已经生效了。" : null;
            _finished = true;
            Refresh();
        }

        private async Task RestartExplorerAsync()
        {
            Working = true;
            try
            {
                if (await _owner.RestartExplorerForWizardAsync())
                {
                    _needExplorer = false;
                    _effectText = "资源管理器已经重启，设置生效了。";
                }
                else
                    _effectText = "资源管理器没能自动重启，详情见“系统优化”页上方的提示。";
            }
            finally
            {
                Working = false;
            }
        }

        // ---- 截图模式 ----

        internal void ShowPreview(int step, params OptimizeProfile[] profile)
        {
            if (!_isOpen)
                Open();
            foreach (var o in ProfileOptions)
                o.IsChecked = profile.Contains(o.Flag);
            GoTo(Math.Max(ProfileStep, Math.Min(step, ConfirmStep)));
        }

        internal Task ApplyForPreviewAsync() => ApplyAsync();
    }
}

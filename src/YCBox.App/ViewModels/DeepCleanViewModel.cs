using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core.DeepClean;

namespace YCBox.App.ViewModels
{
    /// <summary>深度清理里的一行。</summary>
    public sealed class DeepCleanItemViewModel : ObservableObject
    {
        private readonly Action _changed;
        private bool _isChecked;

        internal DeepCleanItemViewModel(DeepCleanTarget target, bool isChecked, Action changed)
        {
            Target = target;
            _isChecked = isChecked;
            _changed = changed;
        }

        internal DeepCleanTarget Target { get; }

        /// <summary>只供参考的项目不能勾选，只能打开位置看看。</summary>
        public bool IsCheckable => !Target.IsInfo;
        public bool IsInfo => Target.IsInfo;

        private ICommand _open;
        public ICommand OpenCommand => _open ?? (_open = new RelayCommand(_ => Open()));

        private void Open()
        {
            try
            {
                var path = Target.Root;
                if (System.IO.Directory.Exists(path))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");
                else if (System.IO.Directory.Exists(System.IO.Path.GetDirectoryName(path)))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + System.IO.Path.GetDirectoryName(path) + "\"");
            }
            catch (Exception)
            {
            }
        }

        public string Title => Target.Title;
        public string Description => Target.Description;

        /// <summary>标题旁的小标签：正在运行 / 需确认。</summary>
        public string Tag => Target.RunningApp != null ? "正在运行"
            : (Target.Rule != null || Target.Kind == DeepCleanKind.OldVersions || Target.Kind == DeepCleanKind.Downloads) && !Target.CheckedByDefault ? "需确认" : null;

        public bool HasTag => Tag != null;
        public string SizeText => Target.SizeNote ?? ScanResult.FormatBytes(Target.Bytes);
        public string FilesText => Target.SizeNote != null ? "清完才知道多大" : Target.Files.ToString("N0") + " 个文件";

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

    /// <summary>一组：一个账户，或“系统”。</summary>
    public sealed class DeepCleanGroupViewModel
    {
        public string Title { get; internal set; }

        /// <summary>标题旁的标签：当前账户 / 3 年没登录。</summary>
        public string Badge { get; internal set; }

        public bool HasBadge => !string.IsNullOrEmpty(Badge);

        /// <summary>长期没登录的账户，标签用醒目的颜色。</summary>
        public bool IsDormant { get; internal set; }

        public string Subtitle { get; internal set; }
        public string TotalText { get; internal set; }
        public IReadOnlyList<DeepCleanItemViewModel> Items { get; internal set; }
    }

    /// <summary>深度清理页：所有账户的临时文件、Windows 更新下载缓存、软件旧版本。</summary>
    public sealed class DeepCleanViewModel : ObservableObject
    {
        private bool _busy;
        private bool _scanned;
        private bool _shown;
        private string _status;
        private string _result;
        private bool _resultGood;
        private bool _analyzing;
        private List<DeepCleanTarget> _targets = new List<DeepCleanTarget>();

        /// <summary>刷新列表时保留用户改过的勾选。</summary>
        private Dictionary<string, bool> _checked = new Dictionary<string, bool>();

        /// <summary>系统组件一项：要单独用 DISM 分析几分钟，扫描完再在后台做，结果出来再加进列表。</summary>
        private DeepCleanTarget _component;

        public DeepCleanViewModel()
        {
            ScanCommand = new AsyncCommand(ScanAsync, () => !_busy);
            CleanCommand = new AsyncCommand(CleanAsync, () => !_busy && SelectedCount > 0);
            StopCommand = new RelayCommand(_ => Stop(), _ => _busy && !IsStopping);
        }

        public ObservableCollection<DeepCleanGroupViewModel> Groups { get; } = new ObservableCollection<DeepCleanGroupViewModel>();

        private IEnumerable<DeepCleanItemViewModel> Items => Groups.SelectMany(g => g.Items);

        public ICommand ScanCommand { get; }
        public ICommand CleanCommand { get; }
        public ICommand StopCommand { get; }

        /// <summary>扫描、清理用；每次开始换一个新的。</summary>
        private CancellationTokenSource _cts;

        /// <summary>正在删文件（扫描和清完后的重新统计不算）。</summary>
        internal bool IsCleaning { get; private set; }

        /// <summary>点了“停止”，等当前这一步做完。系统组件（DISM）不能中途停，要等它做完。</summary>
        public bool IsStopping => _busy && _cts != null && _cts.IsCancellationRequested;

        public string StopText => IsStopping ? "正在停止…" : "停止";

        public string ScanText => _scanned ? "重新扫描" : "扫描";

        internal void Stop()
        {
            _cts?.Cancel();
            Raise();
        }

        private CancellationToken NewToken()
        {
            _cts = new CancellationTokenSource();
            return _cts.Token;
        }

        internal void OnShown()
        {
            if (_shown)
                return;
            _shown = true;
            ScanCommand.Execute(null);
        }

        public bool IsBusy => _busy;
        public bool IsScanned => _scanned;
        public bool HasItems => Groups.Count > 0;
        public bool IsEmpty => _scanned && !_busy && !_analyzing && Groups.Count == 0;

        /// <summary>第一次扫描：列表还没有内容，显示居中的进度。</summary>
        public bool ShowLoading => (_busy || _analyzing) && Groups.Count == 0;

        /// <summary>列表已经出来，系统组件还在后台分析。</summary>
        public bool ShowAnalyzing => _analyzing && !_busy && Groups.Count > 0;

        /// <summary>清理或重新扫描：列表上方显示一条进度。</summary>
        public bool ShowWorking => _busy && Groups.Count > 0;

        /// <summary>扫描、清理时的进度文字。</summary>
        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        public int SelectedCount => Items.Count(i => i.IsChecked);
        private long SelectedBytes => Items.Where(i => i.IsChecked).Sum(i => i.Target.Bytes);

        public string CleanText => SelectedCount > 0 ? "清理 " + ScanResult.FormatBytes(SelectedBytes) : "清理";

        public string SelectionText
        {
            get
            {
                if (_busy)
                    return Status;
                if (!_scanned)
                    return "扫描所有账户的临时文件、软件缓存和旧版本。";
                if (Groups.Count == 0)
                    return "没有需要清理的内容。";
                return SelectedCount == 0 ? "勾选要清理的项目。" : "已选 " + SelectedCount + " 项，共 " + ScanResult.FormatBytes(SelectedBytes) + "。";
            }
        }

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

        private void Raise()
        {
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(IsScanned));
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(ShowLoading));
            OnPropertyChanged(nameof(ShowWorking));
            OnPropertyChanged(nameof(ShowAnalyzing));
            OnPropertyChanged(nameof(SelectedCount));
            OnPropertyChanged(nameof(CleanText));
            OnPropertyChanged(nameof(SelectionText));
            OnPropertyChanged(nameof(IsStopping));
            OnPropertyChanged(nameof(StopText));
            OnPropertyChanged(nameof(ScanText));
            CommandManager.InvalidateRequerySuggested();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            Raise();
        }

        private void Report(string text)
        {
            Status = text;
            OnPropertyChanged(nameof(SelectionText));
        }

        private async Task ScanAsync()
        {
            var token = NewToken();
            SetBusy(true);
            Result = null;
            Report("正在查找账户…");
            try
            {
                var now = DateTime.Now;
                var progress = new Progress<string>(Report);
                var targets = await Task.Run(() =>
                {
                    var list = DeepCleaner.AllTargets(UserProfiles.Load(), token);
                    DeepCleaner.Measure(list, now, token, progress);
                    return list;
                });
                _scanned = true;
                Show(targets, now);
                AnalyzeComponents();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // 用户停止了：之前的清单保持不变
            }
            catch (Exception ex)
            {
                ResultGood = false;
                Result = "扫描时出错：" + ex.Message;
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>后台用 DISM 分析系统组件（几分钟），不挡住其他项目的清理。</summary>
        private async void AnalyzeComponents()
        {
            if (_analyzing)
                return;
            _analyzing = true;
            if (!_busy)
                Status = "正在分析系统组件，可能要几分钟…";
            Raise();
            ComponentStoreInfo info = null;
            try
            {
                info = await Task.Run(() => ComponentStore.Analyze(CancellationToken.None));
            }
            catch (Exception)
            {
            }
            _component = DeepCleaner.ComponentTarget(info);
            _analyzing = false;
            // 正在清理时先不刷新，清完重新显示时会带上
            if (!_busy)
                Show(_targets, DateTime.Now);
            Raise();
        }

        private void Show(IEnumerable<DeepCleanTarget> targets, DateTime now)
        {
            _checked = Items.ToDictionary(i => i.Target.Id, i => i.IsChecked);
            _targets = targets.Where(t => t.Kind != DeepCleanKind.ComponentStore).ToList();
            var all = _component != null ? _targets.Concat(new[] { _component }) : _targets;
            Groups.Clear();
            var found = all.Where(t => t.HasContent).ToList();
            var system = found.Where(t => t.Owner == null && !t.IsInfo).ToList();
            if (system.Count > 0)
                Groups.Add(Group("系统", null, false, "所有账户共用。", system));
            var hints = found.Where(t => t.IsInfo).ToList();
            foreach (var owner in found.Where(t => t.Owner != null).Select(t => t.Owner).Distinct()
                         .OrderByDescending(o => o.IsCurrent).ThenByDescending(o => o.IsDormant(now)))
            {
                var dormant = owner.IsDormant(now);
                string badge = null, subtitle;
                if (owner.IsCurrent)
                {
                    badge = "当前账户";
                    subtitle = "正在使用的账户。";
                }
                else if (dormant)
                {
                    badge = UserProfiles.IdleText(owner.LastUse.Value, now);
                    subtitle = "上次登录是 " + owner.LastUse.Value.ToString("yyyy 年 M 月") + "。";
                }
                else
                {
                    subtitle = owner.LastUse.HasValue ? "上次登录是 " + owner.LastUse.Value.ToString("yyyy 年 M 月 d 日") + "。" : "其他账户。";
                }
                Groups.Add(Group(owner.Name, badge, dormant, subtitle, found.Where(t => t.Owner == owner)));
            }
            if (hints.Count > 0)
                Groups.Add(Group("只供参考", null, false, "这些位置删错了会让软件无法修复、卸载，或者设备要重装驱动，所以只显示大小，不提供删除。", hints, total: false));
            Raise();
        }

        private DeepCleanGroupViewModel Group(string title, string badge, bool dormant, string subtitle, IEnumerable<DeepCleanTarget> targets, bool total = true)
        {
            var items = targets.OrderByDescending(t => t.Bytes)
                .Select(t => new DeepCleanItemViewModel(t, !t.IsInfo && (_checked.TryGetValue(t.Id, out var c) ? c : t.CheckedByDefault), Raise)).ToList();
            return new DeepCleanGroupViewModel
            {
                Title = title,
                Badge = badge,
                IsDormant = dormant,
                Subtitle = subtitle,
                TotalText = total ? ScanResult.FormatBytes(items.Sum(i => i.Target.Bytes)) : null,
                Items = items,
            };
        }

        private async Task CleanAsync()
        {
            var chosen = Items.Where(i => i.IsChecked).Select(i => i.Target).ToList();
            var bytes = chosen.Sum(t => t.Bytes);
            var ask = "删除选中的 " + chosen.Count + " 项，共 " + ScanResult.FormatBytes(bytes) + "？\n\n删除后不能恢复。正在使用的文件会跳过。";
            if (chosen.Any(t => t.Kind == DeepCleanKind.UpdateCache))
                ask += "\n\n清理更新缓存时会暂停 Windows 更新，清完自动恢复。";
            var component = chosen.Any(t => t.Kind == DeepCleanKind.ComponentStore);
            if (chosen.Any(t => t.Id.StartsWith(DownloadInstallers.BigPrefix, StringComparison.Ordinal)))
                ask += "\n\n下载文件夹里的大文件是你自己下载的，删前请确认不再需要。";
            if (component)
                ask += "\n\n系统组件最后清理，可能要半小时以上，期间不要关机。清完后，已被新补丁替换的旧补丁不能再卸载。";
            if (!await Dialog.ConfirmAsync("深度清理", ask, "清理"))
                return;

            var token = NewToken();
            IsCleaning = true;
            SetBusy(true);
            Result = null;
            try
            {
                var progress = new Progress<string>(Report);
                var now = DateTime.Now;
                var result = await Task.Run(() => DeepCleaner.Clean(chosen, now, token, progress));
                IsCleaning = false;
                component &= !result.Cancelled; // 系统组件排在最后，停止了就是还没清
                ResultGood = result.Errors.Count == 0 && !result.Cancelled;
                Core.LifetimeStats.Add(result.FreedBytes);
                var text = (result.Cancelled ? "已停止。" : "") + "已清理 " + ScanResult.FormatBytes(result.FreedBytes) + "，删除 " + result.DeletedFiles.ToString("N0") + " 个文件。";
                if (result.SkippedFiles > 0)
                    text += result.SkippedFiles.ToString("N0") + " 个文件正在使用，已跳过。";
                if (result.Errors.Count > 0)
                    text += string.Join("；", result.Errors) + "。";
                Result = text;
                Report("正在重新统计…");
                var targets = _targets.ToList();
                // 重新统计也可以停：没统计到的先显示原来的大小
                var measure = NewToken();
                Raise();
                try
                {
                    await Task.Run(() => DeepCleaner.Measure(targets, DateTime.Now, measure, progress));
                }
                catch (OperationCanceledException) when (measure.IsCancellationRequested)
                {
                }
                if (component)
                    _component = null;
                Show(targets, DateTime.Now);
            }
            catch (Exception ex)
            {
                ResultGood = false;
                Result = "清理时出错：" + ex.Message;
            }
            finally
            {
                IsCleaning = false;
                SetBusy(false);
            }
            if (component)
                AnalyzeComponents();
        }

        /// <summary>截图用的示例数据（不扫描本机）。</summary>
        internal void ShowPreview()
        {
            _shown = true;
            _scanned = true;
            var now = new DateTime(2026, 12, 19);
            var me = new UserProfile("S-1-5-21-1", "zhang", @"C:\Users\zhang", now.AddHours(-2), true);
            var old = new UserProfile("S-1-5-21-2", "li", @"C:\Users\li", new DateTime(2023, 8, 30), false);
            var targets = DeepCleaner.Targets(new[] { me, old });
            targets.Add(Sample("old:wxwork-upgrade:2", "企业微信 · 升级安装包旧版本", "已经装过的 1 个升级包。", old, 1381, false));
            targets.Add(Sample("old:wxwork-wmpf:2", "企业微信 · 小程序运行库旧版本", "保留正在用的 2.0.10436.6，删除 7 个旧版本。", old, 1030));
            targets.Add(Sample("old:wps:2", "WPS · 程序旧版本", "保留正在用的 11.1.0.14309，删除 1 个旧版本。", old, 1061));
            targets.Add(AppSample("qq-logs", old, 366));
            targets.Add(AppSample("360safe-leftover", old, 365));
            targets.Add(new DeepCleanTarget("chromium-cache:" + old.Sid, "其他软件 · 内置浏览器缓存",
                "Feishu、NetEase、BaiduNetdisk 里内置浏览器的缓存，软件会自动重新生成。", old.Path + @"\AppData", DeepCleanKind.BrowserCache, TimeSpan.Zero, old)
            { Bytes = 487L << 20, Files = 2310 });
            var dl = new DeepCleanTarget("downloads:" + me.Sid, "下载文件夹里的安装程序",
                "下载文件夹里一周前的 3 个安装程序（.exe、.msi），已经装好的软件不受影响。以后重装要重新下载。",
                me.Path + @"\Downloads", DeepCleanKind.Downloads, TimeSpan.Zero, me) { CheckedByDefault = false, Bytes = 612L << 20, Files = 3 };
            targets.Add(dl);
            targets.Add(new DeepCleanTarget(DownloadInstallers.BigPrefix + me.Sid, "下载文件夹里的大文件",
                "下载文件夹里 3 个超过 250 MB、一个月没打开过的文件：Win10_22H2.iso、会议录像.mp4、项目资料备份.zip。这是自己下载的文件，删前请确认不再需要，删除后不能恢复。",
                me.Path + @"\Downloads", DeepCleanKind.Downloads, TimeSpan.Zero, me) { CheckedByDefault = false, Bytes = 7834L << 20, Files = 3 });
            var hintSizes = new Dictionary<string, long> { ["hint-installer"] = 2355, ["hint-driverstore"] = 3072, ["hint-packagecache"] = 532, ["hint-msocache"] = 631 };
            foreach (var h in SystemHints.Targets())
            {
                h.Bytes = hintSizes.TryGetValue(h.Id, out var mb) ? mb << 20 : 0;
                h.Files = (int)(h.Bytes >> 18);
                targets.Add(h);
            }
            targets.Add(AppSample("qqbrowser-cache", old, 408));
            targets.Add(AppSample("qqbrowser-idb", old, 642));
            targets.Add(AppSample("wemeet-res", me, 623));
            targets.Add(Sample("old:wxwork-upgrade:1", "企业微信 · 升级安装包旧版本", "已经装过的 1 个升级包。", me, 1562, false));
            var sizes = new Dictionary<string, long>
            {
                ["temp:S-1-5-21-1"] = 34L << 20,
                ["temp:S-1-5-21-2"] = 5741L << 20,
                ["windows-temp"] = 12L << 20,
                ["update-cache"] = 953L << 20,
            };
            foreach (var t in targets.Where(t => t.Kind == DeepCleanKind.OldFiles || t.Kind == DeepCleanKind.UpdateCache))
            {
                t.Bytes = sizes.TryGetValue(t.Id, out var b) ? b : 0;
                t.Files = (int)(t.Bytes >> 16);
            }
            _component = DeepCleaner.ComponentTarget(new ComponentStoreInfo { ReclaimablePackages = 2 });
            Show(targets, now);
        }

        private static DeepCleanTarget AppSample(string rule, UserProfile owner, long mb)
        {
            var r = AppDataRules.Rules.First(x => x.Id == rule);
            return new DeepCleanTarget("app:" + rule + ":" + owner.Sid, r.App + " · " + r.What, r.Description, owner.Path, DeepCleanKind.AppData, r.MinAge, owner)
            {
                Rule = r,
                CheckedByDefault = r.CheckedByDefault,
                Bytes = mb << 20,
                Files = (int)(mb * 5),
            };
        }

        private static DeepCleanTarget Sample(string id, string title, string description, UserProfile owner, long mb, bool check = true) =>
            new DeepCleanTarget(id, title, description, owner.Path, DeepCleanKind.OldVersions, TimeSpan.Zero, owner) { Bytes = mb << 20, Files = (int)(mb * 3), CheckedByDefault = check };
    }
}

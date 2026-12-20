using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;
using YCBox.Core.Machine;

namespace YCBox.App.ViewModels
{
    /// <summary>首页配置格子里的一格：只显示第一样（第二块硬盘、核显等放进灰字和提示框）。</summary>
    public sealed class SpecCellViewModel
    {
        public SpecCellViewModel(MachineSpec spec, string icon)
        {
            Label = spec.Label;
            Icon = icon;
            var lines = (spec.Value ?? "").Split('\n');
            Value = lines[0];
            var more = lines.Length > 1 ? "另有 " + string.Join("、", lines, 1, lines.Length - 1) : null;
            Detail = string.Join(" · ", new[] { spec.Detail, more }.Where(t => !string.IsNullOrEmpty(t)));
            ToolTip = spec.Label + "\n" + spec.Value + (string.IsNullOrEmpty(spec.Detail) ? "" : "\n" + spec.Detail);
        }

        public string Label { get; }
        public string Icon { get; }
        public string Value { get; }
        public string Detail { get; }
        public bool HasDetail => !string.IsNullOrEmpty(Detail);
        public string ToolTip { get; }
    }

    /// <summary>首页“常用功能”的一个格子。</summary>
    public sealed class HomeTileViewModel
    {
        public HomeTileViewModel(string title, string hint, int page, string icon)
        {
            Title = title;
            Hint = hint;
            Page = page.ToString(System.Globalization.CultureInfo.InvariantCulture);
            Icon = icon;
        }

        public string Title { get; }
        public string Hint { get; }

        /// <summary>AppSettings.StartPage 的页面编号（字符串，给 CommandParameter 用）。</summary>
        public string Page { get; }

        public string Icon { get; }
    }

    /// <summary>首页：上面是“快速优化”入口（点了弹出分步对话框），下面左边是电脑配置，右边是 C 盘空间和常用功能。一屏放下。</summary>
    public sealed class HomeViewModel : ObservableObject
    {
        private bool _loading;
        private bool _loaded;
        private bool _preview;
        private string _copiedText;

        private readonly MainViewModel _main;

        public HomeViewModel(MainViewModel main)
        {
            _main = main;
            Quick = main.QuickStart;
            CopyCommand = new RelayCommand(_ => Copy(), _ => _loaded && Specs.Count > 0);
            OpenPageCommand = new RelayCommand(p => _main.OpenPage(int.Parse((string)p)));
            Core.LifetimeStats.Changed += (sender, e) =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(new Action(RefreshLifetime));
            _main.PropertyChanged += (sender, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.BarFree))
                    OnPropertyChanged(nameof(IsDriveLow));
            };
        }

        public QuickStartViewModel Quick { get; }

        /// <summary>系统盘空间（和垃圾清理页同一份）。</summary>
        public MainViewModel Main => _main;

        public ObservableCollection<MachineSpec> Specs { get; } = new ObservableCollection<MachineSpec>();

        /// <summary>两列格子显示的配置。</summary>
        public ObservableCollection<SpecCellViewModel> Cells { get; } = new ObservableCollection<SpecCellViewModel>();

        public IReadOnlyList<HomeTileViewModel> Tiles { get; } = new[]
        {
            new HomeTileViewModel("垃圾清理", "腾出 C 盘空间", 0, "M 4,6 H 16 M 8,6 V 4 H 12 V 6 M 5.5,6 L 6.3,16 H 13.7 L 14.5,6 M 8.5,9 V 13.5 M 11.5,9 V 13.5"),
            new HomeTileViewModel("系统优化", "关广告、改设置", Core.AppSettings.OptimizePage, "M 3.5,14.5 A 6.5,6.5 0 1 1 16.5,14.5 M 10,14.5 L 13,9.5 M 5.5,14.5 H 6.5 M 13.5,14.5 H 14.5"),
            new HomeTileViewModel("空间分析", "找出大文件", 1, "M 5,3 H 15 A 2,2 0 0 1 17,5 V 15 A 2,2 0 0 1 15,17 H 5 A 2,2 0 0 1 3,15 V 5 A 2,2 0 0 1 5,3 Z M 10,3 V 17 M 10,10 H 17 M 13.5,10 V 17"),
            new HomeTileViewModel("启动项", "开机更快", 2, "M 10,3 A 7,7 0 1 0 17,10 M 10,6.5 V 10 L 12.5,12.5 M 14,3 H 17 V 6 M 17,3 L 13.5,6.5"),
            new HomeTileViewModel("软件卸载", "卸得干净", 3, "M 4.5,3.5 H 8.5 A 1,1 0 0 1 9.5,4.5 V 8.5 A 1,1 0 0 1 8.5,9.5 H 4.5 A 1,1 0 0 1 3.5,8.5 V 4.5 A 1,1 0 0 1 4.5,3.5 Z M 11.5,3.5 H 15.5 A 1,1 0 0 1 16.5,4.5 V 8.5 A 1,1 0 0 1 15.5,9.5 H 11.5 A 1,1 0 0 1 10.5,8.5 V 4.5 A 1,1 0 0 1 11.5,3.5 Z M 4.5,10.5 H 8.5 A 1,1 0 0 1 9.5,11.5 V 15.5 A 1,1 0 0 1 8.5,16.5 H 4.5 A 1,1 0 0 1 3.5,15.5 V 11.5 A 1,1 0 0 1 4.5,10.5 Z M 11.5,13.5 H 16.5"),
            new HomeTileViewModel("常用工具", "装机必备", Core.AppSettings.ToolsPage, "M 4,7.5 H 16 A 1,1 0 0 1 17,8.5 V 15.5 A 1,1 0 0 1 16,16.5 H 4 A 1,1 0 0 1 3,15.5 V 8.5 A 1,1 0 0 1 4,7.5 Z M 7.5,7.5 V 5 A 1,1 0 0 1 8.5,4 H 11.5 A 1,1 0 0 1 12.5,5 V 7.5 M 3,11.5 H 17 M 8.5,10.5 V 12.5 M 11.5,10.5 V 12.5"),
        };

        public ICommand CopyCommand { get; }
        public ICommand OpenPageCommand { get; }

        private long? _lifetime;

        /// <summary>YCBox 在这台电脑上一共腾出的空间（第一次用到时读文件）。</summary>
        private long Lifetime => _lifetime ?? (_lifetime = Core.LifetimeStats.Total).Value;

        public bool HasLifetime => Lifetime > 0;
        public string LifetimeText => FluentCleaner.Models.ScanResult.FormatBytes(Lifetime);

        private void RefreshLifetime()
        {
            if (_preview)
                return;
            _lifetime = Core.LifetimeStats.Total;
            OnPropertyChanged(nameof(HasLifetime));
            OnPropertyChanged(nameof(LifetimeText));
        }

        /// <summary>系统盘可用空间不到 10%：容量条和数字用琥珀色。</summary>
        public bool IsDriveLow => _main.BarFree < 0.1;

        private static readonly Dictionary<string, string> SpecIcons = new Dictionary<string, string>
        {
            ["电脑型号"] = "M 3.5,4.5 H 16.5 V 13 H 3.5 Z M 7,16 H 13 M 10,13 V 16",
            ["操作系统"] = "M 3.5,4.5 L 9,3.8 V 9.5 H 3.5 Z M 11,3.5 L 16.5,2.8 V 9.5 H 11 Z M 3.5,11 H 9 V 16.2 L 3.5,15.5 Z M 11,11 H 16.5 V 17.2 L 11,16.5 Z",
            ["处理器"] = "M 6,6 H 14 V 14 H 6 Z M 8.5,8.5 H 11.5 V 11.5 H 8.5 Z M 8,3.5 V 6 M 12,3.5 V 6 M 8,14 V 16.5 M 12,14 V 16.5 M 3.5,8 H 6 M 3.5,12 H 6 M 14,8 H 16.5 M 14,12 H 16.5",
            ["主板"] = "M 3.5,3.5 H 16.5 V 16.5 H 3.5 Z M 6,6 H 10 V 10 H 6 Z M 12.5,6 H 14 M 12.5,8.5 H 14 M 6,13 H 14",
            ["内存"] = "M 2.5,6.5 H 17.5 V 12.5 H 2.5 Z M 5,8.5 V 10.5 M 8,8.5 V 10.5 M 11,8.5 V 10.5 M 14,8.5 V 10.5 M 4,12.5 V 14.5 M 16,12.5 V 14.5",
            ["显卡"] = "M 2.5,5.5 H 17.5 V 13.5 H 2.5 Z M 10.5,9.5 A 2.2,2.2 0 1 1 10.499,9.49 M 4.5,13.5 V 15.5 M 4.5,15.5 H 9",
            ["硬盘"] = "M 4.5,3.5 H 15.5 V 16.5 H 4.5 Z M 10,8.5 A 2.5,2.5 0 1 1 9.999,8.49 M 7,14 H 7.2",
            ["显示器"] = "M 2.5,4 H 17.5 V 13.5 H 2.5 Z M 10,13.5 V 16.5 M 6.5,16.5 H 13.5",
        };

        public bool IsLoading => _loading;
        public bool ShowSpecs => _loaded;

        /// <summary>“复制配置”按钮旁的提示（复制后显示几秒）。</summary>
        public string CopiedText
        {
            get => _copiedText;
            private set => SetProperty(ref _copiedText, value);
        }

        /// <summary>切到首页时读一次配置（只读，几百毫秒到几秒）。</summary>
        public void OnShown()
        {
            if (_loaded || _loading || _preview)
                return;
            _ = LoadAsync();
        }

        private async Task LoadAsync()
        {
            SetLoading(true);
            List<MachineSpec> specs;
            try
            {
                specs = await Task.Run(() => MachineInfo.Read());
            }
            catch (Exception)
            {
                specs = new List<MachineSpec>();
            }
            if (_preview)
                return; // 截图模式已经换成示例配置
            Fill(specs);
            SetLoading(false);
        }

        private void Fill(IEnumerable<MachineSpec> specs)
        {
            Specs.Clear();
            Cells.Clear();
            foreach (var s in specs)
            {
                Specs.Add(s);
                SpecIcons.TryGetValue(s.Label, out var icon);
                Cells.Add(new SpecCellViewModel(s, icon));
            }
            _loaded = true;
            OnPropertyChanged(nameof(ShowSpecs));
            CommandManager.InvalidateRequerySuggested();
        }

        private void SetLoading(bool loading)
        {
            _loading = loading;
            OnPropertyChanged(nameof(IsLoading));
        }

        private async void Copy()
        {
            try
            {
                Clipboard.SetText(MachineInfo.ToText(Specs));
                CopiedText = "已复制";
            }
            catch (Exception)
            {
                CopiedText = "没能复制，请再试一次";
            }
            await Task.Delay(2500);
            CopiedText = null;
        }

        // ---- 截图模式 ----

        /// <summary>用示例配置显示（截图里不出现跑截图那台机器的配置）。</summary>
        internal void ShowPreview(IEnumerable<MachineSpec> specs, long lifetime = 0)
        {
            _preview = true;
            _lifetime = lifetime;
            OnPropertyChanged(nameof(HasLifetime));
            OnPropertyChanged(nameof(LifetimeText));
            Fill(specs);
            SetLoading(false);
        }
    }
}

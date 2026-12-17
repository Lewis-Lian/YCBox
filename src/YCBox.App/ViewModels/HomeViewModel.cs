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
    /// <summary>首页：上面是“快速优化”入口（点了弹出分步对话框），下面是这台电脑的配置。</summary>
    public sealed class HomeViewModel : ObservableObject
    {
        private bool _loading;
        private bool _loaded;
        private bool _preview;
        private string _copiedText;

        public HomeViewModel(QuickStartViewModel quick)
        {
            Quick = quick;
            CopyCommand = new RelayCommand(_ => Copy(), _ => _loaded && Specs.Count > 0);
        }

        public QuickStartViewModel Quick { get; }

        public ObservableCollection<MachineSpec> Specs { get; } = new ObservableCollection<MachineSpec>();

        public ICommand CopyCommand { get; }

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
            foreach (var s in specs)
                Specs.Add(s);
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
        internal void ShowPreview(IEnumerable<MachineSpec> specs)
        {
            _preview = true;
            Fill(specs);
            SetLoading(false);
        }
    }
}

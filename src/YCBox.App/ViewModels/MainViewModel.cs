using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Windows.Data;
using System.Threading.Tasks;
using System.Windows;
using YCBox.App.Infrastructure;
using YCBox.Core;
using YCBox.Core.Engine;

namespace YCBox.App.ViewModels
{
    public sealed class MainViewModel : ObservableObject
    {
        private readonly Scanner _scanner = new Scanner();
        private readonly Cleaner _cleaner = new Cleaner();
        private string _statusText = "点击“开始扫描”，查找 C 盘中可以清理的垃圾文件。";
        private bool _isBusy;
        private bool _hasScanned;

        public MainViewModel()
        {
            // 只显示本机存在的项目（没装的软件不显示）
            foreach (var rule in RuleLoader.LoadBuiltIn().Where(Scanner.IsDetected))
            {
                var item = new RuleItemViewModel(rule);
                item.PropertyChanged += OnItemChanged;
                Items.Add(item);
            }

            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(RuleItemViewModel.Category)));

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsBusy);
            CleanCommand = new AsyncCommand(CleanAsync, () => !IsBusy && _hasScanned && SelectedBytes > 0);
        }

        public ObservableCollection<RuleItemViewModel> Items { get; } = new ObservableCollection<RuleItemViewModel>();
        public ICollectionView ItemsView { get; }
        public AsyncCommand ScanCommand { get; }
        public AsyncCommand CleanCommand { get; }

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set => SetProperty(ref _isBusy, value);
        }

        public long SelectedBytes => Items.Where(i => i.IsSelected).Sum(i => i.Bytes);
        public string SelectedSizeText => ByteFormatter.Format(SelectedBytes);

        private void OnItemChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(RuleItemViewModel.IsSelected) ||
                e.PropertyName == nameof(RuleItemViewModel.ScanResult))
            {
                OnPropertyChanged(nameof(SelectedBytes));
                OnPropertyChanged(nameof(SelectedSizeText));
            }
        }

        private async Task ScanAsync()
        {
            IsBusy = true;
            try
            {
                foreach (var item in Items)
                {
                    StatusText = "正在扫描：" + item.Name;
                    var rule = item.Rule;
                    item.ScanResult = await Task.Run(() => _scanner.Scan(rule));
                }

                _hasScanned = true;
                var total = Items.Sum(i => i.Bytes);
                StatusText = "扫描完成，共发现 " + ByteFormatter.Format(total) + " 可清理文件。";
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task CleanAsync()
        {
            var selected = Items.Where(i => i.IsSelected && i.ScanResult != null).ToList();
            var cautionNames = selected.Where(i => i.IsCaution).Select(i => i.Name).ToList();

            var message = "确定要清理选中的 " + selected.Count + " 项（约 " + SelectedSizeText + "）吗？\n删除后无法恢复。";
            if (cautionNames.Count > 0)
                message += "\n\n以下项目需谨慎清理：\n· " + string.Join("\n· ", cautionNames);

            if (MessageBox.Show(message, "确认清理", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;

            // 相关软件正在运行时，它占用的文件删不掉，提示用户先关闭
            var runningApps = selected
                .Where(i => ProcessChecker.FindRunning(i.Rule.Processes).Count > 0)
                .Select(i => i.Name)
                .ToList();
            if (runningApps.Count > 0)
            {
                var warning = "以下项目对应的软件正在运行，建议先关闭软件再清理，否则部分文件会被跳过：\n\n· "
                              + string.Join("\n· ", runningApps)
                              + "\n\n点击“确定”继续清理，点击“取消”返回。";
                if (MessageBox.Show(warning, "软件正在运行", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
                    return;
            }

            IsBusy = true;
            try
            {
                StatusText = "正在清理…";
                var results = selected.Select(i => i.ScanResult).ToList();
                var report = await Task.Run(() => _cleaner.Clean(results));

                foreach (var item in selected)
                    item.ScanResult = null;
                _hasScanned = false;

                StatusText = string.Format(
                    "清理完成：释放 {0}，删除 {1} 个文件，跳过 {2} 个（正在使用或无权限）。",
                    ByteFormatter.Format(report.FreedBytes), report.DeletedFiles, report.SkippedFiles);
            }
            catch (Exception ex)
            {
                StatusText = "清理出错：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core;

namespace YCBox.App.ViewModels
{
    public sealed class MainViewModel : ObservableObject
    {
        private readonly CleanupEngine _engine = new CleanupEngine();
        private string _statusText;
        private string _ruleInfoText;
        private bool _isBusy;

        public MainViewModel()
        {
            ItemsView = CollectionViewSource.GetDefaultView(Items);
            ItemsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupItemViewModel.Category)));

            ScanCommand = new AsyncCommand(ScanAsync, () => !IsBusy);
            CleanCommand = new AsyncCommand(CleanAsync, () => !IsBusy && SelectedBytes > 0);
            UpdateRulesCommand = new AsyncCommand(UpdateRulesAsync, () => !IsBusy);

            StatusText = "点击“开始扫描”，查找 C 盘中可以清理的垃圾文件。扫描只读取文件信息，不会删除任何东西。";
            RefreshRuleInfo();
        }

        public ObservableCollection<CleanupItemViewModel> Items { get; } = new ObservableCollection<CleanupItemViewModel>();
        public ICollectionView ItemsView { get; }
        public AsyncCommand ScanCommand { get; }
        public AsyncCommand CleanCommand { get; }
        public AsyncCommand UpdateRulesCommand { get; }

        public string StatusText
        {
            get => _statusText;
            private set => SetProperty(ref _statusText, value);
        }

        public string RuleInfoText
        {
            get => _ruleInfoText;
            private set => SetProperty(ref _ruleInfoText, value);
        }

        public bool IsBusy
        {
            get => _isBusy;
            private set => SetProperty(ref _isBusy, value);
        }

        public long SelectedBytes => Items.Where(i => i.IsSelected).Sum(i => i.Bytes);
        public string SelectedSizeText => ScanResult.FormatBytes(SelectedBytes);

        private void RefreshRuleInfo()
        {
            var path = RuleFiles.ResolveWinapp2();
            var source = path.StartsWith(RuleFiles.UserDir, StringComparison.OrdinalIgnoreCase) ? "已更新" : "内置";
            RuleInfoText = "规则库：Winapp2 " + RuleFiles.ReadVersion(path) + "（" + source + "）";
        }

        private void OnItemChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(CleanupItemViewModel.IsSelected))
                RaiseSelectionChanged();
        }

        private void RaiseSelectionChanged()
        {
            OnPropertyChanged(nameof(SelectedBytes));
            OnPropertyChanged(nameof(SelectedSizeText));
        }

        private async Task ScanAsync()
        {
            IsBusy = true;
            try
            {
                foreach (var old in Items)
                    old.PropertyChanged -= OnItemChanged;
                Items.Clear();
                RaiseSelectionChanged();

                var progress = new Progress<string>(text => StatusText = text);
                var results = await _engine.ScanAsync(progress);

                foreach (var result in results)
                {
                    var vm = new CleanupItemViewModel(result);
                    vm.PropertyChanged += OnItemChanged;
                    Items.Add(vm);
                }
                RaiseSelectionChanged();

                var total = results.Sum(r => r.Bytes);
                StatusText = string.Format("扫描完成：发现 {0} 项，共 {1}。已默认勾选安全的项目，带“注意”标记的请看说明后再决定。",
                    results.Count, ScanResult.FormatBytes(total));
            }
            catch (Exception ex)
            {
                StatusText = "扫描出错：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }

        private async Task CleanAsync()
        {
            var selected = Items.Where(i => i.IsSelected).ToList();
            var warned = selected.Where(i => i.HasWarning).Select(i => i.Name + "：" + i.Warning).ToList();

            var message = "确定要清理选中的 " + selected.Count + " 项（约 " + SelectedSizeText + "）吗？\n删除后无法恢复，建议先关闭正在运行的软件。";
            if (warned.Count > 0)
                message += "\n\n以下项目请注意：\n· " + string.Join("\n· ", warned);

            if (MessageBox.Show(message, "确认清理", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;

            IsBusy = true;
            try
            {
                var progress = new Progress<string>(text => StatusText = text);
                var summary = await _engine.CleanAsync(selected.Select(i => i.Item), progress);

                foreach (var item in selected)
                {
                    item.PropertyChanged -= OnItemChanged;
                    Items.Remove(item);
                }
                RaiseSelectionChanged();

                StatusText = "清理完成：释放 " + ScanResult.FormatBytes(summary.FreedBytes)
                             + "。正在使用的文件已自动跳过，可稍后重新扫描。";
                if (summary.Errors.Count > 0)
                    MessageBox.Show("部分项目清理失败：\n" + string.Join("\n", summary.Errors.Take(10)), "清理完成", MessageBoxButton.OK, MessageBoxImage.Warning);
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

        private async Task UpdateRulesAsync()
        {
            IsBusy = true;
            try
            {
                StatusText = "正在从 GitHub 下载最新规则库…";
                var result = await RuleUpdater.UpdateWinapp2Async();
                RefreshRuleInfo();
                StatusText = "规则库已更新到 " + result.Version + "，共 " + result.EntryCount + " 条规则。请重新扫描。";
            }
            catch (Exception ex)
            {
                StatusText = "规则库更新失败（继续使用当前规则库）：" + ex.Message;
            }
            finally
            {
                IsBusy = false;
            }
        }
    }
}

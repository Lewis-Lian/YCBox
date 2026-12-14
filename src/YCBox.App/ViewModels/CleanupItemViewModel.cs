using FluentCleaner.Models;
using YCBox.App.Infrastructure;
using YCBox.Core;

namespace YCBox.App.ViewModels
{
    public sealed class CleanupItemViewModel : ObservableObject
    {
        private bool _isSelected;

        public CleanupItemViewModel(CleanupItem item)
        {
            Item = item;
            _isSelected = item.DefaultSelected;
        }

        public CleanupItem Item { get; }
        public string Name => Item.Name;
        public string Category => Item.Category;
        public string Warning => Item.Warning;
        public bool HasWarning => !string.IsNullOrWhiteSpace(Item.Warning);
        public long Bytes => Item.Bytes;
        public string SizeText => ScanResult.FormatBytes(Item.Bytes);

        public string DetailText
        {
            get
            {
                if (Item.IsWindowsCleanup)
                    return "由 Windows 磁盘清理执行";
                var text = Item.FileCount + " 个文件";
                if (Item.RegistryCount > 0)
                    text += " · " + Item.RegistryCount + " 个注册表项";
                return text;
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}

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
        /// <summary>列表显示的短名称。</summary>
        public string Name => Item.ShortName ?? Item.Name;
        /// <summary>完整名称（含浏览器名），用于确认框和提示。</summary>
        public string FullName => Item.Name;
        public string Category => Item.Category;
        public string Warning => Item.Warning;
        public bool HasWarning => !string.IsNullOrWhiteSpace(Item.Warning);
        public long Bytes => Item.Bytes;
        public string SizeText => ScanResult.FormatBytes(Item.Bytes);

        public string DetailText
        {
            get
            {
                if (Item.IsLeftover)
                    return Item.Description;
                if (Item.IsWindowsCleanup)
                    return Item.Description != null ? Item.Description + " 由 Windows 自己清理。" : "由 Windows 磁盘清理执行。";
                var text = Item.FileCount.ToString("N0") + " 个文件";
                if (Item.RegistryCount > 0)
                    text += " · " + Item.RegistryCount.ToString("N0") + " 个注册表项";
                return text;
            }
        }

        private int _categoryRank;

        /// <summary>所在分类按大小的排名，清单按它排序，和左侧分类栏一致。</summary>
        public int CategoryRank
        {
            get => _categoryRank;
            set => SetProperty(ref _categoryRank, value);
        }

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}

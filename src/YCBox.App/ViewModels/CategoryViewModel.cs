using YCBox.App.Infrastructure;
using FluentCleaner.Models;

namespace YCBox.App.ViewModels
{
    /// <summary>左侧分类栏的一行：分类名、可释放大小、按大小成比例的细条。</summary>
    public sealed class CategoryViewModel : ObservableObject
    {
        private long _bytes;
        private double _ratio;
        private int _count;

        public CategoryViewModel(string name, string filter)
        {
            Name = name;
            Filter = filter;
        }

        public string Name { get; }

        /// <summary>筛选用的分类名；null 表示“全部”。</summary>
        public string Filter { get; }

        public long Bytes
        {
            get => _bytes;
            set
            {
                if (SetProperty(ref _bytes, value))
                    OnPropertyChanged(nameof(SizeText));
            }
        }

        public string SizeText => ScanResult.FormatBytes(Bytes);

        public int Count
        {
            get => _count;
            set => SetProperty(ref _count, value);
        }

        /// <summary>相对最大分类的比例，0–1。</summary>
        public double Ratio
        {
            get => _ratio;
            set
            {
                if (SetProperty(ref _ratio, value))
                    OnPropertyChanged(nameof(RestRatio));
            }
        }

        public double RestRatio => 1 - Ratio;

        private bool _isSelected;

        /// <summary>分类栏里是否选中（由 MainViewModel 维护，保证列表重建后选中项仍然显示）。</summary>
        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }
    }
}

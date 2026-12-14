using YCBox.App.Infrastructure;
using YCBox.Core;
using YCBox.Core.Models;

namespace YCBox.App.ViewModels
{
    public sealed class RuleItemViewModel : ObservableObject
    {
        private bool _isSelected;
        private RuleScanResult _scanResult;

        public RuleItemViewModel(CleanRule rule)
        {
            Rule = rule;
            _isSelected = rule.Risk == RiskLevel.Safe;
        }

        public CleanRule Rule { get; }
        public string Name => Rule.Name;
        public string Category => Rule.Category;
        public string Description => Rule.Description;
        public bool IsCaution => Rule.Risk == RiskLevel.Caution;

        public bool IsSelected
        {
            get => _isSelected;
            set => SetProperty(ref _isSelected, value);
        }

        public RuleScanResult ScanResult
        {
            get => _scanResult;
            set
            {
                if (SetProperty(ref _scanResult, value))
                {
                    OnPropertyChanged(nameof(SizeText));
                    OnPropertyChanged(nameof(FileCountText));
                }
            }
        }

        public long Bytes => _scanResult?.TotalBytes ?? 0;
        public string SizeText => _scanResult == null ? "—" : ByteFormatter.Format(_scanResult.TotalBytes);
        public string FileCountText => _scanResult == null ? "—" : _scanResult.FileCount + " 个";
    }
}

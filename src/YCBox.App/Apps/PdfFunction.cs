using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows.Input;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>PDF 工具里的一项功能。</summary>
    public enum PdfFunctionKind
    {
        ToWord,
        ToImages,
        ToText,
        ToScanned,
        WordToPdf,
        ExcelToPdf,
        PptToPdf,
        ImagesToPdf,
        Merge,
        Split,
    }

    /// <summary>左侧功能列表里的一项：名称、图标、接受哪些文件，以及这项功能自己的文件列表和结果。</summary>
    public sealed class PdfFunction : ObservableObject
    {
        private readonly PdfToolViewModel _owner;
        private bool _isAvailable = true;
        private string _unavailableText;
        private string _engineText;
        private string _resultText;
        private bool _resultOk;
        private string _lastOutput;

        internal PdfFunction(PdfToolViewModel owner, PdfFunctionKind kind, string name, string title, string summary, string icon,
            string[] accepts, string acceptText, string startText, bool separatorAbove = false, bool orderMatters = false)
        {
            _owner = owner;
            Kind = kind;
            Name = name;
            Title = title;
            Summary = summary;
            Icon = icon;
            Accepts = accepts;
            AcceptText = acceptText;
            StartText = startText;
            SeparatorAbove = separatorAbove;
            OrderMatters = orderMatters;
            OpenCommand = new RelayCommand(_ => _owner.Select(this));
            Files.CollectionChanged += (s, e) =>
            {
                OnPropertyChanged(nameof(HasFiles));
                OnPropertyChanged(nameof(FileCountText));
            };
        }

        public PdfFunctionKind Kind { get; }

        /// <summary>左侧列表和首页格子里的短名字：“转为 Word”。</summary>
        public string Name { get; }

        /// <summary>功能页的标题：“PDF 转 Word”。</summary>
        public string Title { get; }

        /// <summary>标题下面的一句话说明。</summary>
        public string Summary { get; }

        /// <summary>20×20 线条图标的路径数据。</summary>
        public string Icon { get; }

        /// <summary>接受的扩展名（小写，带点）。</summary>
        public string[] Accepts { get; }

        /// <summary>拖放区里“支持 .pdf 格式”的说明。</summary>
        public string AcceptText { get; }

        /// <summary>主按钮文字：“开始转换”“开始合并”。</summary>
        public string StartText { get; }

        /// <summary>左侧列表里在它上面画一条分隔线（分组）。</summary>
        public bool SeparatorAbove { get; }

        /// <summary>文件的先后顺序有意义（合并、图片转 PDF），列表里显示上移 / 下移。</summary>
        public bool OrderMatters { get; }

        public ObservableCollection<PdfFileItem> Files { get; } = new ObservableCollection<PdfFileItem>();
        public bool HasFiles => Files.Count > 0;
        public string FileCountText => "共 " + Files.Count + " 个文件";

        public ICommand OpenCommand { get; }

        /// <summary>当前打开的是这一项（左侧列表 RadioButton 绑定；取消选中时写 false，忽略）。</summary>
        public bool IsCurrent
        {
            get => ReferenceEquals(_owner.Current, this);
            set
            {
                if (value)
                    _owner.Select(this);
            }
        }

        internal void RaiseCurrent() => OnPropertyChanged(nameof(IsCurrent));

        /// <summary>本机能不能用（例如没装 Word）。</summary>
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                if (SetProperty(ref _isAvailable, value))
                    OnPropertyChanged(nameof(IsUnavailable));
            }
        }

        public bool IsUnavailable => !IsAvailable;

        /// <summary>不能用的原因和办法。</summary>
        public string UnavailableText
        {
            get => _unavailableText;
            internal set => SetProperty(ref _unavailableText, value);
        }

        private bool _canDownloadLibreOffice;

        /// <summary>用不了，但下载 LibreOffice 后就能用。</summary>
        public bool CanDownloadLibreOffice
        {
            get => _canDownloadLibreOffice;
            internal set => SetProperty(ref _canDownloadLibreOffice, value);
        }

        /// <summary>“使用本机的 Microsoft Word 转换”这类说明。</summary>
        public string EngineText
        {
            get => _engineText;
            internal set => SetProperty(ref _engineText, value);
        }

        /// <summary>上一次处理的结果（“全部完成：3 个文件”）。</summary>
        public string ResultText
        {
            get => _resultText;
            internal set
            {
                if (SetProperty(ref _resultText, value))
                    OnPropertyChanged(nameof(HasResult));
            }
        }

        public bool HasResult => !string.IsNullOrEmpty(ResultText);

        /// <summary>结果是不是全部成功（决定用绿色勾还是琥珀色叹号）。</summary>
        public bool ResultOk
        {
            get => _resultOk;
            internal set => SetProperty(ref _resultOk, value);
        }

        /// <summary>最后生成的文件或文件夹（“打开所在文件夹”用）。</summary>
        public string LastOutput
        {
            get => _lastOutput;
            internal set => SetProperty(ref _lastOutput, value);
        }

        public bool Accept(string path)
        {
            var ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            return Accepts.Contains(ext);
        }

        /// <summary>打开文件对话框的筛选条件。</summary>
        public string DialogFilter
        {
            get
            {
                var patterns = string.Join(";", Accepts.Select(e => "*" + e));
                return "支持的文件|" + patterns + "|所有文件|*.*";
            }
        }
    }
}

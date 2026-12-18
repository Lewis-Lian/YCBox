using System.Windows;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>我的应用 → PDF 工具。</summary>
    public partial class PdfToolWindow : Window
    {
        public PdfToolWindow() : this(new PdfToolViewModel(), detectOffice: true)
        {
        }

        internal PdfToolWindow(PdfToolViewModel vm, bool detectOffice)
        {
            InitializeComponent();
            DataContext = vm;
            // 以管理员身份运行时 WPF 收不到从资源管理器拖进来的文件，改用 WM_DROPFILES
            ElevatedDrop.Attach(this, files => vm.Drop(files));
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
            // 关窗口就停下正在做的转换（后台开的 Office 也会被结束）
            Closed += (s, e) => { vm.CancelWork(); vm.CancelDownload(); };
            if (detectOffice)
                Loaded += (s, e) => vm.DetectOffice();
        }

        private PdfToolViewModel Vm => (PdfToolViewModel)DataContext;

        private void Content_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && Vm.IsIdle ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void Content_Drop(object sender, DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                Activate();
                Vm.Drop(files);
            }
            e.Handled = true;
        }
    }
}

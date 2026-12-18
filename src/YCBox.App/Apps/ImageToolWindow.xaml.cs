using System.Windows;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>我的应用 → 图片压缩 / 格式转换。</summary>
    public partial class ImageToolWindow : Window
    {
        public ImageToolWindow() : this(new ImageToolViewModel())
        {
        }

        internal ImageToolWindow(ImageToolViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
            Closed += (s, e) => vm.CancelWork();
        }

        private ImageToolViewModel Vm => (ImageToolViewModel)DataContext;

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

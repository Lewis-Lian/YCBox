using System.Windows;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>办公应用 → 批量重命名。</summary>
    public partial class RenameWindow : Window
    {
        public RenameWindow() : this(new RenameViewModel())
        {
        }

        internal RenameWindow(RenameViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            // 以管理员身份运行时 WPF 收不到从资源管理器拖进来的文件，改用 WM_DROPFILES
            ElevatedDrop.Attach(this, files => vm.Drop(files));
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
        }

        private RenameViewModel Vm => (RenameViewModel)DataContext;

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

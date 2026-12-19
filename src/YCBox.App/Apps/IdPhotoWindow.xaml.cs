using System.Windows;
using System.Windows.Input;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>办公应用 → 证件照。</summary>
    public partial class IdPhotoWindow : Window
    {
        private Point? _dragFrom;

        public IdPhotoWindow() : this(new IdPhotoViewModel())
        {
        }

        internal IdPhotoWindow(IdPhotoViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            // 以管理员身份运行时 WPF 收不到从资源管理器拖进来的文件，改用 WM_DROPFILES
            ElevatedDrop.Attach(this, files => vm.Drop(files));
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
            Closed += (s, e) => vm.Close();
        }

        private IdPhotoViewModel Vm => (IdPhotoViewModel)DataContext;

        // ---- 拖动、滚轮缩放（坐标用证件照框自己的，Viewbox 缩小了也对得上） ----

        private void Frame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragFrom = e.GetPosition(Frame);
            Frame.CaptureMouse();
            e.Handled = true;
        }

        private void Frame_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragFrom == null || e.LeftButton != MouseButtonState.Pressed)
                return;
            var now = e.GetPosition(Frame);
            Vm.DragBy(now.X - _dragFrom.Value.X, now.Y - _dragFrom.Value.Y);
            _dragFrom = now;
        }

        private void Frame_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _dragFrom = null;
            Frame.ReleaseMouseCapture();
        }

        private void Frame_MouseWheel(object sender, MouseWheelEventArgs e)
        {
            Vm.ZoomBy(e.Delta > 0 ? 1.06 : 1 / 1.06);
            e.Handled = true;
        }

        // ---- 拖入照片 ----

        private void Content_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !Vm.IsBusy ? DragDropEffects.Copy : DragDropEffects.None;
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

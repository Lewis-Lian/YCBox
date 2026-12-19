using System.Windows;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>办公应用 → 图片转文字。</summary>
    public partial class OcrWindow : Window
    {
        public OcrWindow() : this(new OcrViewModel(), loadLanguages: true)
        {
        }

        internal OcrWindow(OcrViewModel vm, bool loadLanguages)
        {
            InitializeComponent();
            DataContext = vm;
            // 以管理员身份运行时 WPF 收不到从资源管理器拖进来的文件，改用 WM_DROPFILES
            ElevatedDrop.Attach(this, files => vm.Drop(files));
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
            if (loadLanguages)
                Loaded += (s, e) => vm.LoadLanguages();
        }

        private OcrViewModel Vm => (OcrViewModel)DataContext;

        private void Content_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && Vm.CanUse && !Vm.IsBusy ? DragDropEffects.Copy : DragDropEffects.None;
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

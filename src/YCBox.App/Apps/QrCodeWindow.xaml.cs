using System.Windows;
using YCBox.App.Infrastructure;

namespace YCBox.App.Apps
{
    /// <summary>我的应用 → 二维码生成。</summary>
    public partial class QrCodeWindow : Window
    {
        public QrCodeWindow() : this(new QrCodeViewModel())
        {
        }

        internal QrCodeWindow(QrCodeViewModel vm)
        {
            InitializeComponent();
            DataContext = vm;
            SourceInitialized += (s, e) => MaximizeFix.Attach(this);
            Closed += (s, e) => vm.Close();
        }
    }
}

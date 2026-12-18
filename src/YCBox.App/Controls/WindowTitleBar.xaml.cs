using System.Windows;
using System.Windows.Controls;

namespace YCBox.App.Controls
{
    /// <summary>小工具窗口的自绘标题栏。</summary>
    public partial class WindowTitleBar : UserControl
    {
        public WindowTitleBar()
        {
            InitializeComponent();
        }

        private Window Host => Window.GetWindow(this);

        private void Minimize_Click(object sender, RoutedEventArgs e)
        {
            if (Host != null)
                SystemCommands.MinimizeWindow(Host);
        }

        private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
        {
            var w = Host;
            if (w == null)
                return;
            if (w.WindowState == WindowState.Maximized)
                SystemCommands.RestoreWindow(w);
            else
                SystemCommands.MaximizeWindow(w);
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            if (Host != null)
                SystemCommands.CloseWindow(Host);
        }
    }
}

using System;
using System.Windows;
using YCBox.App.ViewModels;

namespace YCBox.App
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            DataContext = new MainViewModel();
            SourceInitialized += (s, e) => FitToWorkArea();
        }

        /// <summary>老电脑常见 1366×768 + 125% 缩放，工作区只有约 574 高，窗口要缩到放得下。</summary>
        private void FitToWorkArea()
        {
            var area = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth, Math.Min(Width, area.Width));
            Height = Math.Max(MinHeight, Math.Min(Height, area.Height));
            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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

        private SpaceViewModel Space => ((MainViewModel)DataContext).Space;

        // 空间分析列表：双击 / Enter 进入文件夹，Backspace 回到上一级
        private void SpaceList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if ((sender as ListBox)?.SelectedItem is SpaceRowViewModel row && row.CanOpen)
                Space.OpenCommand.Execute(row);
        }

        private void SpaceList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && (sender as ListBox)?.SelectedItem is SpaceRowViewModel row && row.CanOpen)
            {
                Space.OpenCommand.Execute(row);
                e.Handled = true;
            }
            else if (e.Key == Key.Back && Space.UpCommand.CanExecute(null))
            {
                Space.UpCommand.Execute(null);
                e.Handled = true;
            }
            else if (e.Key == Key.Delete && Space.RequestDeleteCommand.CanExecute(null))
            {
                Space.RequestDeleteCommand.Execute(null);
                e.Handled = true;
            }
        }

        // 删除确认面板：出现时焦点放到“移到回收站”，Esc 取消；关闭后焦点回到列表
        private void ConfirmLayer_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue)
                Dispatcher.BeginInvoke(new System.Action(() => RecycleButton.Focus()), System.Windows.Threading.DispatcherPriority.Input);
            else
                SpaceList.Focus();
        }

        private void ConfirmLayer_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !Space.IsDeleting)
            {
                Space.CancelDeleteCommand.Execute(null);
                e.Handled = true;
            }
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

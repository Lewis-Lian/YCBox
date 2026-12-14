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
        }
    }
}

using System.Windows;
using Wpf.Ui.Controls;

namespace CzurScannerApp
{
    public partial class MainWindow : FluentWindow
    {
        private readonly HomePage _homePage;
        private readonly ScanPage _scanPage;

        public MainWindow()
        {
            InitializeComponent();
            _homePage = new HomePage();
            _scanPage = new ScanPage();
            MainFrame.Navigate(_homePage);
        }

        public void NavigateToHome() => MainFrame.Navigate(_homePage);
        public void NavigateToScan() => MainFrame.Navigate(_scanPage);
    }
}
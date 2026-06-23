using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace CzurScannerApp
{
    public partial class HomePage : Page
    {
        public HomePage()
        {
            InitializeComponent();
            ContentGrid.Opacity = 0;
            Loaded += (s, e) =>
            {
                var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                ContentGrid.BeginAnimation(OpacityProperty, fadeIn);
            };
        }

        private void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            if (System.Windows.Window.GetWindow(this) is MainWindow w)
                w.NavigateToScan();
        }
    }
}

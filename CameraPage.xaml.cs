using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using DirectShowLib;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace CzurScannerApp
{
    public partial class CameraPage : Page
    {
        private VideoCapture? _capture;
        private Mat? _frame;
        private CancellationTokenSource? _cancellationTokenSource;
        private bool _isCameraRunning;

        public class CameraInfo
        {
            public int Index { get; set; }
            public string Name { get; set; } = string.Empty;
        }

        public CameraPage()
        {
            InitializeComponent();
            _frame = new Mat();
            LoadCameras();
        }

        private void LoadCameras()
        {
            CmbCameras.Items.Clear();
            var videoDevices = DsDevice.GetDevicesOfCat(FilterCategory.VideoInputDevice);
            for (int i = 0; i < videoDevices.Length; i++)
            {
                CmbCameras.Items.Add(new CameraInfo { Index = i, Name = videoDevices[i].Name });
            }
            if (CmbCameras.Items.Count > 0)
            {
                CmbCameras.SelectedIndex = 0;
            }
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            LoadCameras();
        }

        private async void BtnStartCamera_Click(object sender, RoutedEventArgs e)
        {
            if (_isCameraRunning) return;

            if (CmbCameras.SelectedItem is not CameraInfo selectedCamera)
            {
                MessageBox.Show("Vui lòng chọn thiết bị camera.");
                return;
            }

            _capture = new VideoCapture(selectedCamera.Index);
            
            // Set high resolution for document scanning
            _capture.Set(VideoCaptureProperties.FrameWidth, 1920);
            _capture.Set(VideoCaptureProperties.FrameHeight, 1080);

            if (!_capture.IsOpened())
            {
                MessageBox.Show("Không thể mở camera này.");
                return;
            }

            _isCameraRunning = true;
            PlaceholderText.Visibility = Visibility.Collapsed;
            _cancellationTokenSource = new CancellationTokenSource();

            try
            {
                await Task.Run(() => CaptureLoop(_cancellationTokenSource.Token));
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void CaptureLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _capture != null && _capture.IsOpened())
            {
                _capture.Read(_frame);
                if (_frame != null && !_frame.Empty())
                {
                    Dispatcher.Invoke(() =>
                    {
                        CameraImage.Source = _frame.ToWriteableBitmap();
                    });
                }
                Thread.Sleep(30);
            }
        }

        private void BtnStopCamera_Click(object sender, RoutedEventArgs e)
        {
            StopCamera();
        }

        private void BtnCapture_Click(object sender, RoutedEventArgs e)
        {
            if (_frame != null && !_frame.Empty())
            {
                string filename = $"Scan_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
                string path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), filename);
                Cv2.ImWrite(path, _frame);
                MessageBox.Show($"Đã lưu ảnh vào: {path}");
            }
            else
            {
                MessageBox.Show("Chưa có hình ảnh camera để chụp.");
            }
        }

        private void StopCamera()
        {
            if (!_isCameraRunning) return;

            _isCameraRunning = false;
            _cancellationTokenSource?.Cancel();
            Thread.Sleep(100);
            
            _capture?.Release();
            _capture?.Dispose();
            _capture = null;

            CameraImage.Source = null;
            PlaceholderText.Visibility = Visibility.Visible;
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            if (System.Windows.Window.GetWindow(this) is MainWindow mainWindow)
            {
                mainWindow.NavigateToHome();
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            StopCamera();
        }
    }
}

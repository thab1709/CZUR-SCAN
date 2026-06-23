using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DirectShowLib;
using OpenCvSharp;
using OpenCvSharp.WpfExtensions;

namespace CzurScannerApp
{
    public enum ScanMode { NaturalColor, CleanDocument, HighQuality }

    public partial class ScanPage : Page
    {
        // ── Camera ──────────────────────────────────────────────────────────
        private VideoCapture? _capture;
        private readonly Mat _liveFrame = new Mat();
        private CancellationTokenSource? _cts;
        private bool _running;

        // ── Camera adjustments ─────────────────────────────────────────
        // Store zoom as integer * 100 (e.g. 150 = 1.5x) for volatile safety
        private volatile int _zoomX100  = 100; // 100 = 1.0x
        private volatile int _brightness = 0;   // -64 .. +64

        // ── Result ──────────────────────────────────────────────────────────
        private Mat? _lastResult;
        private readonly string _saveFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "CzurScans");

        public class CameraInfo
        {
            public int Index { get; set; }
            public string Name { get; set; } = "";
        }

        public ScanPage()
        {
            InitializeComponent();
            Directory.CreateDirectory(_saveFolder);
            LoadCameras();
        }

        // ── Device list ─────────────────────────────────────────────────────
        private void LoadCameras()
        {
            CmbCameras.Items.Clear();
            var devs = DsDevice.GetDevicesOfCat(FilterCategory.VideoInputDevice);
            for (int i = 0; i < devs.Length; i++)
                CmbCameras.Items.Add(new CameraInfo { Index = i, Name = devs[i].Name });
            if (CmbCameras.Items.Count > 0) CmbCameras.SelectedIndex = 0;
        }

        private void BtnRefreshCameras_Click(object sender, RoutedEventArgs e) => LoadCameras();

        // ── Camera start / stop ─────────────────────────────────────────────
        private async void BtnStartCam_Click(object sender, RoutedEventArgs e)
        {
            if (_running) return;
            if (CmbCameras.SelectedItem is not CameraInfo cam)
            {
                MessageBox.Show("Vui lòng chọn thiết bị camera."); return;
            }

            _capture = new VideoCapture(cam.Index);
            _capture.Set(VideoCaptureProperties.FrameWidth, 1920);
            _capture.Set(VideoCaptureProperties.FrameHeight, 1080);

            if (!_capture.IsOpened())
            {
                MessageBox.Show("Không mở được camera. Kiểm tra kết nối CZUR."); return;
            }

            _running = true;
            _cts = new CancellationTokenSource();
            BtnStartCam.IsEnabled = false;
            BtnStopCam.IsEnabled = true;
            BtnScanNow.IsEnabled = true;
            SetStatus("🟢 Camera đang chạy", Color.FromRgb(0, 150, 30));

            try { await Task.Run(() => LiveLoop(_cts.Token)); }
            catch (OperationCanceledException) { }
        }

        private void LiveLoop(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _capture != null && _capture.IsOpened())
            {
                lock (_liveFrame)
                    _capture.Read(_liveFrame);

                if (!_liveFrame.Empty())
                {
                    double zoom = _zoomX100 / 100.0;
                    var display = ApplyZoom(_liveFrame, zoom);

                    // Software brightness: guaranteed to work on all drivers
                    int bright = _brightness;
                    if (bright != 0)
                    {
                        var brightened = new Mat();
                        display.ConvertTo(brightened, -1, 1.0, bright);
                        display.Dispose();
                        display = brightened;
                    }

                    var bmp = display.ToBitmapSource();
                    display.Dispose();
                    bmp.Freeze();
                    Dispatcher.BeginInvoke(() => LiveImage.Source = bmp);
                }
                Thread.Sleep(33);
            }
        }

        private void BtnStopCam_Click(object sender, RoutedEventArgs e) => StopCamera();

        // ── Light / Brightness ────────────────────────────────────────────
        private void SliderBrightness_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (_capture == null || !_capture.IsOpened()) { UpdateBrightnessUi(); return; }
            _brightness = (int)e.NewValue;
            _capture.Set(VideoCaptureProperties.Brightness, _brightness);
            UpdateBrightnessUi();
        }

        private void BtnBrightUp_Click(object sender, RoutedEventArgs e)
        {
            SliderBrightness.Value = Math.Min(SliderBrightness.Maximum, SliderBrightness.Value + 8);
        }

        private void BtnBrightDown_Click(object sender, RoutedEventArgs e)
        {
            SliderBrightness.Value = Math.Max(SliderBrightness.Minimum, SliderBrightness.Value - 8);
        }

        private void UpdateBrightnessUi()
        {
            if (TxtBrightness != null)
                TxtBrightness.Text = _brightness.ToString("+0;-0;0");
        }

        // ── Zoom ──────────────────────────────────────────────────────
        private void SliderZoom_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _zoomX100 = (int)(e.NewValue * 100);
            if (TxtZoom != null) TxtZoom.Text = $"{e.NewValue:F1}x";
        }

        private void BtnZoomIn_Click(object sender, RoutedEventArgs e)
        {
            SliderZoom.Value = Math.Min(SliderZoom.Maximum, SliderZoom.Value + 0.5);
        }

        private void BtnZoomOut_Click(object sender, RoutedEventArgs e)
        {
            SliderZoom.Value = Math.Max(SliderZoom.Minimum, SliderZoom.Value - 0.5);
        }

        private void BtnCamReset_Click(object sender, RoutedEventArgs e)
        {
            SliderBrightness.Value = 0;
            SliderZoom.Value       = 1.0;
            _zoomX100 = 100;
            if (_capture != null && _capture.IsOpened())
                _capture.Set(VideoCaptureProperties.Brightness, 0);
        }

        /// <summary>
        /// Digital zoom: crop the center (1/zoom) area then scale back up.
        /// </summary>
        private static Mat ApplyZoom(Mat src, double zoom)
        {
            if (zoom <= 1.0) return src.Clone();

            int cx = src.Width  / 2;
            int cy = src.Height / 2;
            int w  = (int)(src.Width  / zoom);
            int h  = (int)(src.Height / zoom);
            int x  = cx - w / 2;
            int y  = cy - h / 2;

            // clamp
            x = Math.Max(0, Math.Min(x, src.Width  - w));
            y = Math.Max(0, Math.Min(y, src.Height - h));

            var roi    = new OpenCvSharp.Rect(x, y, w, h);
            var cropped = new Mat(src, roi);
            var result  = new Mat();
            Cv2.Resize(cropped, result, new OpenCvSharp.Size(src.Width, src.Height),
                       interpolation: InterpolationFlags.Linear);
            cropped.Dispose();
            return result;
        }

        private void StopCamera()
        {
            if (!_running) return;
            _running = false;
            _cts?.Cancel();
            Thread.Sleep(150);
            _capture?.Release(); _capture?.Dispose(); _capture = null;
            Dispatcher.Invoke(() =>
            {
                LiveImage.Source = null;
                BtnStartCam.IsEnabled = true;
                BtnStopCam.IsEnabled = false;
                BtnScanNow.IsEnabled = false;
                SetStatus("⏹ Camera đã dừng", Color.FromRgb(120, 120, 120));
            });
        }

        // ── SCAN button ─────────────────────────────────────────────────────
        private async void BtnScan_Click(object sender, RoutedEventArgs e)
        {
            Mat snapshot;
            lock (_liveFrame)
            {
                if (_liveFrame.Empty()) { MessageBox.Show("Chưa có hình từ camera."); return; }
                snapshot = _liveFrame.Clone();
            }

            // Read scan mode from ComboBox
            ScanMode mode = CmbScanMode.SelectedIndex switch
            {
                1 => ScanMode.CleanDocument,
                2 => ScanMode.HighQuality,
                _ => ScanMode.NaturalColor,
            };

            BtnScanNow.IsEnabled = false;
            SetStatus("⏳ Đang xử lý scan...", Color.FromRgb(220, 100, 0));
            ResultPlaceholder.Visibility = Visibility.Visible;
            ScanResultImage.Source = null;

            try
            {
                bool autoDetect = ChkAutoDetect.IsChecked == true;
                Mat result = await Task.Run(() => ProcessScan(snapshot, autoDetect, mode));

                _lastResult?.Dispose();
                _lastResult = result;

                var bmp = result.ToBitmapSource();
                bmp.Freeze();
                ScanResultImage.Source = bmp;
                ResultPlaceholder.Visibility = Visibility.Collapsed;

                BtnSaveJpg.IsEnabled    = true;
                BtnSavePng.IsEnabled    = true;
                BtnOpenFolder.IsEnabled = true;
                SetStatus($"✅ Scan xong ({result.Width}×{result.Height}px) – chế độ: {mode}",
                          Color.FromRgb(0, 130, 50));
            }
            catch (Exception ex)
            {
                SetStatus($"❌ Lỗi: {ex.Message}", Color.FromRgb(200, 0, 0));
                MessageBox.Show($"Lỗi xử lý scan:\n{ex.Message}", "Lỗi",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                BtnScanNow.IsEnabled = true;
            }
        }

        // ── Scan pipeline ───────────────────────────────────────────────────
        private static Mat ProcessScan(Mat src, bool autoDetect, ScanMode mode)
        {
            Mat output;

            if (autoDetect)
            {
                const int TARGET_W = 800;
                double scale = (double)TARGET_W / src.Width;
                using var thumb = src.Resize(new OpenCvSharp.Size(TARGET_W, (int)(src.Height * scale)));
                var corners = DetectDocumentCorners(thumb);

                if (corners != null && corners.Length == 4)
                {
                    for (int i = 0; i < corners.Length; i++)
                        corners[i] = new OpenCvSharp.Point(
                            (int)(corners[i].X / scale),
                            (int)(corners[i].Y / scale));
                    output = PerspectiveTransform(src, corners);
                }
                else
                {
                    output = src.Clone();
                }
            }
            else
            {
                output = src.Clone();
            }

            src.Dispose();

            output = mode switch
            {
                ScanMode.NaturalColor  => EnhanceNaturalColor(output),
                ScanMode.CleanDocument => EnhanceCleanDocument(output),
                ScanMode.HighQuality   => EnhanceHighQuality(output),
                _                      => output,
            };

            return output;
        }

        // ── Contour detection ───────────────────────────────────────────────
        private static OpenCvSharp.Point[]? DetectDocumentCorners(Mat src)
        {
            using var gray    = new Mat();
            using var blurred = new Mat();
            using var edges   = new Mat();

            Cv2.CvtColor(src, gray, ColorConversionCodes.BGR2GRAY);
            Cv2.GaussianBlur(gray, blurred, new OpenCvSharp.Size(5, 5), 0);
            Cv2.Canny(blurred, edges, 75, 200);

            using var kernel = Cv2.GetStructuringElement(MorphShapes.Rect, new OpenCvSharp.Size(3, 3));
            Cv2.Dilate(edges, edges, kernel, iterations: 1);

            Cv2.FindContours(edges, out var contours, out _,
                RetrievalModes.External, ContourApproximationModes.ApproxSimple);

            double minArea = src.Rows * src.Cols * 0.08;
            OpenCvSharp.Point[]? best = null;
            double bestArea = 0;

            foreach (var c in contours)
            {
                double area = Cv2.ContourArea(c);
                if (area < minArea || area <= bestArea) continue;

                double peri = Cv2.ArcLength(c, true);
                var approx = Cv2.ApproxPolyDP(c, 0.02 * peri, true);

                if (approx.Length == 4)
                {
                    best = approx;
                    bestArea = area;
                }
            }
            return best;
        }

        private static Mat PerspectiveTransform(Mat src, OpenCvSharp.Point[] corners)
        {
            var ord = OrderPoints(corners);
            int W = (int)Math.Max(Dist(ord[2], ord[3]), Dist(ord[1], ord[0]));
            int H = (int)Math.Max(Dist(ord[1], ord[2]), Dist(ord[0], ord[3]));

            if (W < 10 || H < 10) return src.Clone();

            var srcPts = new Point2f[]
            {
                new((float)ord[0].X, (float)ord[0].Y),
                new((float)ord[1].X, (float)ord[1].Y),
                new((float)ord[2].X, (float)ord[2].Y),
                new((float)ord[3].X, (float)ord[3].Y),
            };
            var dstPts = new Point2f[]
            {
                new(0, 0), new(W, 0), new(W, H), new(0, H),
            };

            var dst = new Mat();
            using var M = Cv2.GetPerspectiveTransform(srcPts, dstPts);
            Cv2.WarpPerspective(src, dst, M, new OpenCvSharp.Size(W, H));
            return dst;
        }

        private static OpenCvSharp.Point[] OrderPoints(OpenCvSharp.Point[] pts)
        {
            int tlIdx = 0, brIdx = 0, trIdx = 0, blIdx = 0;
            int minSum = int.MaxValue, maxSum = int.MinValue;
            int minDif = int.MaxValue, maxDif = int.MinValue;
            for (int i = 0; i < pts.Length; i++)
            {
                int s = pts[i].X + pts[i].Y;
                int d = pts[i].X - pts[i].Y;
                if (s < minSum) { minSum = s; tlIdx = i; }
                if (s > maxSum) { maxSum = s; brIdx = i; }
                if (d < minDif) { minDif = d; blIdx = i; }
                if (d > maxDif) { maxDif = d; trIdx = i; }
            }
            return [pts[tlIdx], pts[trIdx], pts[brIdx], pts[blIdx]];
        }

        private static double Dist(OpenCvSharp.Point a, OpenCvSharp.Point b)
            => Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));

        // ── Enhancement modes ───────────────────────────────────────────────

        /// <summary>
        /// 🎨 Màu tự nhiên: normalize nhẹ, tăng sáng 5% — gần nhất với ảnh gốc.
        /// </summary>
        private static Mat EnhanceNaturalColor(Mat src)
        {
            var result = new Mat();
            Cv2.Normalize(src, result, 0, 255, NormTypes.MinMax);
            result.ConvertTo(result, -1, 1.05, 5);
            src.Dispose();
            return result;
        }

        /// <summary>
        /// 📄 Tài liệu sạch: bilateral filter + adaptive threshold → chữ đen nền trắng.
        /// </summary>
        private static Mat EnhanceCleanDocument(Mat src)
        {
            using var gray     = new Mat();
            using var denoised = new Mat();
            Cv2.CvtColor(src, gray, ColorConversionCodes.BGR2GRAY);
            Cv2.BilateralFilter(gray, denoised, 9, 75, 75);

            var result = new Mat();
            Cv2.AdaptiveThreshold(denoised, result, 255,
                AdaptiveThresholdTypes.GaussianC, ThresholdTypes.Binary, 21, 10);
            Cv2.CvtColor(result, result, ColorConversionCodes.GRAY2BGR);

            src.Dispose();
            return result;
        }

        /// <summary>
        /// 🖼 Chất lượng cao: CLAHE nhẹ (clip=1.5) + unsharp mask nhẹ (alpha=1.2).
        /// </summary>
        private static Mat EnhanceHighQuality(Mat src)
        {
            using var lab = new Mat();
            Cv2.CvtColor(src, lab, ColorConversionCodes.BGR2Lab);
            Cv2.Split(lab, out var channels);

            using var clahe = Cv2.CreateCLAHE(clipLimit: 1.5, tileGridSize: new OpenCvSharp.Size(8, 8));
            clahe.Apply(channels[0], channels[0]);
            Cv2.Merge(channels, lab);
            foreach (var ch in channels) ch.Dispose();

            var result = new Mat();
            Cv2.CvtColor(lab, result, ColorConversionCodes.Lab2BGR);

            using var blurred = new Mat();
            Cv2.GaussianBlur(result, blurred, new OpenCvSharp.Size(0, 0), 2);
            Cv2.AddWeighted(result, 1.2, blurred, -0.2, 0, result);

            src.Dispose();
            return result;
        }

        // ── Save / Open ─────────────────────────────────────────────────────
        private void BtnSaveJpg_Click(object sender, RoutedEventArgs e) => Save(".jpg");
        private void BtnSavePng_Click(object sender, RoutedEventArgs e) => Save(".png");

        private void Save(string ext)
        {
            if (_lastResult == null) return;
            var path = Path.Combine(_saveFolder, $"Scan_{DateTime.Now:yyyyMMdd_HHmmss}{ext}");
            ImageEncodingParam[] parms = ext == ".jpg"
                ? [new ImageEncodingParam(ImwriteFlags.JpegQuality, 95)]
                : [];
            Cv2.ImWrite(path, _lastResult, parms);
            SetStatus($"💾 Đã lưu: {Path.GetFileName(path)}", Color.FromRgb(0, 100, 180));
        }

        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
            => Process.Start("explorer.exe", _saveFolder);

        private void SetStatus(string text, Color color)
        {
            StatusText.Text = text;
            StatusDot.Fill = new SolidColorBrush(color);
        }

        private void BtnBack_Click(object sender, RoutedEventArgs e)
        {
            if (System.Windows.Window.GetWindow(this) is MainWindow w) w.NavigateToHome();
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e) => StopCamera();
    }
}

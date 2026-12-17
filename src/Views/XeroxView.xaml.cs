using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShopDesk.Core;
using D = System.Drawing;

namespace ShopDesk.Views
{
    /// <summary>Photocopy through the scanner and printer, so every copy is counted in the day book.</summary>
    public partial class XeroxView : UserControl
    {
        private int _copies = 1;
        private int _light;
        private bool _busy;
        private ScanResult _last;
        private bool _lastColor;
        private D.Bitmap _front, _back;
        private double _frontDpi, _backDpi;
        private PrintSession _session;
        private readonly bool _ready;

        public XeroxView()
        {
            InitializeComponent();
            _ready = true;
            UpdatePrice();
        }

        private bool IdMode => ModeId.IsChecked == true;
        private bool Color => Col.IsChecked == true;

        private void Mode_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            NormalOpts.Visibility = NormalButtons.Visibility = IdMode ? Visibility.Collapsed : Visibility.Visible;
            IdButtons.Visibility = IdMode ? Visibility.Visible : Visibility.Collapsed;
            SetStatus(IdMode ? "കാർഡ് ഗ്ലാസിൽ എവിടെയും വയ്ക്കാം. മുൻവശം താഴേക്ക് വച്ച് മൂടി അടച്ച് '1' അമർത്തുക." : null, "Accent");
            ShowPreview();
            UpdatePrice();
        }

        private void Option_Changed(object sender, RoutedEventArgs e) { if (_ready) UpdatePrice(); }
        private void Minus_Click(object sender, RoutedEventArgs e) { if (_copies > 1) _copies--; UpdatePrice(); }
        private void Plus_Click(object sender, RoutedEventArgs e) { if (_copies < 99) _copies++; UpdatePrice(); }

        private void Darker_Click(object sender, RoutedEventArgs e) { if (_light > -2) _light--; ShowLight(); }
        private void Lighter_Click(object sender, RoutedEventArgs e) { if (_light < 2) _light++; ShowLight(); }

        private void ShowLight()
        {
            LightText.Text = _light switch { -2 => "വളരെ കടുപ്പം", -1 => "കടുപ്പം", 1 => "ഇളം", 2 => "വളരെ ഇളം", _ => "സാധാരണ" };
            ShowPreview();
        }

        private void UpdatePrice()
        {
            CopiesText.Text = _copies.ToString();
            var q = IdMode ? Pricing.For("idcopy", Color, 1, _copies, false) : Pricing.For("xerox", Color, 1, _copies, false);
            PriceText.Text = Fmt.Money(q.Amount);
            PriceCalc.Text = IdMode ? $"{_copies} ഷീറ്റ് × {Fmt.Money(q.Rate)}" : $"{_copies} കോപ്പി × {Fmt.Money(q.Rate)}";
        }

        private void SetStatus(string text, string kind)
        {
            StatusBox.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Text = text ?? "";
            StatusBox.Background = Ui.Res(kind + "Soft");
            StatusText.Foreground = Ui.Res(kind == "Accent" ? "AccentHover" : kind);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            GoBtn.IsEnabled = AgainBtn.IsEnabled = FrontBtn.IsEnabled = BackBtn.IsEnabled = !busy;
            IdPrintBtn.IsEnabled = !busy && _front != null;
            ModeNormal.IsEnabled = ModeId.IsEnabled = !busy;
        }

        private void ShowPreview()
        {
            PreviewPanel.Children.Clear();
            if (IdMode)
            {
                AddPreview(_front, "മുൻവശം", 420);
                AddPreview(_back, "പിൻവശം", 420);
                PreviewHint.Visibility = _front == null && _back == null ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                if (_last != null)
                {
                    using var adj = ImageTools.Lightness(_last.Image, _light);
                    AddPreview(adj, null, 620);
                }
                PreviewHint.Visibility = _last == null ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void AddPreview(D.Bitmap bmp, string label, int width)
        {
            if (bmp == null) return;
            using var small = ImageTools.Fit(bmp, width, 900);
            if (label != null) PreviewPanel.Children.Add(Ui.Text(label, 15, Ui.Res("Muted")));
            PreviewPanel.Children.Add(new Border
            {
                Background = Brushes.White, BorderBrush = Ui.Res("LineStrong"), BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 4, 0, 18), HorizontalAlignment = HorizontalAlignment.Center,
                Child = new Image { Source = Ui.ToImage(small), Stretch = Stretch.None }
            });
        }

        private async Task<ScanResult> Scan(bool color, int dpi)
        {
            SetStatus("സ്കാൻ ചെയ്യുന്നു… (10–30 സെക്കൻഡ്). മൂടി തുറക്കരുത്.", "Accent");
            try { return await Scanner.ScanAsync(color, dpi); }
            catch (ScannerException ex) { SetStatus(ex.Message, "Bad"); return null; }
            catch (Exception ex)
            {
                Log.Error("Xerox scan", ex);
                SetStatus("സ്കാൻ ചെയ്യാൻ കഴിഞ്ഞില്ല: " + ex.Message, "Bad");
                return null;
            }
        }

        private async Task<PrintOutcome> Print(bool color, string title, List<PageSpec> pages)
        {
            SetStatus("പ്രിന്റ് ചെയ്യുന്നു…", "Accent");
            _session = new PrintSession(color, title);
            _session.Problem += p => Ui.OnUi(() => SetStatus(p ?? "പ്രിന്റ് ചെയ്യുന്നു…", p == null ? "Accent" : "Warn"));
            try { return await _session.RunAsync(pages); }
            finally { _session = null; }
        }

        // ------------------------------------------------------------ normal copy

        private async void Go_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                bool color = Color;
                var r = await Scan(color, QClear.IsChecked == true ? 300 : Settings.GetInt("scan.dpi", 200));
                if (r == null) return;
                _last?.Image.Dispose();
                _last = r;
                _lastColor = color;
                ShowPreview();
                AgainBtn.Visibility = Visibility.Visible;
                await PrintLast();
            }
            finally { SetBusy(false); }
        }

        private async void Again_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _last == null) return;
            SetBusy(true);
            try { await PrintLast(); }
            finally { SetBusy(false); }
        }

        private async Task PrintLast()
        {
            bool color = Color && _lastColor;
            int copies = _copies;
            using var src = (D.Bitmap)_last.Image.Clone(); // the print thread gets its own copy
            int light = _light;
            var pages = new List<PageSpec>();
            for (int i = 0; i < copies; i++) pages.Add(new FitPage { Get = () => ImageTools.Lightness(src, light) });
            var outcome = await Print(color, "xerox", pages);
            if (outcome.Ok)
            {
                var q = Pricing.For("xerox", color, 1, copies, false);
                Book.Add("xerox", color ? "സീറോക്സ് (കളർ)" : "സീറോക്സ്", q.Amount, q.Amount, q.Units, q.Rate, color, 1, copies);
                SetStatus($"കോപ്പി എടുത്തു ✓  {Fmt.Money(q.Amount)}\nഅടുത്ത പേജ് ഗ്ലാസിൽ വച്ച് വീണ്ടും 'സീറോക്സ് എടുക്കുക' അമർത്താം.", "Good");
            }
            else SetStatus(outcome.Message, "Bad");
        }

        // ------------------------------------------------------------ ID card

        private async Task<(D.Bitmap, double)?> ScanCard()
        {
            var r = await Scan(Color, 200);
            if (r == null) return null;
            var box = await Task.Run(() => ImageTools.FindObject(r.Image, r.Dpi));
            if (box == null)
            {
                r.Image.Dispose();
                SetStatus("കാർഡ് കണ്ടെത്താനായില്ല. കാർഡ് ഗ്ലാസിൽ വച്ച് മൂടി പൂർണ്ണമായി അടച്ച് വീണ്ടും ശ്രമിക്കുക.", "Warn");
                return null;
            }
            var card = ImageTools.Crop(r.Image, box.Value);
            r.Image.Dispose();
            return (card, r.Dpi);
        }

        private async void Front_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                var c = await ScanCard();
                if (c == null) return;
                _front?.Dispose();
                (_front, _frontDpi) = c.Value;
                ShowPreview();
                SetStatus("മുൻവശം കിട്ടി ✓  ഇനി കാർഡ് മറിച്ചിട്ട് '2' അമർത്തുക.", "Good");
            }
            finally { SetBusy(false); }
        }

        private async void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            SetBusy(true);
            try
            {
                var c = await ScanCard();
                if (c == null) return;
                _back?.Dispose();
                (_back, _backDpi) = c.Value;
                ShowPreview();
                SetStatus("പിൻവശം കിട്ടി ✓  ഇനി '3. പ്രിന്റ് ചെയ്യുക' അമർത്തുക.", "Good");
            }
            finally { SetBusy(false); }
        }

        private async void IdPrint_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _front == null) return;
            if (_back == null && !Ui.Confirm("പിൻവശം ഇല്ല", "പിൻവശം സ്കാൻ ചെയ്തിട്ടില്ല. മുൻവശം മാത്രം പ്രിന്റ് ചെയ്യണോ?", "പ്രിന്റ് ചെയ്യുക", "വേണ്ട")) return;
            SetBusy(true);
            try
            {
                bool color = Color;
                int copies = _copies;
                using var front = (D.Bitmap)_front.Clone();
                using var back = _back == null ? null : (D.Bitmap)_back.Clone();
                // Actual size on paper, from the scan resolution.
                var fSize = new D.SizeF((float)(front.Width / _frontDpi * 25.4), (float)(front.Height / _frontDpi * 25.4));
                var fRect = new D.RectangleF((Layout.A4W - fSize.Width) / 2, 25, fSize.Width, fSize.Height);
                var pages = new List<PageSpec>();
                for (int i = 0; i < copies; i++)
                {
                    var page = new PlacedPage();
                    page.Items.Add((() => (D.Bitmap)front.Clone(), fRect));
                    if (back != null)
                    {
                        var bSize = new D.SizeF((float)(back.Width / _backDpi * 25.4), (float)(back.Height / _backDpi * 25.4));
                        page.Items.Add((() => (D.Bitmap)back.Clone(), new D.RectangleF((Layout.A4W - bSize.Width) / 2, fRect.Bottom + 15, bSize.Width, bSize.Height)));
                    }
                    pages.Add(page);
                }
                var outcome = await Print(color, "id card", pages);
                if (outcome.Ok)
                {
                    var q = Pricing.For("idcopy", color, 1, copies, false);
                    Book.Add("idcopy", color ? "ഐഡി കാർഡ് കോപ്പി (കളർ)" : "ഐഡി കാർഡ് കോപ്പി", q.Amount, q.Amount, q.Units, q.Rate, color, 1, copies);
                    SetStatus($"പ്രിന്റ് ചെയ്തു ✓  {Fmt.Money(q.Amount)}", "Good");
                }
                else SetStatus(outcome.Message, "Bad");
            }
            finally { SetBusy(false); }
        }

        private void IdReset_Click(object sender, RoutedEventArgs e)
        {
            _front?.Dispose(); _front = null;
            _back?.Dispose(); _back = null;
            ShowPreview();
            SetBusy(false);
            SetStatus("കാർഡ് ഗ്ലാസിൽ വച്ച് '1' അമർത്തുക.", "Accent");
        }
    }
}

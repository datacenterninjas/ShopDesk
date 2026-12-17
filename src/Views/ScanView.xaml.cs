using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ShopDesk.Core;
using D = System.Drawing;

namespace ShopDesk.Views
{
    public partial class ScanView : UserControl
    {
        private readonly List<(D.Bitmap bmp, double dpi)> _pages = new List<(D.Bitmap, double)>();
        private bool _busy;
        private bool _charged;
        private Point _dragStart;

        private class SavedRow
        {
            public FileItem F;
            public override string ToString() => $"{F.Name}   ·   {Fmt.Ago(F.Added)}   ·   {Fmt.Bytes(F.Size)}";
        }

        public ScanView()
        {
            InitializeComponent();
            UpdateUi();
        }

        public void Refresh()
        {
            Saved.ItemsSource = FileStore.Today().Where(f => f.Source != "download").Select(f => new SavedRow { F = f }).ToList();
            UpdateUi();
        }

        private bool Color => TypeDoc.IsChecked != true;
        private int Dpi => TypePhoto.IsChecked == true ? 300 : Settings.GetInt("scan.dpi", 200);

        private void UpdateUi()
        {
            bool any = _pages.Count > 0;
            CountText.Text = $"സ്കാൻ ചെയ്ത പേജുകൾ: {_pages.Count}";
            ScanBtnText.Text = any ? "അടുത്ത പേജ് സ്കാൻ ചെയ്യുക" : "പേജ് സ്കാൻ ചെയ്യുക";
            RemoveBtn.IsEnabled = SavePdfBtn.IsEnabled = SaveJpgBtn.IsEnabled = SaveUploadBtn.IsEnabled = any && !_busy;
            ScanBtn.IsEnabled = !_busy;
            PreviewHint.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            var q = Pricing.For("scan", false, Math.Max(1, _pages.Count), 1, false);
            ChargeText.Text = _charged
                ? "ഈ സ്കാനിന്റെ തുക കണക്കിൽ ചേർത്തു"
                : $"ഈ സ്കാനിന് തുക ഈടാക്കുക ({Fmt.Money(q.Amount)})";
            ChargeBox.IsEnabled = !_charged;
        }

        private void Charge_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) UpdateUi(); }

        private void SetStatus(string text, string kind)
        {
            StatusBox.Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
            StatusText.Text = text ?? "";
            StatusBox.Background = Ui.Res(kind + "Soft");
            StatusText.Foreground = Ui.Res(kind == "Accent" ? "AccentHover" : kind);
        }

        private void ShowPages()
        {
            PagesPanel.Children.Clear();
            int n = 1;
            foreach (var (bmp, _) in _pages)
            {
                using var small = ImageTools.Fit(bmp, 260, 360);
                var sp = new StackPanel { Margin = new Thickness(0, 0, 16, 16) };
                sp.Children.Add(new Border
                {
                    Background = Brushes.White, BorderBrush = Ui.Res("LineStrong"), BorderThickness = new Thickness(1),
                    Child = new Image { Source = Ui.ToImage(small), Stretch = Stretch.None }
                });
                sp.Children.Add(new TextBlock { Text = $"പേജ് {n++}", FontSize = 13, Foreground = Ui.Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) });
                PagesPanel.Children.Add(sp);
            }
        }

        private async void Scan_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            _busy = true;
            UpdateUi();
            SetStatus("സ്കാൻ ചെയ്യുന്നു… (10–30 സെക്കൻഡ്). മൂടി തുറക്കരുത്.", "Accent");
            try
            {
                var r = await Scanner.ScanAsync(Color, Dpi);
                _pages.Add((r.Image, r.Dpi));
                ShowPages();
                SetStatus($"പേജ് {_pages.Count} സ്കാൻ ചെയ്തു ✓  അടുത്ത പേജ് ഉണ്ടെങ്കിൽ ഗ്ലാസിൽ വച്ച് വീണ്ടും അമർത്തുക. അല്ലെങ്കിൽ സേവ് ചെയ്യുക.", "Good");
            }
            catch (ScannerException ex) { SetStatus(ex.Message, "Bad"); }
            catch (Exception ex)
            {
                Log.Error("Scan", ex);
                SetStatus("സ്കാൻ ചെയ്യാൻ കഴിഞ്ഞില്ല: " + ex.Message, "Bad");
            }
            finally
            {
                _busy = false;
                UpdateUi();
            }
        }

        private void Remove_Click(object sender, RoutedEventArgs e)
        {
            if (_pages.Count == 0) return;
            _pages[^1].bmp.Dispose();
            _pages.RemoveAt(_pages.Count - 1);
            ShowPages();
            UpdateUi();
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            if (_pages.Count > 0 && !_charged && !Ui.Confirm("പുതിയ സ്കാൻ", "ഇപ്പോഴത്തെ പേജുകൾ സേവ് ചെയ്തിട്ടില്ല. കളയണോ?", "കളയുക", "വേണ്ട")) return;
            foreach (var p in _pages) p.bmp.Dispose();
            _pages.Clear();
            _charged = false;
            ChargeBox.IsChecked = true;
            ShowPages();
            SetStatus(null, "Accent");
            UpdateUi();
        }

        private string Stem => "scan " + DateTime.Now.ToString("HH.mm.ss");

        private void ChargeOnce()
        {
            if (_charged) return;
            _charged = true;
            if (ChargeBox.IsChecked != true) { UpdateUi(); return; }
            var q = Pricing.For("scan", Color, _pages.Count, 1, false);
            Book.Add("scan", $"സ്കാൻ ({_pages.Count} പേജ്)", q.Amount, q.Amount, q.Units, q.Rate, Color, _pages.Count, 1);
            UpdateUi();
        }

        private async void SavePdf_Click(object sender, RoutedEventArgs e)
        {
            if (_pages.Count == 0 || _busy) return;
            _busy = true;
            UpdateUi();
            try
            {
                var dir = Paths.DayFolder(Paths.Scans, DateTime.Today);
                var path = Paths.Unique(dir, Stem + ".pdf");
                var pages = _pages.ToList();
                await Task.Run(() => PdfWriter.Write(path, pages.Select(p => (ImageTools.Jpeg(p.bmp, 85), p.bmp.Width, p.bmp.Height, p.dpi)).ToList()));
                FileStore.Register(path, "scan", true);
                ChargeOnce();
                SetStatus($"സേവ് ചെയ്തു ✓  {Path.GetFileName(path)} ({Fmt.Bytes(new FileInfo(path).Length)})\nതാഴെയുള്ള ലിസ്റ്റിൽ നിന്ന് വാട്സാപ്പിലേക്ക് വലിച്ചിടാം.", "Good");
                Refresh();
            }
            catch (Exception ex) { Log.Error("Save PDF", ex); SetStatus("സേവ് ചെയ്യാൻ കഴിഞ്ഞില്ല: " + ex.Message, "Bad"); }
            finally { _busy = false; UpdateUi(); }
        }

        private async void SaveJpg_Click(object sender, RoutedEventArgs e)
        {
            if (_pages.Count == 0 || _busy) return;
            _busy = true;
            UpdateUi();
            try
            {
                var dir = Paths.DayFolder(Paths.Scans, DateTime.Today);
                var stem = Stem;
                int i = 1;
                foreach (var (bmp, _) in _pages.ToList())
                {
                    var path = Paths.Unique(dir, _pages.Count == 1 ? stem + ".jpg" : $"{stem} ({i}).jpg");
                    var bytes = await Task.Run(() => ImageTools.Jpeg(bmp, 88));
                    File.WriteAllBytes(path, bytes);
                    FileStore.Register(path, "scan", true);
                    i++;
                }
                ChargeOnce();
                SetStatus($"{_pages.Count} JPG ഫയൽ സേവ് ചെയ്തു ✓", "Good");
                Refresh();
            }
            catch (Exception ex) { Log.Error("Save JPG", ex); SetStatus("സേവ് ചെയ്യാൻ കഴിഞ്ഞില്ല: " + ex.Message, "Bad"); }
            finally { _busy = false; UpdateUi(); }
        }

        private async void SaveUpload_Click(object sender, RoutedEventArgs e)
        {
            if (_pages.Count == 0 || _busy) return;
            var copies = _pages.Select(p => ((D.Bitmap)p.bmp.Clone(), p.dpi)).ToList();
            var id = await UploadTool.MakeAsync(Stem, () => Task.FromResult(copies));
            if (id != null) { ChargeOnce(); Refresh(); }
        }

        private void Saved_MouseDown(object sender, MouseButtonEventArgs e) => _dragStart = e.GetPosition(null);

        private void Saved_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(null);
            if (Math.Abs(p.X - _dragStart.X) < 12 && Math.Abs(p.Y - _dragStart.Y) < 12) return;
            var item = ItemsControl.ContainerFromElement(Saved, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (item?.DataContext is SavedRow r && File.Exists(r.F.Path))
                DragDrop.DoDragDrop(item, new DataObject(DataFormats.FileDrop, new[] { r.F.Path }), DragDropEffects.Copy);
        }

        private void Saved_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (Saved.SelectedItem is SavedRow r) MainWindow.Current?.ShowInPrint(r.F.Id);
        }
    }
}

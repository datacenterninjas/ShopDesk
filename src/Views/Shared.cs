using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ShopDesk.Core;
using D = System.Drawing;

namespace ShopDesk.Views
{
    /// <summary>One row in a file list.</summary>
    public class FileCard : INotifyPropertyChanged
    {
        public FileItem F { get; }
        public FileCard(FileItem f) { F = f; }
        public string Name => F.Name;
        public string Meta
        {
            get
            {
                var src = F.Source switch { "scan" => "സ്കാൻ", "upload" => "അപ്‌ലോഡ് കോപ്പി", _ => "ഡൗൺലോഡ്" };
                var pages = F.Pages.HasValue ? $" · {F.Pages} പേജ്" : "";
                return $"{src} · {Fmt.Ago(F.Added)}{pages}";
            }
        }
        public string Glyph => F.IsImage ? "\uE8B9" : "\uE8A5";
        public string Chip => F.Printed
            ? "പ്രിന്റ് ചെയ്തു" + (F.PrintCount > 1 ? $" ×{F.PrintCount}" : "")
            : F.Added.Date < DateTime.Today ? "പ്രിന്റ് ചെയ്തില്ല" : "പുതിയത്";
        public Brush ChipBg => Ui.Res(F.Printed ? "GoodSoft" : F.Added.Date < DateTime.Today ? "WarnSoft" : "AccentSoft");
        public Brush ChipFg => Ui.Res(F.Printed ? "Good" : F.Added.Date < DateTime.Today ? "Warn" : "AccentHover");

        private ImageSource _thumb;
        public ImageSource Thumb { get => _thumb; set { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); } }
        public event PropertyChangedEventHandler PropertyChanged;
    }

    /// <summary>Creates smaller copies of photos and documents for government upload portals ("under 50 KB" and so on).</summary>
    public static class UploadTool
    {
        public class Preset
        {
            public string Name;
            public int Kb;
            public int MaxPx;
            public bool Pdf;
            public override string ToString() => $"{Name} — {Kb} KB-ൽ താഴെ ({(Pdf ? "PDF" : "JPG")})";
        }

        public static List<Preset> Presets()
        {
            var list = new List<Preset>();
            foreach (var line in Settings.Get("upload.presets").Split('\n'))
            {
                var p = line.Split('|').Select(x => x.Trim()).ToArray();
                if (p.Length < 4 || p[0].Length == 0) continue;
                if (!int.TryParse(p[1], out var kb) || !int.TryParse(p[2], out var px)) continue;
                list.Add(new Preset { Name = p[0], Kb = kb, MaxPx = px, Pdf = p[3].Equals("pdf", StringComparison.OrdinalIgnoreCase) });
            }
            return list;
        }

        /// <summary>Asks which size, then writes the smaller copy into today's scans folder. Returns the new file's id, or null.</summary>
        public static async Task<long?> MakeAsync(string baseName, Func<Task<List<(D.Bitmap bmp, double dpi)>>> getPages)
        {
            var presets = Presets();
            var labels = presets.Select(p => p.ToString()).ToList();
            labels.Add("മറ്റ് സൈസ് (KB നൽകുക)");
            var pick = Choose("അപ്‌ലോഡ് സൈസ്", "ഏത് സൈസിൽ വേണം? പുതിയ ഒരു കോപ്പി ഉണ്ടാക്കും, ഒറിജിനൽ മാറില്ല.", labels);
            if (pick < 0) return null;
            Preset preset;
            if (pick < presets.Count) preset = presets[pick];
            else
            {
                var kbText = Ui.Ask("സൈസ് (KB)", "എത്ര KB-ൽ താഴെ വേണം?", "100", numeric: true);
                if (kbText == null || !int.TryParse(kbText.Trim(), out var kb) || kb < 5) return null;
                var asPdf = Ui.Confirm("ഫയൽ തരം", "PDF ആയി വേണോ, JPG ആയി വേണോ?", "PDF", "JPG");
                preset = new Preset { Name = "custom", Kb = kb, MaxPx = 1800, Pdf = asPdf };
            }

            List<(D.Bitmap bmp, double dpi)> pages = null;
            try
            {
                pages = await getPages();
                if (pages == null || pages.Count == 0) return null;
                var dir = Paths.DayFolder(Paths.Scans, DateTime.Today);
                var stem = Path.GetFileNameWithoutExtension(baseName);
                string outPath;
                if (preset.Pdf)
                {
                    var perPage = Math.Max(8, (int)(preset.Kb * 0.95 / pages.Count));
                    var parts = await Task.Run(() => pages.Select(p =>
                    {
                        var (jpeg, w, h) = ImageTools.UnderKb(p.bmp, perPage, preset.MaxPx);
                        double scale = Math.Max(p.bmp.Width, p.bmp.Height) / (double)Math.Max(w, h);
                        return (jpeg, w, h, p.dpi / Math.Max(1, scale));
                    }).ToList());
                    outPath = Paths.Unique(dir, $"{stem} ({preset.Kb}KB).pdf");
                    PdfWriter.Write(outPath, parts);
                }
                else
                {
                    var (jpeg, w, h) = await Task.Run(() => ImageTools.UnderKb(pages[0].bmp, preset.Kb, preset.MaxPx));
                    outPath = Paths.Unique(dir, $"{stem} ({preset.Kb}KB).jpg");
                    File.WriteAllBytes(outPath, jpeg);
                }
                var size = new FileInfo(outPath).Length;
                var id = FileStore.Register(outPath, "upload", true);
                Ui.Info("തയ്യാർ", $"പുതിയ ഫയൽ: {Path.GetFileName(outPath)}\nസൈസ്: {Fmt.Bytes(size)}\n\n" +
                                  "ഇത് പ്രിന്റ് ലിസ്റ്റിൽ ഉണ്ട്. ലിസ്റ്റിൽ നിന്ന് വെബ്സൈറ്റിലേക്കോ വാട്സാപ്പിലേക്കോ വലിച്ചിടാം.");
                return id;
            }
            catch (Exception ex)
            {
                Log.Error("Upload copy", ex);
                Ui.Info("കഴിഞ്ഞില്ല", "ചെറുതാക്കാൻ കഴിഞ്ഞില്ല: " + ex.Message);
                return null;
            }
            finally
            {
                if (pages != null) foreach (var p in pages) p.bmp.Dispose();
            }
        }

        /// <summary>A dialog with one big button per option. Returns the chosen index, or -1.</summary>
        public static int Choose(string title, string message, IList<string> options)
        {
            var w = new Window
            {
                Title = title, Owner = Application.Current?.MainWindow, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, FontFamily = Ui.Font,
                Background = Ui.Res("CardBg"), ShowInTaskbar = false
            };
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24), MinWidth = 460, MaxWidth = 640 };
            root.Children.Add(Ui.Text(title, 22, null, FontWeights.SemiBold));
            var m = Ui.Text(message, 17, Ui.Res("Muted"));
            m.Margin = new Thickness(0, 8, 0, 14);
            root.Children.Add(m);
            int result = -1;
            for (int i = 0; i < options.Count; i++)
            {
                var idx = i;
                var b = new Button
                {
                    Content = new TextBlock { Text = options[i], TextWrapping = TextWrapping.Wrap },
                    Style = (Style)Application.Current.Resources["Btn"],
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 8)
                };
                b.Click += (s, e) => { result = idx; w.Close(); };
                root.Children.Add(b);
            }
            var cancel = Ui.Button("റദ്ദാക്കുക");
            cancel.IsCancel = true;
            cancel.HorizontalAlignment = HorizontalAlignment.Right;
            cancel.Margin = new Thickness(0, 8, 0, 0);
            cancel.Click += (s, e) => w.Close();
            root.Children.Add(cancel);
            w.Content = root;
            w.ShowDialog();
            return result;
        }
    }

    public static class Layout
    {
        public const float A4W = 210f, A4H = 297f;

        /// <summary>The largest rectangle with the picture's shape that fits inside the box, centred.</summary>
        public static D.RectangleF Fit(D.Size pic, D.RectangleF box)
        {
            double s = Math.Min(box.Width / pic.Width, box.Height / pic.Height);
            float w = (float)(pic.Width * s), h = (float)(pic.Height * s);
            return new D.RectangleF(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
        }

        /// <summary>Card size (85.6 × 54 mm), turned to match the picture.</summary>
        public static D.RectangleF Card(D.Size pic, float top)
        {
            bool portrait = pic.Height > pic.Width;
            float w = portrait ? 54f : 85.6f, h = portrait ? 85.6f : 54f;
            return Fit(pic, new D.RectangleF((A4W - w) / 2, top, w, h));
        }

        public static List<int> ParseRange(string text, int pageCount)
        {
            var result = new List<int>();
            if (string.IsNullOrWhiteSpace(text)) return null;
            foreach (var raw in text.Split(',', ';', ' '))
            {
                var part = raw.Trim();
                if (part.Length == 0) continue;
                var dash = part.IndexOf('-');
                if (dash > 0)
                {
                    if (!int.TryParse(part.Substring(0, dash), out var a) || !int.TryParse(part.Substring(dash + 1), out var b)) return null;
                    if (a < 1 || b > pageCount || a > b) return null;
                    for (int i = a; i <= b; i++) result.Add(i - 1);
                }
                else
                {
                    if (!int.TryParse(part, out var p) || p < 1 || p > pageCount) return null;
                    result.Add(p - 1);
                }
            }
            return result.Count == 0 ? null : result;
        }
    }
}

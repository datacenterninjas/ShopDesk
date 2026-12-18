using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;
using D = System.Drawing;
using DI = System.Drawing.Imaging;
using D2 = System.Drawing.Drawing2D;

namespace ShopDesk.Core
{
    public class PasswordNeededException : Exception
    {
        public bool WrongPassword;
        public PasswordNeededException(bool wrong) : base("Password needed") { WrongPassword = wrong; }
    }

    public class CannotPreviewException : Exception
    {
        public CannotPreviewException(string msg) : base(msg) { }
    }

    /// <summary>A document whose pages can be drawn as pictures: PDFs, photos, and Office files (via LibreOffice if installed).</summary>
    public interface IDoc : IDisposable
    {
        int PageCount { get; }
        Task<D.Bitmap> RenderAsync(int index, int maxW, int maxH);
    }

    public static class DocLoader
    {
        public static async Task<IDoc> OpenAsync(string path, string password = null)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".pdf") return await PdfDoc.OpenAsync(path, password);
            if (FileTypes.Images.Contains(ext)) return ImageDoc.Open(path);
            if (FileTypes.Office.Contains(ext))
            {
                var pdf = await Office.ConvertAsync(path);
                return await PdfDoc.OpenAsync(pdf, null);
            }
            throw new CannotPreviewException("ഈ തരം ഫയൽ തുറക്കാൻ കഴിയില്ല");
        }
    }

    public class PdfDoc : IDoc
    {
        private PdfDocument _doc;
        public int PageCount => (int)_doc.PageCount;

        public static async Task<PdfDoc> OpenAsync(string path, string password)
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            try
            {
                var doc = string.IsNullOrEmpty(password)
                    ? await PdfDocument.LoadFromFileAsync(file)
                    : await PdfDocument.LoadFromFileAsync(file, password);
                return new PdfDoc { _doc = doc };
            }
            catch (Exception ex) when (IsPasswordError(ex))
            {
                throw new PasswordNeededException(!string.IsNullOrEmpty(password));
            }
        }

        private static bool IsPasswordError(Exception ex) =>
            ex.HResult == unchecked((int)0x8007052B) ||
            (ex.Message ?? "").IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0;

        public async Task<D.Bitmap> RenderAsync(int index, int maxW, int maxH)
        {
            using var page = _doc.GetPage((uint)index);
            double w = Math.Max(1, page.Size.Width), h = Math.Max(1, page.Size.Height);
            double scale = Math.Min(maxW / w, maxH / h);
            var opts = new PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Round(w * scale)),
                DestinationHeight = (uint)Math.Max(1, Math.Round(h * scale)),
                BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255)
            };
            using var ras = new InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ras, opts);
            ras.Seek(0);
            using var s = ras.AsStreamForRead();
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms);
            ms.Position = 0;
            using var tmp = new D.Bitmap(ms);
            return ImageTools.To24(tmp);
        }

        public void Dispose() { _doc = null; }
    }

    public class ImageDoc : IDoc
    {
        public D.Bitmap Picture { get; private set; }
        public int PageCount => 1;
        public static ImageDoc Open(string path) => new ImageDoc { Picture = ImageTools.LoadUpright(path) };
        public Task<D.Bitmap> RenderAsync(int index, int maxW, int maxH) => Task.FromResult(ImageTools.Fit(Picture, maxW, maxH));
        public void Dispose() { Picture?.Dispose(); Picture = null; }
    }

    /// <summary>
    /// Word, Excel and PowerPoint files are converted to PDF so they can be previewed, priced and printed
    /// like any other file. Uses MS Office if it is installed (macros switched off), otherwise LibreOffice.
    /// </summary>
    public static class Office
    {
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static readonly HashSet<string> WordTypes = new HashSet<string> { ".doc", ".docx", ".rtf", ".txt", ".odt" };
        private static readonly HashSet<string> ExcelTypes = new HashSet<string> { ".xls", ".xlsx", ".ods" };
        private static readonly HashSet<string> PowerPointTypes = new HashSet<string> { ".ppt", ".pptx" };

        private const string NoConverter =
            "ഈ ഫയൽ കാണിക്കാൻ MS Office (Word/Excel) വേണം. 'ഫയൽ തുറക്കുക' അമർത്തി അവിടെനിന്ന് പ്രിന്റ് ചെയ്യുക, എന്നിട്ട് 'പ്രിന്റ് ചെയ്തതായി രേഖപ്പെടുത്തുക' അമർത്തുക.";
        private const string OfficeFailed =
            "MS Office ഉപയോഗിച്ച് ഫയൽ തുറക്കാൻ കഴിഞ്ഞില്ല. ഈ അക്കൗണ്ടിൽ ഒരിക്കൽ Word, Excel എന്നിവ തുറന്ന് ആദ്യത്തെ സന്ദേശങ്ങൾ (ലൈസൻസ്/സൈൻ-ഇൻ) പൂർത്തിയാക്കുക. " +
            "ഇപ്പോൾ 'ഫയൽ തുറക്കുക' അമർത്തി അവിടെനിന്ന് പ്രിന്റ് ചെയ്ത്, 'പ്രിന്റ് ചെയ്തതായി രേഖപ്പെടുത്തുക' അമർത്തുക.";

        private static string ProgIdFor(string ext) =>
            WordTypes.Contains(ext) ? "Word.Application" :
            ExcelTypes.Contains(ext) ? "Excel.Application" :
            PowerPointTypes.Contains(ext) ? "PowerPoint.Application" : null;

        /// <summary>True if MS Office has the program for this kind of file.</summary>
        public static bool MsOfficeFor(string ext)
        {
            var id = ProgIdFor(ext);
            try { return id != null && Type.GetTypeFromProgID(id) != null; }
            catch { return false; }
        }

        public static string Soffice()
        {
            foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                if (string.IsNullOrEmpty(root)) continue;
                var p = Path.Combine(root, "LibreOffice", "program", "soffice.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        public static async Task<string> ConvertAsync(string path)
        {
            var fi = new FileInfo(path);
            var ext = fi.Extension.ToLowerInvariant();
            var key = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(
                Encoding.UTF8.GetBytes(path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks))).Substring(0, 16);
            var outDir = Path.Combine(Paths.Temp, "conv", key);
            var pdf = Path.Combine(outDir, "src.pdf");
            if (File.Exists(pdf)) return pdf;

            await Gate.WaitAsync();
            try
            {
                if (File.Exists(pdf)) return pdf; // converted while we waited
                Directory.CreateDirectory(outDir);
                var src = Path.Combine(outDir, "src" + ext);
                File.Copy(path, src, true);

                bool msTried = false;
                if (MsOfficeFor(ext))
                {
                    msTried = true;
                    try
                    {
                        await Task.Run(() => MsConvert(ext, src, pdf));
                        if (File.Exists(pdf)) { Log.Info($"Converted with MS Office: {fi.Name}"); return pdf; }
                    }
                    catch (Exception ex) { Log.Error("MS Office convert " + fi.Name, ex); }
                }
                if (Soffice() != null)
                {
                    await LibreConvert(src, outDir);
                    if (File.Exists(pdf)) { Log.Info($"Converted with LibreOffice: {fi.Name}"); return pdf; }
                }
                throw new CannotPreviewException(msTried ? OfficeFailed : NoConverter);
            }
            finally { Gate.Release(); }
        }

        /// <summary>
        /// Drives Word, Excel or PowerPoint invisibly on its own STA thread. If Office hangs (for example on a
        /// hidden activation or sign-in window), the copy we started is closed after a time limit.
        /// </summary>
        private static void MsConvert(string ext, string src, string pdf)
        {
            var progId = ProgIdFor(ext);
            var procName = progId.StartsWith("Word") ? "WINWORD" : progId.StartsWith("Excel") ? "EXCEL" : "POWERPNT";
            var before = new HashSet<int>(Process.GetProcessesByName(procName).Select(p => p.Id));
            Exception error = null;

            var t = new Thread(() =>
            {
                dynamic app = null;
                try
                {
                    app = Activator.CreateInstance(Type.GetTypeFromProgID(progId, true));
                    if (procName == "WINWORD")
                    {
                        app.Visible = false;
                        app.DisplayAlerts = 0;          // wdAlertsNone
                        app.AutomationSecurity = 3;     // msoAutomationSecurityForceDisable: never run customers' macros
                        // A dummy password stops Word from popping up a password box for protected files.
                        dynamic doc = app.Documents.Open(FileName: src, ConfirmConversions: false, ReadOnly: true,
                            AddToRecentFiles: false, PasswordDocument: "\u0001", Visible: false, NoEncodingDialog: true);
                        try { doc.ExportAsFixedFormat(OutputFileName: pdf, ExportFormat: 17, OpenAfterExport: false); } // wdExportFormatPDF
                        finally { doc.Close(SaveChanges: 0); }
                    }
                    else if (procName == "EXCEL")
                    {
                        app.Visible = false;
                        app.DisplayAlerts = false;
                        app.ScreenUpdating = false;
                        app.EnableEvents = false;
                        app.AskToUpdateLinks = false;
                        app.AutomationSecurity = 3;
                        dynamic wb = app.Workbooks.Open(Filename: src, UpdateLinks: 0, ReadOnly: true, Password: "\u0001",
                            IgnoreReadOnlyRecommended: true, Notify: false, AddToMru: false);
                        try { wb.ExportAsFixedFormat(Type: 0, Filename: pdf, OpenAfterPublish: false); } // xlTypePDF
                        finally { wb.Close(SaveChanges: false); }
                    }
                    else
                    {
                        app.DisplayAlerts = 1;          // ppAlertsNone
                        app.AutomationSecurity = 3;
                        dynamic pres = app.Presentations.Open(FileName: src, ReadOnly: -1, Untitled: 0, WithWindow: 0);
                        try { pres.SaveAs(pdf, 32); }   // ppSaveAsPDF
                        finally { pres.Close(); }
                    }
                }
                catch (Exception ex) { error = ex; }
                finally
                {
                    if (app != null)
                    {
                        // PowerPoint shares one window per account: don't close it if someone already had it open.
                        bool shared = procName == "POWERPNT" && before.Count > 0;
                        try
                        {
                            if (procName == "WINWORD") app.Quit(SaveChanges: 0);
                            else if (!shared) app.Quit();
                        }
                        catch { }
                        try { Marshal.FinalReleaseComObject(app); } catch { }
                    }
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(TimeSpan.FromSeconds(150)))
            {
                var session = Process.GetCurrentProcess().SessionId;
                foreach (var p in Process.GetProcessesByName(procName))
                    if (!before.Contains(p.Id) && p.SessionId == session) { try { p.Kill(); } catch { } }
                throw new TimeoutException("MS Office did not respond (it may be waiting for activation or sign-in).");
            }
            if (error != null) throw error;
        }

        private static async Task LibreConvert(string src, string outDir)
        {
            var profile = new Uri(Path.Combine(Paths.Temp, "lo-profile") + Path.DirectorySeparatorChar).AbsoluteUri;
            var psi = new ProcessStartInfo(Soffice())
            {
                Arguments = $"-env:UserInstallation={profile} --headless --norestore --nologo --convert-to pdf --outdir \"{outDir}\" \"{src}\"",
                CreateNoWindow = true,
                UseShellExecute = false
            };
            using var p = Process.Start(psi);
            await Task.Run(() => { if (!p.WaitForExit(180000)) try { p.Kill(); } catch { } });
        }
    }

    public static class ImageTools
    {
        /// <summary>Loads a photo the right way up (phones store rotation in EXIF) as a 24-bit picture on white.</summary>
        public static D.Bitmap LoadUpright(string path)
        {
            var bytes = File.ReadAllBytes(path);
            using var ms = new MemoryStream(bytes);
            using var img = D.Image.FromStream(ms);
            try
            {
                if (img.PropertyIdList.Contains(0x0112))
                {
                    var o = img.GetPropertyItem(0x0112).Value[0];
                    var flip = o switch
                    {
                        2 => D.RotateFlipType.RotateNoneFlipX,
                        3 => D.RotateFlipType.Rotate180FlipNone,
                        4 => D.RotateFlipType.Rotate180FlipX,
                        5 => D.RotateFlipType.Rotate90FlipX,
                        6 => D.RotateFlipType.Rotate90FlipNone,
                        7 => D.RotateFlipType.Rotate270FlipX,
                        8 => D.RotateFlipType.Rotate270FlipNone,
                        _ => D.RotateFlipType.RotateNoneFlipNone
                    };
                    if (flip != D.RotateFlipType.RotateNoneFlipNone) img.RotateFlip(flip);
                }
            }
            catch { }
            return To24(img);
        }

        public static D.Bitmap To24(D.Image src)
        {
            var b = new D.Bitmap(src.Width, src.Height, DI.PixelFormat.Format24bppRgb);
            b.SetResolution(150, 150);
            using var g = D.Graphics.FromImage(b);
            g.Clear(D.Color.White);
            g.DrawImage(src, 0, 0, src.Width, src.Height);
            return b;
        }

        public static D.Bitmap Fit(D.Bitmap src, int maxW, int maxH, bool allowUp = false)
        {
            double s = Math.Min((double)maxW / src.Width, (double)maxH / src.Height);
            if (!allowUp) s = Math.Min(1, s);
            return Resize(src, Math.Max(1, (int)Math.Round(src.Width * s)), Math.Max(1, (int)Math.Round(src.Height * s)));
        }

        public static D.Bitmap Resize(D.Bitmap src, int w, int h)
        {
            var b = new D.Bitmap(w, h, DI.PixelFormat.Format24bppRgb);
            using var g = D.Graphics.FromImage(b);
            g.Clear(D.Color.White);
            g.InterpolationMode = D2.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = D2.PixelOffsetMode.HighQuality;
            g.DrawImage(src, new D.Rectangle(0, 0, w, h));
            return b;
        }

        public static D.Bitmap Crop(D.Bitmap src, D.Rectangle r)
        {
            r.Intersect(new D.Rectangle(0, 0, src.Width, src.Height));
            var b = new D.Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height), DI.PixelFormat.Format24bppRgb);
            using var g = D.Graphics.FromImage(b);
            g.DrawImage(src, new D.Rectangle(0, 0, b.Width, b.Height), r, D.GraphicsUnit.Pixel);
            return b;
        }

        public static D.Bitmap ToGray(D.Bitmap src) => Apply(src, new DI.ColorMatrix(new[]
        {
            new float[] { 0.299f, 0.299f, 0.299f, 0, 0 },
            new float[] { 0.587f, 0.587f, 0.587f, 0, 0 },
            new float[] { 0.114f, 0.114f, 0.114f, 0, 0 },
            new float[] { 0, 0, 0, 1, 0 },
            new float[] { 0, 0, 0, 0, 1 }
        }));

        /// <summary>step: -2 (darker) … +2 (lighter)</summary>
        public static D.Bitmap Lightness(D.Bitmap src, int step)
        {
            if (step == 0) return (D.Bitmap)src.Clone();
            float scale = step < 0 ? 1f + 0.15f * -step : 1f;
            float offset = step < 0 ? -0.08f * -step : 0.09f * step;
            return Apply(src, new DI.ColorMatrix(new[]
            {
                new float[] { scale, 0, 0, 0, 0 },
                new float[] { 0, scale, 0, 0, 0 },
                new float[] { 0, 0, scale, 0, 0 },
                new float[] { 0, 0, 0, 1, 0 },
                new float[] { offset, offset, offset, 0, 1 }
            }));
        }

        private static D.Bitmap Apply(D.Bitmap src, DI.ColorMatrix m)
        {
            var b = new D.Bitmap(src.Width, src.Height, DI.PixelFormat.Format24bppRgb);
            b.SetResolution(src.HorizontalResolution, src.VerticalResolution);
            using var g = D.Graphics.FromImage(b);
            using var ia = new DI.ImageAttributes();
            ia.SetColorMatrix(m);
            g.DrawImage(src, new D.Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, D.GraphicsUnit.Pixel, ia);
            return b;
        }

        /// <summary>Rough share of the page covered by black and by colour ink (0…1), from sampled pixels.</summary>
        public static (double black, double color) Coverage(D.Bitmap bmp)
        {
            var rect = new D.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, DI.ImageLockMode.ReadOnly, DI.PixelFormat.Format24bppRgb);
            try
            {
                int step = Math.Max(2, Math.Min(bmp.Width, bmp.Height) / 300);
                double k = 0, c = 0; long n = 0;
                var row = new byte[data.Stride];
                for (int y = 0; y < bmp.Height; y += step)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                    for (int x = 0; x < bmp.Width; x += step)
                    {
                        double bl = row[x * 3] / 255.0, gr = row[x * 3 + 1] / 255.0, rd = row[x * 3 + 2] / 255.0;
                        double kk = 1 - Math.Max(rd, Math.Max(gr, bl));
                        k += kk;
                        if (kk < 0.999)
                        {
                            double cy = (1 - rd - kk) / (1 - kk), mg = (1 - gr - kk) / (1 - kk), ye = (1 - bl - kk) / (1 - kk);
                            c += (cy + mg + ye) / 3 * (1 - kk);
                        }
                        n++;
                    }
                }
                return n == 0 ? (0, 0) : (k / n, c / n);
            }
            finally { bmp.UnlockBits(data); }
        }

        /// <summary>Finds a card (or any object) lying on the white scanner lid. Returns null if nothing sensible is found.</summary>
        public static D.Rectangle? FindObject(D.Bitmap bmp, double dpi)
        {
            var rect = new D.Rectangle(0, 0, bmp.Width, bmp.Height);
            var data = bmp.LockBits(rect, DI.ImageLockMode.ReadOnly, DI.PixelFormat.Format24bppRgb);
            try
            {
                int border = (int)(dpi * 4 / 25.4); // ignore 4 mm round the edge of the glass
                int w = bmp.Width, h = bmp.Height;
                var rowDark = new int[h];
                var colDark = new int[w];
                var row = new byte[data.Stride];
                for (int y = border; y < h - border; y++)
                {
                    System.Runtime.InteropServices.Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, data.Stride);
                    for (int x = border; x < w - border; x++)
                    {
                        int lum = (row[x * 3] * 114 + row[x * 3 + 1] * 587 + row[x * 3 + 2] * 299) / 1000;
                        if (lum < 215) { rowDark[y]++; colDark[x]++; }
                    }
                }
                int rowMin = Math.Max(3, (int)(w * 0.012)), colMin = Math.Max(3, (int)(h * 0.008));
                int top = Array.FindIndex(rowDark, v => v >= rowMin);
                int bottom = Array.FindLastIndex(rowDark, v => v >= rowMin);
                int left = Array.FindIndex(colDark, v => v >= colMin);
                int right = Array.FindLastIndex(colDark, v => v >= colMin);
                if (top < 0 || left < 0 || bottom <= top || right <= left) return null;
                int pad = (int)(dpi * 1.5 / 25.4);
                var r = D.Rectangle.FromLTRB(Math.Max(0, left - pad), Math.Max(0, top - pad), Math.Min(w, right + pad), Math.Min(h, bottom + pad));
                double mmW = r.Width / dpi * 25.4, mmH = r.Height / dpi * 25.4;
                if (mmW < 30 || mmH < 20) return null;
                if (mmW > 160 && mmH > 160) return null; // almost the whole glass: probably a shadow, not a card
                return r;
            }
            finally { bmp.UnlockBits(data); }
        }

        public static byte[] Jpeg(D.Bitmap bmp, long quality)
        {
            var codec = DI.ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == DI.ImageFormat.Jpeg.Guid);
            using var ps = new DI.EncoderParameters(1);
            ps.Param[0] = new DI.EncoderParameter(DI.Encoder.Quality, quality);
            using var ms = new MemoryStream();
            bmp.Save(ms, codec, ps);
            return ms.ToArray();
        }

        /// <summary>Shrinks a picture until its JPEG is under the size limit (for government upload portals).</summary>
        public static (byte[] jpeg, int w, int h) UnderKb(D.Bitmap src, int targetKb, int maxDim)
        {
            var cur = Fit(src, maxDim, maxDim);
            try
            {
                long q = 90;
                while (true)
                {
                    var bytes = Jpeg(cur, q);
                    if (bytes.Length <= targetKb * 1024L || (cur.Width < 120 && q <= 30)) return (bytes, cur.Width, cur.Height);
                    if (q > 50) q -= 10;
                    else
                    {
                        var smaller = Resize(cur, Math.Max(1, (int)(cur.Width * 0.85)), Math.Max(1, (int)(cur.Height * 0.85)));
                        cur.Dispose();
                        cur = smaller;
                        q = 70;
                    }
                }
            }
            finally { cur.Dispose(); }
        }
    }

    /// <summary>Writes a simple PDF where each page is one JPEG picture.</summary>
    public static class PdfWriter
    {
        public static void Write(string path, IList<(byte[] jpeg, int w, int h, double dpi)> pages)
        {
            var offsets = new List<long>();
            using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
            void W(string s) { var b = Encoding.ASCII.GetBytes(s); fs.Write(b, 0, b.Length); }
            void Obj(int n) { offsets.Add(fs.Position); W($"{n} 0 obj\n"); }

            W("%PDF-1.4\n");
            int count = pages.Count;
            // 1 = catalog, 2 = pages, then 3 objects per page: page, content, image
            Obj(1); W("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");
            var kids = string.Join(" ", Enumerable.Range(0, count).Select(i => $"{3 + i * 3} 0 R"));
            Obj(2); W($"<< /Type /Pages /Kids [{kids}] /Count {count} >>\nendobj\n");
            var ci = CultureInfo.InvariantCulture;
            for (int i = 0; i < count; i++)
            {
                var (jpeg, w, h, dpi) = pages[i];
                double pw = w / dpi * 72, ph = h / dpi * 72;
                int pageObj = 3 + i * 3, contentObj = pageObj + 1, imageObj = pageObj + 2;
                Obj(pageObj);
                W($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pw.ToString("0.##", ci)} {ph.ToString("0.##", ci)}] " +
                  $"/Resources << /XObject << /Im0 {imageObj} 0 R >> >> /Contents {contentObj} 0 R >>\nendobj\n");
                var content = $"q {pw.ToString("0.##", ci)} 0 0 {ph.ToString("0.##", ci)} 0 0 cm /Im0 Do Q";
                Obj(contentObj); W($"<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n");
                Obj(imageObj);
                W($"<< /Type /XObject /Subtype /Image /Width {w} /Height {h} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg.Length} >>\nstream\n");
                fs.Write(jpeg, 0, jpeg.Length);
                W("\nendstream\nendobj\n");
            }
            long xref = fs.Position;
            W($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
            foreach (var o in offsets) W($"{o:D10} 00000 n \n");
            W($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        }
    }
}

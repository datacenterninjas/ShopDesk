using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Printing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using D = System.Drawing;
using D2 = System.Drawing.Drawing2D;

namespace ShopDesk.Core
{
    // ------------------------------------------------------------------ printing

    public abstract class PageSpec { }

    /// <summary>One picture scaled to fill the printable area (turned sideways if that fits better).</summary>
    public class FitPage : PageSpec { public Func<D.Bitmap> Get; }

    /// <summary>Pictures placed at exact positions and sizes on the A4 sheet, in millimetres from the top-left corner.</summary>
    public class PlacedPage : PageSpec { public List<(Func<D.Bitmap> get, D.RectangleF mm)> Items = new List<(Func<D.Bitmap>, D.RectangleF)>(); }

    public enum PrinterState { Ready, Busy, Offline, NoPaper, Jam, Error, NotFound }

    public class PrintOutcome
    {
        public bool Ok;
        public string Message;
        public int Sheets;
    }

    public static class Printers
    {
        public static List<string> Installed()
        {
            try { return PrinterSettings.InstalledPrinters.Cast<string>().ToList(); }
            catch { return new List<string>(); }
        }

        /// <summary>The printer entry to use for black-and-white or colour jobs.</summary>
        public static string For(bool color)
        {
            var all = Installed();
            var chosen = Settings.Get(color ? "printer.color" : "printer.bw");
            if (!string.IsNullOrEmpty(chosen) && all.Contains(chosen)) return chosen;
            var epson = all.Where(p => p.IndexOf("L3250", StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            string pick = color
                ? epson.FirstOrDefault(p => p.IndexOf("Colo", StringComparison.OrdinalIgnoreCase) >= 0)
                : epson.FirstOrDefault(p => p.IndexOf("B-W", StringComparison.OrdinalIgnoreCase) >= 0 || p.IndexOf("BW", StringComparison.OrdinalIgnoreCase) >= 0);
            pick ??= epson.FirstOrDefault(p => p.IndexOf("Copy", StringComparison.OrdinalIgnoreCase) < 0) ?? epson.FirstOrDefault();
            if (pick == null)
            {
                try { pick = new PrinterSettings().PrinterName; } catch { }
            }
            return pick;
        }

        public static (PrinterState state, string message) Status(string name)
        {
            if (string.IsNullOrEmpty(name)) return (PrinterState.NotFound, "പ്രിന്റർ സെറ്റ് ചെയ്തിട്ടില്ല. ക്രമീകരണത്തിൽ പ്രിന്റർ തിരഞ്ഞെടുക്കുക.");
            try
            {
                using var server = new LocalPrintServer();
                using var q = server.GetPrintQueue(name);
                q.Refresh();
                return StatusOf(q);
            }
            catch (Exception)
            {
                return (PrinterState.NotFound, "പ്രിന്റർ കണ്ടെത്തിയില്ല. പ്രിന്റർ ഓൺ ആണോ, USB കേബിൾ കുത്തിയിട്ടുണ്ടോ എന്ന് നോക്കുക.");
            }
        }

        internal static (PrinterState, string) StatusOf(PrintQueue q)
        {
            if (q.IsPaperJammed) return (PrinterState.Jam, "പേപ്പർ കുടുങ്ങി. പതുക്കെ പേപ്പർ വലിച്ചെടുത്ത ശേഷം പ്രിന്ററിലെ B&W കോപ്പി ബട്ടൺ അമർത്തുക.");
            if (q.IsOutOfPaper || q.HasPaperProblem) return (PrinterState.NoPaper, "പേപ്പർ തീർന്നു. പിന്നിലെ ട്രേയിൽ പേപ്പർ ഇട്ട ശേഷം പ്രിന്ററിലെ B&W കോപ്പി ബട്ടൺ അമർത്തുക.");
            if (q.IsOffline || q.IsNotAvailable || q.IsPowerSaveOn && q.IsOffline)
                return (PrinterState.Offline, "പ്രിന്റർ കണക്റ്റ് ആയിട്ടില്ല. പ്രിന്റർ ഓൺ ആണോ, USB കേബിൾ രണ്ടറ്റത്തും ശരിയായി കുത്തിയിട്ടുണ്ടോ എന്ന് നോക്കുക.");
            if (q.IsDoorOpened) return (PrinterState.Error, "പ്രിന്ററിന്റെ കവർ തുറന്നിരിക്കുന്നു. അടയ്ക്കുക.");
            if (q.IsInError || q.NeedUserIntervention)
                return (PrinterState.Error, "പ്രിന്ററിൽ പ്രശ്നം. പ്രിന്ററിലെ ലൈറ്റുകൾ നോക്കുക (സഹായം → ലൈറ്റുകൾ).");
            if (q.IsPrinting || q.IsProcessing || q.NumberOfJobs > 0) return (PrinterState.Busy, "പ്രിന്റ് ചെയ്യുന്നു…");
            return (PrinterState.Ready, "പ്രിന്റർ റെഡി");
        }

        public static void CancelJob(string printer, string docName)
        {
            try
            {
                using var server = new LocalPrintServer();
                using var q = server.GetPrintQueue(printer);
                q.Refresh();
                foreach (PrintSystemJobInfo j in q.GetPrintJobInfoCollection())
                    if (j.Name == docName) { j.Cancel(); Log.Info("Cancelled job " + docName); }
            }
            catch (Exception ex) { Log.Error("CancelJob", ex); }
        }

        private static bool JobPresent(string printer, string docName, out (PrinterState, string) status)
        {
            using var server = new LocalPrintServer();
            using var q = server.GetPrintQueue(printer);
            q.Refresh();
            status = StatusOf(q);
            foreach (PrintSystemJobInfo j in q.GetPrintJobInfoCollection())
                if (j.Name == docName) return true;
            return false;
        }

        /// <summary>Waits until Windows has handed the job to the printer. Reports printer problems while waiting.</summary>
        internal static PrintOutcome WaitForJob(string printer, string docName, Action<string> onProblem, CancellationToken ct)
        {
            var end = DateTime.Now.AddMinutes(20);
            string last = null;
            Thread.Sleep(700);
            while (DateTime.Now < end)
            {
                if (ct.IsCancellationRequested) return new PrintOutcome { Ok = false, Message = "റദ്ദാക്കി" };
                try
                {
                    if (!JobPresent(printer, docName, out var st)) { if (last != null) onProblem?.Invoke(null); return new PrintOutcome { Ok = true }; }
                    var problem = st.Item1 is PrinterState.NoPaper or PrinterState.Jam or PrinterState.Offline or PrinterState.Error or PrinterState.NotFound ? st.Item2 : null;
                    if (problem != last) { last = problem; onProblem?.Invoke(problem); }
                }
                catch (Exception ex)
                {
                    Log.Error("WaitForJob", ex);
                    return new PrintOutcome { Ok = true };
                }
                Thread.Sleep(1000);
            }
            return new PrintOutcome { Ok = false, Message = "പ്രിന്റ് ഇപ്പോഴും കാത്തുനിൽക്കുന്നു. പ്രിന്റർ നോക്കുക." };
        }
    }

    /// <summary>One print job. Pages are drawn straight to the printer without the Windows print dialog.</summary>
    public class PrintSession
    {
        public string Printer { get; }
        public bool Color { get; }
        public string DocName { get; }
        public event Action<string> Problem;
        private readonly CancellationTokenSource _cts = new CancellationTokenSource();

        public PrintSession(bool color, string title)
        {
            Color = color;
            Printer = Printers.For(color);
            var safe = new string((title ?? "job").Where(c => c >= 32 && c < 127).ToArray());
            DocName = $"ShopDesk {DateTime.Now:HHmmss} {Guid.NewGuid().ToString("N").Substring(0, 6)} {safe}".Trim();
            if (DocName.Length > 120) DocName = DocName.Substring(0, 120);
        }

        public void Cancel()
        {
            _cts.Cancel();
            Printers.CancelJob(Printer, DocName);
        }

        public Task<PrintOutcome> RunAsync(IList<PageSpec> pages) => Task.Run(() => Run(pages));

        private PrintOutcome Run(IList<PageSpec> pages)
        {
            if (string.IsNullOrEmpty(Printer)) return new PrintOutcome { Ok = false, Message = "പ്രിന്റർ കണ്ടെത്തിയില്ല." };
            using var pd = new PrintDocument();
            pd.DocumentName = DocName;
            pd.PrinterSettings.PrinterName = Printer;
            if (!pd.PrinterSettings.IsValid) return new PrintOutcome { Ok = false, Message = "പ്രിന്റർ കണ്ടെത്തിയില്ല: " + Printer };
            pd.PrinterSettings.Copies = 1;
            bool color = Color && pd.PrinterSettings.SupportsColor;
            PaperSize a4 = null;
            try { a4 = pd.PrinterSettings.PaperSizes.Cast<PaperSize>().FirstOrDefault(p => p.Kind == PaperKind.A4); } catch { }
            pd.DefaultPageSettings.Color = color;
            if (a4 != null) pd.DefaultPageSettings.PaperSize = a4;
            pd.DefaultPageSettings.Landscape = false;
            pd.PrintController = new StandardPrintController();
            pd.QueryPageSettings += (s, e) =>
            {
                e.PageSettings.Color = color;
                e.PageSettings.Landscape = false;
                if (a4 != null) e.PageSettings.PaperSize = a4;
            };

            int i = 0;
            Exception err = null;
            double inkBlack = 0, inkColor = 0;
            pd.PrintPage += (s, e) =>
            {
                try
                {
                    var g = e.Graphics;
                    g.InterpolationMode = D2.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = D2.PixelOffsetMode.HighQuality;
                    var pa = e.PageSettings.PrintableArea;
                    float hx = e.PageSettings.HardMarginX, hy = e.PageSettings.HardMarginY;
                    double pageArea = Math.Max(1, e.PageBounds.Width * (double)e.PageBounds.Height);
                    var spec = pages[i];
                    if (spec is FitPage fp && fp.Get != null)
                    {
                        using var raw = fp.Get();
                        using var bmp = color ? null : ImageTools.ToGray(raw);
                        var pic = bmp ?? raw;
                        var area = new D.RectangleF(pa.X - hx, pa.Y - hy, pa.Width, pa.Height);
                        var drawn = DrawFit(g, pic, area);
                        var cov = ImageTools.Coverage(pic);
                        double share = drawn.Width * (double)drawn.Height / pageArea;
                        inkBlack += cov.black * share; inkColor += cov.color * share;
                    }
                    else if (spec is PlacedPage pp)
                    {
                        foreach (var (get, mm) in pp.Items)
                        {
                            using var raw = get();
                            if (raw == null) continue;
                            using var bmp = color ? null : ImageTools.ToGray(raw);
                            var pic = bmp ?? raw;
                            var r = new D.RectangleF(mm.X / 25.4f * 100 - hx, mm.Y / 25.4f * 100 - hy, mm.Width / 25.4f * 100, mm.Height / 25.4f * 100);
                            var drawn = DrawFit(g, pic, r, rotate: false);
                            var cov = ImageTools.Coverage(pic);
                            double share = drawn.Width * (double)drawn.Height / pageArea;
                            inkBlack += cov.black * share; inkColor += cov.color * share;
                        }
                    }
                }
                catch (Exception ex)
                {
                    err = ex;
                    e.Cancel = true;
                    e.HasMorePages = false;
                    return;
                }
                i++;
                e.HasMorePages = i < pages.Count;
            };

            try { pd.Print(); }
            catch (Exception ex)
            {
                Log.Error("Print", ex);
                return new PrintOutcome { Ok = false, Message = "പ്രിന്റ് അയയ്ക്കാൻ കഴിഞ്ഞില്ല. പ്രിന്റർ ഓൺ ആണോ എന്ന് നോക്കുക." };
            }
            if (err != null)
            {
                Log.Error("Print page", err);
                return new PrintOutcome { Ok = false, Message = "പേജ് തയ്യാറാക്കുന്നതിൽ പ്രശ്നം: " + err.Message };
            }
            Ink.Add(inkBlack, inkColor);
            var outcome = Printers.WaitForJob(Printer, DocName, p => Problem?.Invoke(p), _cts.Token);
            outcome.Sheets = i;
            Log.Info($"Printed {i} page(s) on {Printer} ({(color ? "colour" : "b/w")}): {(outcome.Ok ? "ok" : outcome.Message)}");
            return outcome;
        }

        private static D.RectangleF DrawFit(D.Graphics g, D.Bitmap pic, D.RectangleF area, bool rotate = true)
        {
            D.Bitmap turned = null;
            try
            {
                var src = pic;
                if (rotate && pic.Width > pic.Height * 1.05 && area.Height > area.Width)
                {
                    turned = (D.Bitmap)pic.Clone();
                    turned.RotateFlip(D.RotateFlipType.Rotate90FlipNone);
                    src = turned;
                }
                double s = Math.Min(area.Width / src.Width, area.Height / src.Height);
                float w = (float)(src.Width * s), h = (float)(src.Height * s);
                var dest = new D.RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
                g.DrawImage(src, dest);
                return dest;
            }
            finally { turned?.Dispose(); }
        }
    }

    /// <summary>Renders each page once at print resolution and keeps it on disk, so extra copies are quick.</summary>
    public class PageCache : IDisposable
    {
        private readonly IDoc _doc;
        private readonly string _dir;
        private readonly Dictionary<int, string> _files = new Dictionary<int, string>();
        private readonly object _gate = new object();

        public PageCache(IDoc doc)
        {
            _doc = doc;
            _dir = Path.Combine(Paths.Temp, "print", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        public D.Bitmap Page(int index)
        {
            string f;
            lock (_gate)
            {
                if (!_files.TryGetValue(index, out f))
                {
                    using var b = _doc.RenderAsync(index, 3508, 3508).GetAwaiter().GetResult();
                    f = Path.Combine(_dir, index + ".png");
                    b.Save(f, D.Imaging.ImageFormat.Png);
                    _files[index] = f;
                }
            }
            using var tmp = D.Image.FromFile(f);
            return ImageTools.To24(tmp);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, true); } catch { }
        }
    }

    /// <summary>Ink is estimated from how much of each printed page is covered, not read from the printer.</summary>
    public static class Ink
    {
        public static event Action Changed;
        private const double IsoCoverage = 0.05; // Epson's page yields assume about 5% coverage

        public static void Add(double blackPages, double colorPages)
        {
            if (blackPages > 0.0001) Settings.Add("ink.black.used", blackPages / IsoCoverage);
            if (colorPages > 0.0001) Settings.Add("ink.color.used", colorPages / IsoCoverage);
            Changed?.Invoke();
        }

        public static double BlackLeft => Left("ink.black.used", "ink.black.cap");
        public static double ColorLeft => Left("ink.color.used", "ink.color.cap");

        private static double Left(string used, string cap)
        {
            var c = Math.Max(1, Settings.GetDouble(cap, 1));
            return Math.Max(0, Math.Min(1, 1 - Settings.GetDouble(used) / c));
        }

        public static void Refilled(bool black)
        {
            Settings.Set(black ? "ink.black.used" : "ink.color.used", "0");
            Settings.Set(black ? "ink.black.refilled" : "ink.color.refilled", Db.Now());
            Log.Info("Ink refilled: " + (black ? "black" : "colour"));
            Changed?.Invoke();
        }
    }

    // ------------------------------------------------------------------ scanning

    public class ScannerException : Exception
    {
        public ScannerException(string msg) : base(msg) { }
    }

    public class ScanResult
    {
        public D.Bitmap Image;
        public double Dpi;
    }

    /// <summary>Scans from the Epson's glass through Windows Image Acquisition (needs Epson's scanner driver).</summary>
    public static class Scanner
    {
        private const string FormatBmp = "{B96B3CAB-0728-11D3-9D7B-0000F81EF32E}";

        public static Task<ScanResult> ScanAsync(bool color, int dpi) => Task.Run(() => RunSta(() => ScanCore(color, dpi)));

        private static T RunSta<T>(Func<T> f)
        {
            T result = default;
            Exception error = null;
            var t = new Thread(() =>
            {
                try { result = f(); }
                catch (Exception ex) { error = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            t.Join();
            if (error != null) throw error;
            return result;
        }

        private static ScanResult ScanCore(bool color, int dpi)
        {
            var type = Type.GetTypeFromProgID("WIA.DeviceManager");
            if (type == null) throw new ScannerException("Windows-ലെ സ്കാനർ സംവിധാനം (WIA) ലഭ്യമല്ല.");
            dynamic manager = Activator.CreateInstance(type);
            dynamic info = null;
            foreach (dynamic di in manager.DeviceInfos)
            {
                if ((int)di.Type == 1) { info = di; break; }
            }
            if (info == null)
                throw new ScannerException("സ്കാനർ കണ്ടെത്താനായില്ല. പ്രിന്റർ ഓൺ ആണോ, USB കേബിൾ കുത്തിയിട്ടുണ്ടോ എന്ന് നോക്കുക. (Epson Scan 2 ഡ്രൈവർ ഇൻസ്റ്റാൾ ചെയ്യണം)");

            dynamic device = null;
            try
            {
                device = info.Connect();
                dynamic item = device.Items[1];
                SetProp(item, 6146, color ? 1 : 2); // intent: 1 colour, 2 greyscale
                int actual = dpi;
                foreach (var d in new[] { dpi, 300, 200, 150 })
                {
                    if (SetProp(item, 6147, d) && SetProp(item, 6148, d)) { actual = d; break; }
                }
                var read = GetProp(item, 6147);
                if (read is int ri && ri > 0) actual = ri;
                SetProp(item, 6149, 0);
                SetProp(item, 6150, 0);
                int wantW = (int)(8.5 * actual), wantH = (int)(11.69 * actual);
                int maxW = GetMax(item, 6151), maxH = GetMax(item, 6152);
                SetProp(item, 6151, maxW > 0 ? Math.Min(wantW, maxW) : wantW);
                SetProp(item, 6152, maxH > 0 ? Math.Min(wantH, maxH) : wantH);

                dynamic image = item.Transfer(FormatBmp);
                var tmp = Path.Combine(Paths.Temp, "scan-" + Guid.NewGuid().ToString("N") + ".bmp");
                image.SaveFile(tmp);
                D.Bitmap bmp;
                using (var img = D.Image.FromFile(tmp)) bmp = ImageTools.To24(img);
                try { File.Delete(tmp); } catch { }
                Log.Info($"Scanned {(color ? "colour" : "grey")} at {actual} dpi: {bmp.Width}x{bmp.Height}");
                return new ScanResult { Image = bmp, Dpi = actual };
            }
            catch (COMException ex)
            {
                Log.Error("Scan", ex);
                throw new ScannerException(Explain(ex.HResult));
            }
            finally
            {
                if (device != null) try { Marshal.FinalReleaseComObject(device); } catch { }
            }
        }

        private static string Explain(int hr) => (uint)hr switch
        {
            0x80210006 => "സ്കാനർ തിരക്കിലാണ്. അൽപം കഴിഞ്ഞ് വീണ്ടും ശ്രമിക്കുക.",
            0x80210005 or 0x80210015 or 0x8021000A => "സ്കാനർ ലഭ്യമല്ല. പ്രിന്റർ ഓൺ ആണോ, USB കേബിൾ കുത്തിയിട്ടുണ്ടോ എന്ന് നോക്കുക.",
            0x80210064 => "സ്കാൻ റദ്ദാക്കി.",
            0x80210003 => "സ്കാനറിൽ പേപ്പർ പ്രശ്നം. ഗ്ലാസിൽ വെച്ച് മൂടി അടയ്ക്കുക.",
            _ => $"സ്കാൻ ചെയ്യാൻ കഴിഞ്ഞില്ല (കോഡ് 0x{hr:X8}). പ്രിന്റർ ഓഫ് ചെയ്ത് ഓൺ ചെയ്ത് വീണ്ടും ശ്രമിക്കുക."
        };

        private static bool SetProp(dynamic item, int id, object value)
        {
            foreach (dynamic p in item.Properties)
            {
                if ((int)p.PropertyID != id) continue;
                try { p.Value = value; return true; }
                catch { return false; }
            }
            return false;
        }

        private static object GetProp(dynamic item, int id)
        {
            foreach (dynamic p in item.Properties)
                if ((int)p.PropertyID == id) { try { return (object)p.Value; } catch { return null; } }
            return null;
        }

        private static int GetMax(dynamic item, int id)
        {
            foreach (dynamic p in item.Properties)
                if ((int)p.PropertyID == id) { try { return (int)p.SubTypeMax; } catch { return 0; } }
            return 0;
        }
    }

    // ------------------------------------------------------------------ internet

    public enum NetState { Checking, Online, NoInternet, NoWifi }

    public class NetStatus
    {
        public NetState State;
        public string Ssid;
        public long BytesToday;
    }

    /// <summary>Checks the phone hotspot connection and whether the internet actually works.</summary>
    public class NetMonitor : IDisposable
    {
        public event Action<NetStatus> Changed;
        public NetStatus Last { get; private set; } = new NetStatus { State = NetState.Checking };
        private Timer _timer;
        private readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        private long _lastBytes = -1;
        private int _busy;

        public void Start() => _timer = new Timer(_ => Check(), null, 1000, 15000);
        public void CheckNow() => Task.Run(Check);

        private void Check()
        {
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var nics = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .ToList();
                var connected = nics.Where(n =>
                {
                    try { return n.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); }
                    catch { return false; }
                }).ToList();

                long bytes = 0;
                foreach (var n in connected) { try { var st = n.GetIPStatistics(); bytes += st.BytesReceived + st.BytesSent; } catch { } }
                TrackData(bytes);

                var status = new NetStatus { BytesToday = (long)Settings.GetDouble("data." + Db.Day(DateTime.Today)) };
                if (connected.Any(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)) status.Ssid = CurrentSsid();

                if (connected.Count == 0) status.State = NetState.NoWifi;
                else status.State = Probe() ? NetState.Online : NetState.NoInternet;

                if (status.State == NetState.Online && !string.IsNullOrEmpty(status.Ssid) && Settings.Get("wifi.ssid") != status.Ssid)
                    Settings.Set("wifi.ssid", status.Ssid);

                Last = status;
                Changed?.Invoke(status);
            }
            catch (Exception ex) { Log.Error("NetMonitor", ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }

        private bool Probe()
        {
            try
            {
                var t = _http.GetStringAsync("http://www.msftconnecttest.com/connecttest.txt");
                if (t.Wait(6500) && t.Result.Contains("Microsoft Connect Test")) return true;
            }
            catch { }
            try
            {
                var r = _http.GetAsync("http://clients3.google.com/generate_204");
                if (r.Wait(6500) && (int)r.Result.StatusCode == 204) return true;
            }
            catch { }
            return false;
        }

        private void TrackData(long bytes)
        {
            if (_lastBytes >= 0 && bytes >= _lastBytes)
            {
                var delta = bytes - _lastBytes;
                if (delta > 0) Settings.Add("data." + Db.Day(DateTime.Today), delta);
            }
            _lastBytes = bytes;
        }

        private static string RunNetsh(string args)
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "netsh.exe"), args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using var p = Process.Start(psi);
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return output;
        }

        private static string CurrentSsid()
        {
            try
            {
                foreach (var line in RunNetsh("wlan show interfaces").Split('\n'))
                {
                    var t = line.Trim();
                    if (t.StartsWith("SSID", StringComparison.OrdinalIgnoreCase) && !t.StartsWith("BSSID", StringComparison.OrdinalIgnoreCase))
                    {
                        var i = t.IndexOf(':');
                        if (i > 0) return t.Substring(i + 1).Trim();
                    }
                }
            }
            catch { }
            return null;
        }

        /// <summary>Asks Windows to reconnect to the saved phone hotspot.</summary>
        public Task<bool> ReconnectAsync() => Task.Run(() =>
        {
            var ssid = Settings.Get("wifi.ssid");
            if (string.IsNullOrEmpty(ssid)) return false;
            try
            {
                var o = RunNetsh($"wlan connect name=\"{ssid.Replace("\"", "")}\"");
                Log.Info("Reconnect: " + o.Trim());
                Thread.Sleep(5000);
                Check();
                return true;
            }
            catch (Exception ex) { Log.Error("Reconnect", ex); return false; }
        });

        public void Dispose() { _timer?.Dispose(); _http.Dispose(); }
    }

    // ------------------------------------------------------------------ Google Sheet copy

    /// <summary>Copies day book entries to a Google Sheet (through an Apps Script web app) whenever the internet is on.</summary>
    public static class SheetSync
    {
        private static int _busy;
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };

        public static async Task RunAsync()
        {
            var url = Settings.Get("sync.url");
            if (string.IsNullOrWhiteSpace(url)) return;
            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var entries = Book.Unsynced();
                var closings = Book.UnsyncedClosings();
                if (entries.Count == 0 && closings.Count == 0) return;
                var payload = new
                {
                    shop = Settings.Get("shop.name"),
                    entries = entries.Select(e => new
                    {
                        id = e.Id, ts = e.Ts, day = e.Day, kind = e.Kind, item = e.Item, pages = e.Pages, copies = e.Copies,
                        color = e.Color, rate = e.Rate, amount = e.Amount, listAmount = e.ListAmount,
                        overrideReason = e.OverrideReason ?? "", voided = e.Voided, voidReason = e.VoidReason ?? "", user = e.User ?? ""
                    }),
                    closings = closings.Select(c => new { day = c.day, expected = c.expected, cash = c.cash, upi = c.upi })
                };
                var json = JsonSerializer.Serialize(payload);
                using var resp = await Http.PostAsync(url.Trim(), new StringContent(json, Encoding.UTF8, "application/json"));
                var text = await resp.Content.ReadAsStringAsync();
                if (resp.IsSuccessStatusCode && text.Trim().StartsWith("OK"))
                {
                    Book.MarkSynced(entries.Select(e => e.Id));
                    Book.MarkClosingsSynced(closings.Select(c => c.day));
                    Settings.Set("sync.last", Db.Now());
                    Log.Info($"Sheet sync: {entries.Count} entries, {closings.Count} closings");
                }
                else Log.Error($"Sheet sync failed: {(int)resp.StatusCode} {text.Substring(0, Math.Min(200, text.Length))}");
            }
            catch (Exception ex) { Log.Error("Sheet sync", ex); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        }
    }
}

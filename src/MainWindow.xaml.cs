using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ShopDesk.Core;
using ShopDesk.Views;

namespace ShopDesk
{
    public partial class MainWindow : Window
    {
        public static MainWindow Current { get; private set; }

        public readonly InboxWatcher Inbox = new InboxWatcher();
        public readonly NetMonitor Net = new NetMonitor();

        private PrintView _print;
        private XeroxView _xerox;
        private ScanView _scan;
        private BookView _book;
        private HelpView _help;
        private SettingsView _settings;
        private RadioButton _lastNav;
        private readonly DispatcherTimer _clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        private readonly DispatcherTimer _printerTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        private readonly DispatcherTimer _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        private string _lastDay = DateTime.Today.ToString("d");

        public MainWindow()
        {
            Current = this;
            InitializeComponent();
            // Older versions saved "ShopDesk" as the shop name; show the shop's own name instead.
            var saved = Settings.Get("shop.name");
            if (string.IsNullOrWhiteSpace(saved) || saved == "ShopDesk") Settings.Set("shop.name", AppInfo.Name);
            Title = AppInfo.Name;
            ShopName.Text = Settings.Get("shop.name");

            _print = new PrintView();
            Host.Content = _print;
            _lastNav = NavPrint;

            Inbox.NewFile += f => Ui.OnUi(() =>
            {
                Ui.Chime();
                _print.Refresh(selectId: _print.IsVisible ? (long?)null : f.Id);
                UpdateBadge();
            });
            FileStore.Changed += () => Ui.OnUi(UpdateBadge);
            Book.Changed += () => Ui.OnUi(UpdateToday);
            Net.Changed += s => Ui.OnUi(() => ShowNet(s));

            _clock.Tick += (s, e) => Tick();
            _printerTimer.Tick += (s, e) => UpdatePrinter();
            _syncTimer.Tick += (s, e) => { if (Net.Last.State == NetState.Online) _ = SheetSync.RunAsync(); };

            Loaded += (s, e) =>
            {
                Inbox.Start();
                Net.Start();
                _clock.Start();
                _printerTimer.Start();
                _syncTimer.Start();
                Tick();
                UpdatePrinter();
                UpdateToday();
                UpdateBadge();
                if (Settings.CheckPin("1234") && string.IsNullOrEmpty(Settings.Get("pin.warned")))
                {
                    Settings.Set("pin.warned", "1");
                    Ui.Info("PIN മാറ്റുക", "ക്രമീകരണങ്ങളുടെ PIN ഇപ്പോൾ 1234 ആണ്. ക്രമീകരണം → PIN മാറ്റുക എന്നതിൽ പുതിയ PIN സെറ്റ് ചെയ്യുക.\n\n(Settings PIN is 1234. Please change it.)");
                }
            };
            Closed += (s, e) => { Inbox.Dispose(); Net.Dispose(); };
        }

        private void Tick()
        {
            var now = DateTime.Now;
            Clock.Text = now.ToString("dddd, d MMMM  h:mm tt", CultureInfo.GetCultureInfo("ml-IN"));
            var day = DateTime.Today.ToString("d");
            if (day != _lastDay)
            {
                _lastDay = day;
                UpdateToday();
                Inbox.Housekeeping();
                _print?.Refresh();
            }
        }

        private void UpdateToday() => TodayTotal.Text = Fmt.Money(Book.Total(DateTime.Today, DateTime.Today));

        private void UpdateBadge()
        {
            var n = FileStore.NewCount();
            Badge.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            BadgeText.Text = n.ToString();
        }

        private void UpdatePrinter()
        {
            var bw = Printers.For(false);
            System.Threading.Tasks.Task.Run(() => Printers.Status(bw)).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                var (state, msg) = t.Result;
                Ui.OnUi(() =>
                {
                    PrinterDot.Fill = state switch
                    {
                        PrinterState.Ready => Ui.Res("Good"),
                        PrinterState.Busy => Ui.Res("Accent"),
                        PrinterState.NoPaper or PrinterState.Jam => Ui.Res("Warn"),
                        _ => Ui.Res("Bad")
                    };
                    PrinterText.Text = state switch
                    {
                        PrinterState.Ready => "പ്രിന്റർ റെഡി",
                        PrinterState.Busy => "പ്രിന്റ് ചെയ്യുന്നു",
                        PrinterState.NoPaper => "പേപ്പർ ഇല്ല",
                        PrinterState.Jam => "പേപ്പർ കുടുങ്ങി",
                        PrinterState.Offline => "പ്രിന്റർ ഓഫ്‌ലൈൻ",
                        PrinterState.NotFound => "പ്രിന്റർ ഇല്ല",
                        _ => "പ്രിന്ററിൽ പ്രശ്നം"
                    };
                    _help?.ShowPrinter(state, msg);
                });
            });
        }

        private void ShowNet(NetStatus s)
        {
            NetDot.Fill = s.State switch
            {
                NetState.Online => Ui.Res("Good"),
                NetState.NoInternet => Ui.Res("Warn"),
                NetState.NoWifi => Ui.Res("Bad"),
                _ => Brushes.Gray
            };
            NetText.Text = s.State switch
            {
                NetState.Online => "ഇന്റർനെറ്റ് ഉണ്ട്",
                NetState.NoInternet => "ഇന്റർനെറ്റ് ഇല്ല",
                NetState.NoWifi => "ഹോട്ട്‌സ്പോട്ട് ഇല്ല",
                _ => "നോക്കുന്നു…"
            };
            _help?.ShowNet(s);
            if (s.State == NetState.Online) _ = SheetSync.RunAsync();
        }

        private void Pill_Click(object sender, RoutedEventArgs e) => NavHelp.IsChecked = true;

        private void Nav_Checked(object sender, RoutedEventArgs e)
        {
            if (Host == null) return;
            var rb = (RadioButton)sender;
            if (rb == NavSettings)
            {
                if (!Ui.AskPin())
                {
                    Dispatcher.BeginInvoke(new Action(() => _lastNav.IsChecked = true));
                    return;
                }
                _settings ??= new SettingsView();
                _settings.Load();
                Host.Content = _settings;
            }
            else if (rb == NavPrint) { Host.Content = _print; _print.Refresh(); }
            else if (rb == NavXerox) Host.Content = _xerox ??= new XeroxView();
            else if (rb == NavScan) { _scan ??= new ScanView(); _scan.Refresh(); Host.Content = _scan; }
            else if (rb == NavBook) { _book ??= new BookView(); _book.Refresh(); Host.Content = _book; }
            else if (rb == NavHelp)
            {
                _help ??= new HelpView();
                _help.Refresh();
                _help.ShowNet(Net.Last);
                Host.Content = _help;
                UpdatePrinter();
            }
            _lastNav = rb;
        }

        /// <summary>Jumps to the Print screen with a file selected (used after scanning).</summary>
        public void ShowInPrint(long fileId)
        {
            NavPrint.IsChecked = true;
            _print.Refresh(selectId: fileId);
        }
    }
}

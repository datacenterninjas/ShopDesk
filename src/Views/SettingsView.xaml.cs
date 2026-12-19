using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ShopDesk.Core;
using D = System.Drawing;

namespace ShopDesk.Views
{
    public partial class SettingsView : UserControl
    {
        private (TextBox box, string key)[] _numbers;

        public SettingsView()
        {
            InitializeComponent();
            _numbers = new[]
            {
                (RatePrintBw, "rate.print.bw"), (RatePrintColor, "rate.print.color"),
                (RateXeroxBw, "rate.xerox.bw"), (RateXeroxColor, "rate.xerox.color"),
                (RateIdBw, "rate.idcopy.bw"), (RateIdColor, "rate.idcopy.color"),
                (RateScan, "rate.scan"), (MinCharge, "min.charge"),
                (ArchiveHours, "archive.hours"), (RetentionDays, "retention.days"),
                (InkBlackCap, "ink.black.cap"), (InkColorCap, "ink.color.cap")
            };
        }

        public void Load()
        {
            Settings.Reload();
            foreach (var (box, key) in _numbers) box.Text = Settings.Get(key);
            BillSide.IsChecked = Settings.Get("duplex.billing") != "sheet";
            BillSheet.IsChecked = Settings.Get("duplex.billing") == "sheet";
            QuickItems.Text = Settings.Get("quick.items");
            UploadPresets.Text = Settings.Get("upload.presets");
            DuplexReverse.IsChecked = Settings.GetBool("duplex.reverse");
            ShopNameBox.Text = Settings.Get("shop.name");
            HelpPhone.Text = Settings.Get("help.phone");
            SyncUrl.Text = Settings.Get("sync.url");
            var last = Settings.Get("sync.last");
            SyncInfo.Text = string.IsNullOrEmpty(last) ? "ഇതുവരെ അയച്ചിട്ടില്ല." : $"അവസാനം അയച്ചത്: {last}";

            var printers = Printers.Installed();
            PrinterBw.ItemsSource = printers;
            PrinterColor.ItemsSource = printers;
            PrinterBw.SelectedItem = Printers.For(false);
            PrinterColor.SelectedItem = Printers.For(true);
            AboutText.Text = $"{AppInfo.Name} {typeof(App).Assembly.GetName().Version?.ToString(3)} · ഡാറ്റ: {Paths.DataRoot} · അക്കൗണ്ട്: {Paths.User}";
            SavedText.Text = "";
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var values = new Dictionary<string, string>();
            foreach (var (box, key) in _numbers)
            {
                var v = Fmt.ParseMoney(box.Text);
                if (double.IsNaN(v) || v < 0)
                {
                    Ui.Info("സംഖ്യ ശരിയല്ല", "ഈ ബോക്സിൽ ശരിയായ സംഖ്യ നൽകുക.");
                    box.Focus();
                    return;
                }
                values[key] = v.ToString("0.##", CultureInfo.InvariantCulture);
            }
            if (Fmt.ParseMoney(InkBlackCap.Text) < 100 || Fmt.ParseMoney(InkColorCap.Text) < 100)
            {
                Ui.Info("ഇങ്ക് കണക്ക്", "ഇങ്ക് പേജ് എണ്ണം 100-ൽ കൂടുതൽ ആയിരിക്കണം.");
                return;
            }
            foreach (var kv in values) Settings.Set(kv.Key, kv.Value);
            Settings.Set("duplex.billing", BillSheet.IsChecked == true ? "sheet" : "side");
            Settings.Set("quick.items", QuickItems.Text.Replace("\r", "").Trim());
            Settings.Set("upload.presets", UploadPresets.Text.Replace("\r", "").Trim());
            Settings.Set("duplex.reverse", DuplexReverse.IsChecked == true ? "1" : "0");
            Settings.Set("shop.name", string.IsNullOrWhiteSpace(ShopNameBox.Text) ? AppInfo.Name : ShopNameBox.Text.Trim());
            Settings.Set("help.phone", HelpPhone.Text.Trim());
            Settings.Set("sync.url", SyncUrl.Text.Trim());
            if (PrinterBw.SelectedItem is string bw) Settings.Set("printer.bw", bw);
            if (PrinterColor.SelectedItem is string col) Settings.Set("printer.color", col);
            if (MainWindow.Current != null) MainWindow.Current.ShopName.Text = Settings.Get("shop.name");
            Log.Info("Settings saved");
            SavedText.Text = "സേവ് ചെയ്തു ✓";
        }

        private void Pin_Click(object sender, RoutedEventArgs e)
        {
            var a = Ui.Ask("പുതിയ PIN", "പുതിയ PIN നൽകുക (4 അക്കമോ അതിൽ കൂടുതലോ)", secret: true);
            if (a == null) return;
            a = a.Trim();
            if (a.Length < 4) { Ui.Info("PIN ചെറുതാണ്", "കുറഞ്ഞത് 4 അക്കം വേണം."); return; }
            var b = Ui.Ask("PIN വീണ്ടും", "അതേ PIN ഒരിക്കൽ കൂടി നൽകുക", secret: true);
            if (b == null) return;
            if (a != b.Trim()) { Ui.Info("PIN ഒത്തുപോകുന്നില്ല", "രണ്ടും ഒരേ PIN ആയിരിക്കണം."); return; }
            Settings.SetPin(a);
            Ui.Info("PIN മാറ്റി", "പുതിയ PIN സേവ് ചെയ്തു. ഓർമ്മിക്കുക.");
        }

        private void Data_Click(object sender, RoutedEventArgs e) => Ui.OpenFile(Paths.DataRoot);
        private void Logs_Click(object sender, RoutedEventArgs e) => Ui.OpenFile(Paths.Logs);

        private async void SyncNow_Click(object sender, RoutedEventArgs e)
        {
            Save_Click(sender, e);
            SyncInfo.Text = "അയയ്ക്കുന്നു…";
            await SheetSync.RunAsync();
            var last = Settings.Get("sync.last");
            SyncInfo.Text = string.IsNullOrEmpty(last) ? "അയയ്ക്കാൻ കഴിഞ്ഞില്ല. URL, ഇന്റർനെറ്റ് എന്നിവ നോക്കുക (ലോഗ് ഫയൽ കാണുക)." : $"അവസാനം അയച്ചത്: {last}";
        }

        /// <summary>Prints four numbered pages with the guided two-sided steps, to check the paper-flip instructions.</summary>
        private async void DuplexTest_Click(object sender, RoutedEventArgs e)
        {
            Save_Click(sender, e);
            Func<int, Func<D.Bitmap>> page = n => () =>
            {
                var b = new D.Bitmap(1240, 1754);
                b.SetResolution(150, 150);
                using var g = D.Graphics.FromImage(b);
                g.Clear(D.Color.White);
                using var big = new D.Font("Arial", 220, D.FontStyle.Bold);
                using var small = new D.Font("Arial", 28);
                g.DrawString(n.ToString(), big, D.Brushes.Black, 380, 500);
                g.DrawString("TOP ↑   page " + n + "   (Kannan Stores two-sided test)", small, D.Brushes.Black, 120, 80);
                return b;
            };
            var backs = new List<int> { 2, 4 };
            if (Settings.GetBool("duplex.reverse")) backs.Reverse();
            var s1 = new PrintSession(false, "duplex test front");
            var r1 = await s1.RunAsync(new List<PageSpec> { new FitPage { Get = page(1) }, new FitPage { Get = page(3) } });
            if (!r1.Ok) { Ui.Info("പ്രിന്റ് ആയില്ല", r1.Message); return; }
            var ok = Ui.Steps("ടെസ്റ്റ്: പിൻവശം", new[]
            {
                "1, 3 പേജുകൾ പ്രിന്റ് ആയി. പേപ്പറുകൾ ക്രമം മാറ്റാതെ എടുക്കുക.",
                "കെട്ട് മുഴുവനായി ഇടത്തുനിന്ന് വലത്തോട്ട് മറിക്കുക (പ്രിന്റ് ചെയ്ത വശം താഴേക്ക്).",
                "നേരത്തെ ആദ്യം കയറിയ അറ്റം തന്നെ താഴേക്ക് വരുന്ന രീതിയിൽ പിന്നിലെ ട്രേയിൽ വയ്ക്കുക."
            }, "പിൻവശം പ്രിന്റ് ചെയ്യുക");
            if (!ok) return;
            var s2 = new PrintSession(false, "duplex test back");
            var r2 = await s2.RunAsync(backs.ConvertAll(n => (PageSpec)new FitPage { Get = page(n) }));
            if (!r2.Ok) { Ui.Info("പ്രിന്റ് ആയില്ല", r2.Message); return; }
            Ui.Info("ടെസ്റ്റ് നോക്കുക",
                "1-ന്റെ പിന്നിൽ 2, 3-ന്റെ പിന്നിൽ 4 — രണ്ടും നേരെ (TOP മുകളിൽ) ആണെങ്കിൽ എല്ലാം ശരി.\n\n" +
                "2-ഉം 4-ഉം സ്ഥാനം മാറിയാണ് വന്നതെങ്കിൽ 'പിൻവശത്തെ പേജുകൾ തിരിച്ച് ക്രമത്തിൽ' ബോക്സ് മാറ്റി സേവ് ചെയ്യുക.\n\n" +
                "തലകീഴായാണ് വന്നതെങ്കിൽ, പേപ്പർ തിരികെ വയ്ക്കുമ്പോൾ മറ്റേ അറ്റം താഴേക്ക് വയ്ക്കണം. സഹായത്തിന് വിളിക്കുക.");
        }
    }
}

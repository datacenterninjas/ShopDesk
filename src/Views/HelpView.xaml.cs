using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using ShopDesk.Core;

namespace ShopDesk.Views
{
    /// <summary>Internet and printer status, ink estimate, and a guide to the L3250's warning lights.</summary>
    public partial class HelpView : UserControl
    {
        private enum L { Off, On, Flash, FlashAlt }

        // Patterns and meanings from Epson's L3250 User's Guide ("Product Light Status").
        private static readonly (string title, string meaning, bool callService, L power, L wifi, L direct, L ink, L paper)[] Patterns =
        {
            ("പവർ ലൈറ്റ് മിന്നുന്നു", "പ്രിന്റർ ജോലിയിലാണ്. മിന്നൽ നിൽക്കുന്നതുവരെ പ്രിന്റർ ഓഫ് ചെയ്യരുത്.", false, L.Flash, L.Off, L.Off, L.Off, L.Off),
            ("പേപ്പർ ലൈറ്റ് കത്തി നിൽക്കുന്നു", "പേപ്പർ ഇല്ല, അല്ലെങ്കിൽ ഒന്നിലധികം ഷീറ്റ് ഒരുമിച്ച് കയറി. പിന്നിലെ ട്രേയിൽ പേപ്പർ ശരിയായി വച്ച് B&W കോപ്പി ബട്ടൺ അമർത്തുക.", false, L.On, L.Off, L.Off, L.Off, L.On),
            ("പേപ്പർ ലൈറ്റ് മിന്നുന്നു", "പേപ്പർ ഉള്ളിൽ കുടുങ്ങി. പതുക്കെ വലിച്ചെടുത്ത് B&W കോപ്പി ബട്ടൺ അമർത്തുക.", false, L.On, L.Off, L.Off, L.Off, L.Flash),
            ("ഇങ്കും പേപ്പറും ഒരുമിച്ച് മിന്നുന്നു", "പ്രിന്ററിനുള്ളിലെ ഇങ്ക് പാഡ് നിറയാറായി. എപ്സൺ സർവീസ് സെന്ററിൽ ബന്ധപ്പെടുക. കമ്പ്യൂട്ടറിൽ തുടരാനുള്ള സന്ദേശം വന്നാൽ B&W കോപ്പി ബട്ടൺ അമർത്തി തൽക്കാലം തുടരാം.", true, L.On, L.Off, L.Off, L.Flash, L.Flash),
            ("ഇങ്കും പേപ്പറും മാറിമാറി മിന്നുന്നു", "ബോർഡർലെസ് പ്രിന്റിംഗിനുള്ള ഇങ്ക് പാഡ് നിറയാറായി. എപ്സൺ സർവീസിൽ ബന്ധപ്പെടുക. സാധാരണ പ്രിന്റിംഗ് B&W കോപ്പി ബട്ടൺ അമർത്തി തുടരാം.", true, L.On, L.Off, L.Off, L.Flash, L.FlashAlt),
            ("എല്ലാ ലൈറ്റുകളും മിന്നുന്നു", "പ്രിന്ററിനുള്ളിൽ പേപ്പറോ മറ്റോ കുടുങ്ങി. മുൻവശത്തെ കവർ തുറന്ന് നീക്കം ചെയ്യുക, പ്രിന്റർ ഓഫ് ചെയ്ത് വീണ്ടും ഓൺ ചെയ്യുക. വീണ്ടും വന്നാൽ സർവീസിൽ ബന്ധപ്പെടുക.", true, L.Flash, L.Flash, L.Flash, L.Flash, L.Flash),
            ("ഇങ്കും പേപ്പറും കത്തി നിൽക്കുന്നു", "പ്രിന്റർ ശരിയായി ഓഫ് ചെയ്തില്ല. B&W കോപ്പി ബട്ടൺ അമർത്തുക. എപ്പോഴും പ്രിന്ററിലെ പവർ ബട്ടൺ കൊണ്ട് മാത്രം ഓഫ് ചെയ്യുക (സ്വിച്ച് ഓഫ് ചെയ്യുന്നതിന് മുമ്പ്).", false, L.On, L.Off, L.Off, L.On, L.On),
            ("ഇങ്ക് ലൈറ്റ് മാത്രം കത്തി നിൽക്കുന്നു", "ആദ്യത്തെ ഇങ്ക് ചാർജിംഗ് പൂർത്തിയായിട്ടില്ല. പ്രിന്ററിനൊപ്പം വന്ന 'Start Here' ഷീറ്റ് നോക്കുക.", false, L.On, L.Off, L.Off, L.On, L.Off),
            ("Wi-Fi ലൈറ്റുകൾ രണ്ടും മിന്നുന്നു", "Wi-Fi പ്രശ്നം. നമ്മൾ USB കേബിൾ ഉപയോഗിക്കുന്നതിനാൽ പ്രിന്റിംഗിനെ ബാധിക്കില്ല. Wi-Fi ബട്ടൺ ഒരിക്കൽ അമർത്തിയാൽ മാറും.", false, L.On, L.Flash, L.Flash, L.Off, L.Off),
            ("ഇങ്ക്, പേപ്പർ, Wi-Fi എല്ലാം കത്തി നിൽക്കുന്നു", "ഫേംവെയർ അപ്ഡേറ്റിൽ പ്രശ്നം. സർവീസിൽ ബന്ധപ്പെടുക.", true, L.On, L.On, L.On, L.On, L.On),
        };

        public HelpView()
        {
            InitializeComponent();
            BuildLights();
            Ink.Changed += () => Ui.OnUi(ShowInk);
            ((FrameworkElement)BlackBar.Parent).SizeChanged += (s, e) => ApplyBars();
            ((FrameworkElement)ColorBar.Parent).SizeChanged += (s, e) => ApplyBars();
        }

        public void Refresh()
        {
            ShowInk();
            var phone = Settings.Get("help.phone");
            CallBtn.IsEnabled = !string.IsNullOrWhiteSpace(phone);
            CallText.Text = string.IsNullOrWhiteSpace(phone)
                ? "സഹായത്തിനുള്ള നമ്പർ ക്രമീകരണത്തിൽ ചേർക്കാം."
                : "ബട്ടൺ അമർത്തിയാൽ വാട്സാപ്പ് തുറക്കും. പ്രശ്നത്തിന്റെ ഫോട്ടോ അയയ്ക്കുക.";
        }

        // ---------------------------------------------------------------- internet

        public void ShowNet(NetStatus s)
        {
            if (s == null) return;
            NetTips.Children.Clear();
            switch (s.State)
            {
                case NetState.Online:
                    NetDot.Fill = Ui.Res("Good");
                    NetTitle.Text = "ഇന്റർനെറ്റ് ഉണ്ട്";
                    NetMsg.Text = string.IsNullOrEmpty(s.Ssid) ? "എല്ലാം ശരിയാണ്." : $"'{s.Ssid}' ഹോട്ട്‌സ്പോട്ടിൽ കണക്റ്റ് ആണ്.";
                    break;
                case NetState.NoInternet:
                    NetDot.Fill = Ui.Res("Warn");
                    NetTitle.Text = "ഇന്റർനെറ്റ് ഇല്ല";
                    NetMsg.Text = "ഫോണിന്റെ ഹോട്ട്‌സ്പോട്ടുമായി കണക്റ്റ് ആണ്, പക്ഷേ ഇന്റർനെറ്റ് കിട്ടുന്നില്ല.";
                    Tip("ഫോണിലെ ഡാറ്റ തീർന്നോ എന്ന് നോക്കുക. തീർന്നെങ്കിൽ റീചാർജ് ചെയ്യുക.");
                    Tip("ഫോണിൽ സിഗ്നൽ കുറവാണോ? ഫോൺ ജനലിനടുത്ത് വച്ചു നോക്കുക.");
                    Tip("ഫോണിൽ മൊബൈൽ ഡാറ്റ ഓൺ ആണോ എന്ന് നോക്കുക.");
                    break;
                case NetState.NoWifi:
                    NetDot.Fill = Ui.Res("Bad");
                    NetTitle.Text = "ഹോട്ട്‌സ്പോട്ട് ഇല്ല";
                    NetMsg.Text = "ലാപ്ടോപ്പ് ഫോണിന്റെ ഹോട്ട്‌സ്പോട്ടുമായി കണക്റ്റ് ആയിട്ടില്ല.";
                    Tip("ഫോണിൽ ഹോട്ട്‌സ്പോട്ട് ഓൺ ആണോ എന്ന് നോക്കുക.");
                    Tip("ഫോൺ കടയിൽ തന്നെ ഉണ്ടോ? ചാർജ് ഉണ്ടോ?");
                    Tip("എന്നിട്ട് 'വീണ്ടും കണക്റ്റ് ചെയ്യുക' അമർത്തുക.");
                    break;
                default:
                    NetDot.Fill = Brushes.Gray;
                    NetTitle.Text = "ഇന്റർനെറ്റ്";
                    NetMsg.Text = "നോക്കുന്നു…";
                    break;
            }
            DataText.Text = $"ഇന്ന് ലാപ്ടോപ്പ് ഉപയോഗിച്ച ഡാറ്റ: {Fmt.Bytes(s.BytesToday)}";
            ReconnectBtn.IsEnabled = !string.IsNullOrEmpty(Settings.Get("wifi.ssid"));
        }

        private void Tip(string text)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var dot = new TextBlock { Text = "•", FontSize = 18, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(Ui.Text(text, 17));
            NetTips.Children.Add(row);
        }

        private async void Reconnect_Click(object sender, RoutedEventArgs e)
        {
            ReconnectBtn.IsEnabled = false;
            NetMsg.Text = "കണക്റ്റ് ചെയ്യുന്നു…";
            var ok = await MainWindow.Current.Net.ReconnectAsync();
            if (!ok) NetMsg.Text = "കണക്റ്റ് ചെയ്യാൻ കഴിഞ്ഞില്ല. ഫോണിൽ ഹോട്ട്‌സ്പോട്ട് ഓൺ ആണോ എന്ന് നോക്കുക.";
            ReconnectBtn.IsEnabled = true;
        }

        private void Recheck_Click(object sender, RoutedEventArgs e)
        {
            NetMsg.Text = "നോക്കുന്നു…";
            MainWindow.Current.Net.CheckNow();
        }

        // ---------------------------------------------------------------- printer and ink

        public void ShowPrinter(PrinterState state, string msg)
        {
            PrinterDot.Fill = state switch
            {
                PrinterState.Ready => Ui.Res("Good"),
                PrinterState.Busy => Ui.Res("Accent"),
                PrinterState.NoPaper or PrinterState.Jam => Ui.Res("Warn"),
                _ => Ui.Res("Bad")
            };
            PrinterTitle.Text = state switch
            {
                PrinterState.Ready => "പ്രിന്റർ റെഡി",
                PrinterState.Busy => "പ്രിന്റ് ചെയ്യുന്നു",
                PrinterState.NoPaper => "പേപ്പർ ഇല്ല",
                PrinterState.Jam => "പേപ്പർ കുടുങ്ങി",
                PrinterState.Offline => "പ്രിന്റർ ഓഫ്‌ലൈൻ",
                PrinterState.NotFound => "പ്രിന്റർ കണ്ടെത്തിയില്ല",
                _ => "പ്രിന്ററിൽ പ്രശ്നം"
            };
            PrinterMsg.Text = state == PrinterState.Ready ? "എല്ലാം ശരിയാണ്." : msg;
            PrinterName.Text = $"ബ്ലാക്ക് ആൻഡ് വൈറ്റ്: {Printers.For(false) ?? "-"}   ·   കളർ: {Printers.For(true) ?? "-"}";
        }

        private double _black = 1, _color = 1;

        private void ShowInk()
        {
            _black = Ink.BlackLeft;
            _color = Ink.ColorLeft;
            ApplyBars();
            BlackPct.Text = $"{Math.Round(_black * 100)}%";
            ColorPct.Text = $"{Math.Round(_color * 100)}%";
            var warn = new System.Collections.Generic.List<string>();
            if (_black < 0.2) warn.Add("കറുപ്പ് ഇങ്ക് കുറയാറായി — ടാങ്ക് നോക്കുക.");
            if (_color < 0.2) warn.Add("കളർ ഇങ്ക് കുറയാറായി — ടാങ്കുകൾ നോക്കുക.");
            InkWarn.Visibility = warn.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            InkWarnText.Text = string.Join("\n", warn);
        }

        private void ApplyBars()
        {
            BlackBar.Width = Math.Max(0, ((FrameworkElement)BlackBar.Parent).ActualWidth * _black);
            ColorBar.Width = Math.Max(0, ((FrameworkElement)ColorBar.Parent).ActualWidth * _color);
        }

        private void RefillBlack_Click(object sender, RoutedEventArgs e)
        {
            if (Ui.Confirm("കറുപ്പ് ഇങ്ക് നിറച്ചോ?", "കറുപ്പ് ടാങ്ക് മുകളിലെ വര വരെ നിറച്ചെങ്കിൽ 'ശരി' അമർത്തുക. കണക്ക് 100% ആകും.")) Ink.Refilled(true);
        }

        private void RefillColor_Click(object sender, RoutedEventArgs e)
        {
            if (Ui.Confirm("കളർ ഇങ്ക് നിറച്ചോ?", "മൂന്ന് കളർ ടാങ്കുകളും നിറച്ചെങ്കിൽ 'ശരി' അമർത്തുക. കണക്ക് 100% ആകും.")) Ink.Refilled(false);
        }

        private void Call_Click(object sender, RoutedEventArgs e)
        {
            var digits = new string((Settings.Get("help.phone") ?? "").Where(char.IsDigit).ToArray());
            if (digits.Length == 10) digits = "91" + digits;
            if (digits.Length < 10) return;
            Ui.OpenFile("https://wa.me/" + digits + "?text=" + Uri.EscapeDataString(AppInfo.Name + ": കടയിൽ ഒരു പ്രശ്നം ഉണ്ട്."));
        }

        // ---------------------------------------------------------------- light pattern cards

        private void BuildLights()
        {
            foreach (var p in Patterns)
            {
                var card = new Border
                {
                    Width = 330, Margin = new Thickness(0, 0, 12, 12), Padding = new Thickness(14), CornerRadius = new CornerRadius(10),
                    BorderBrush = Ui.Res(p.callService ? "Bad" : "Line"), BorderThickness = new Thickness(1),
                    Background = Ui.Res(p.callService ? "BadSoft" : "CardBg")
                };
                var sp = new StackPanel();
                var panel = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)), Margin = new Thickness(0, 0, 0, 10) };
                panel.Children.Add(Light("പവർ", Color.FromRgb(0x6F, 0xD0, 0x6F), p.power));
                panel.Children.Add(Light("Wi-Fi", Color.FromRgb(0x6F, 0xD0, 0x6F), p.wifi));
                panel.Children.Add(Light("Direct", Color.FromRgb(0x6F, 0xD0, 0x6F), p.direct));
                panel.Children.Add(Light("ഇങ്ക് ▲", Color.FromRgb(0xFF, 0xA0, 0x3C), p.ink));
                panel.Children.Add(Light("പേപ്പർ", Color.FromRgb(0xFF, 0xA0, 0x3C), p.paper));
                sp.Children.Add(new Border { CornerRadius = new CornerRadius(6), Child = panel, ClipToBounds = true });
                sp.Children.Add(Ui.Text(p.title, 17, null, FontWeights.SemiBold));
                var m = Ui.Text(p.meaning, 15);
                m.Margin = new Thickness(0, 4, 0, 0);
                sp.Children.Add(m);
                if (p.callService)
                {
                    var s = Ui.Text("സർവീസ് വേണം", 14, Ui.Res("Bad"), FontWeights.SemiBold);
                    s.Margin = new Thickness(0, 6, 0, 0);
                    sp.Children.Add(s);
                }
                card.Child = sp;
                LightsPanel.Children.Add(card);
            }
        }

        private static FrameworkElement Light(string label, Color color, L state)
        {
            var sp = new StackPanel { Width = 60, Margin = new Thickness(2, 8, 2, 6) };
            var dot = new Ellipse
            {
                Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center,
                Fill = state == L.Off ? new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)) : new SolidColorBrush(color)
            };
            if (state == L.Flash || state == L.FlashAlt)
            {
                var anim = new DoubleAnimation(1, 0.1, TimeSpan.FromMilliseconds(450))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = state == L.FlashAlt ? TimeSpan.FromMilliseconds(450) : TimeSpan.Zero
                };
                dot.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            sp.Children.Add(dot);
            sp.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.NoWrap });
            return sp;
        }
    }
}

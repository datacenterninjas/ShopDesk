using System;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using D = System.Drawing;

namespace ShopDesk
{
    /// <summary>Small UI helpers: pictures, colours and simple Malayalam dialogs.</summary>
    public static class Ui
    {
        public static Brush Res(string key) => (Brush)Application.Current.Resources[key];
        public static FontFamily Font => (FontFamily)Application.Current.Resources["UiFont"];

        public static ImageSource ToImage(D.Bitmap b)
        {
            if (b == null) return null;
            using var ms = new MemoryStream();
            b.Save(ms, D.Imaging.ImageFormat.Bmp);
            ms.Position = 0;
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = ms;
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        public static void OnUi(Action a)
        {
            var d = Application.Current?.Dispatcher;
            if (d == null) return;
            if (d.CheckAccess()) a(); else d.BeginInvoke(a);
        }

        public static void Chime()
        {
            try
            {
                var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Notify System Generic.wav");
                if (File.Exists(wav)) new SoundPlayer(wav).Play();
                else SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        public static TextBlock Text(string s, double size = 17, Brush color = null, FontWeight? weight = null) => new TextBlock
        {
            Text = s,
            FontSize = size,
            Foreground = color ?? Res("Ink"),
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };

        public static Button Button(string label, bool primary = false)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)Application.Current.Resources[primary ? "PrimaryBtn" : "Btn"],
                Margin = new Thickness(0, 0, 10, 0),
                MinWidth = 120
            };
            if (primary) b.FontSize = 18;
            return b;
        }

        private static Window Dialog(string title, out StackPanel body, out StackPanel buttons)
        {
            var w = new Window
            {
                Title = title,
                Owner = Application.Current?.MainWindow is Window mw && mw.IsVisible ? mw : null,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                FontFamily = Font,
                Background = Res("CardBg"),
                ShowInTaskbar = false,
                MaxWidth = 720
            };
            if (w.Owner == null) w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new StackPanel { Margin = new Thickness(28, 24, 28, 24), MinWidth = 420 };
            root.Children.Add(Text(title, 22, null, FontWeights.SemiBold));
            body = new StackPanel { Margin = new Thickness(0, 12, 0, 20) };
            root.Children.Add(body);
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            root.Children.Add(buttons);
            w.Content = root;
            return w;
        }

        public static void Info(string title, string message)
        {
            var w = Dialog(title, out var body, out var buttons);
            body.Children.Add(Text(message, 18));
            var ok = Button("ശരി", true);
            ok.IsDefault = true;
            ok.Click += (s, e) => w.Close();
            buttons.Children.Add(ok);
            w.ShowDialog();
        }

        public static bool Confirm(string title, string message, string yes = "ശരി", string no = "വേണ്ട")
        {
            var w = Dialog(title, out var body, out var buttons);
            body.Children.Add(Text(message, 18));
            bool result = false;
            var n = Button(no);
            n.IsCancel = true;
            n.Click += (s, e) => w.Close();
            var y = Button(yes, true);
            y.IsDefault = true;
            y.Click += (s, e) => { result = true; w.Close(); };
            buttons.Children.Add(n);
            buttons.Children.Add(y);
            w.ShowDialog();
            return result;
        }

        /// <summary>Asks for one line of text. Returns null if cancelled.</summary>
        public static string Ask(string title, string message, string initial = "", bool secret = false, string hint = null, bool numeric = false)
        {
            var w = Dialog(title, out var body, out var buttons);
            if (!string.IsNullOrEmpty(message)) body.Children.Add(Text(message, 18));
            Control input;
            Func<string> read;
            if (secret)
            {
                var pb = new PasswordBox { FontSize = 22, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 12, 0, 0), MinWidth = 360 };
                input = pb;
                read = () => pb.Password;
            }
            else
            {
                var tb = new TextBox { Text = initial ?? "", FontSize = 22, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 12, 0, 0), MinWidth = 360 };
                if (numeric) tb.PreviewTextInput += (s, e) => e.Handled = !double.TryParse(e.Text, out _) && e.Text != ".";
                tb.SelectAll();
                input = tb;
                read = () => tb.Text;
            }
            body.Children.Add(input);
            if (!string.IsNullOrEmpty(hint)) { var h = Text(hint, 14, Res("Muted")); h.Margin = new Thickness(0, 8, 0, 0); body.Children.Add(h); }
            string result = null;
            var c = Button("റദ്ദാക്കുക");
            c.IsCancel = true;
            c.Click += (s, e) => w.Close();
            var ok = Button("ശരി", true);
            ok.IsDefault = true;
            ok.Click += (s, e) => { result = read(); w.Close(); };
            buttons.Children.Add(c);
            buttons.Children.Add(ok);
            w.Loaded += (s, e) => { input.Focus(); Keyboard.Focus(input); };
            w.ShowDialog();
            return result;
        }

        public static bool AskPin()
        {
            var pin = Ask("PIN നൽകുക", "ക്രമീകരണങ്ങൾ മാറ്റാൻ PIN വേണം. (Settings PIN)", secret: true);
            if (pin == null) return false;
            if (Core.Settings.CheckPin(pin.Trim())) return true;
            Info("PIN തെറ്റാണ്", "PIN ശരിയല്ല. വീണ്ടും ശ്രമിക്കുക.");
            return false;
        }

        /// <summary>Shows a list of steps with a big button. Returns true if the main button was pressed.</summary>
        public static bool Steps(string title, string[] steps, string go, string cancel = "റദ്ദാക്കുക")
        {
            var w = Dialog(title, out var body, out var buttons);
            int n = 1;
            foreach (var s in steps)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), MaxWidth = 620 };
                var num = new Border
                {
                    Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = Res("AccentSoft"),
                    Child = new TextBlock { Text = (n++).ToString(), FontSize = 18, FontWeight = FontWeights.SemiBold, Foreground = Res("Accent"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Top
                };
                DockPanel.SetDock(num, Dock.Left);
                row.Children.Add(num);
                row.Children.Add(Text(s, 19));
                body.Children.Add(row);
            }
            bool result = false;
            var c = Button(cancel);
            c.IsCancel = true;
            c.Click += (s, e) => w.Close();
            var ok = Button(go, true);
            ok.Click += (s, e) => { result = true; w.Close(); };
            buttons.Children.Add(c);
            buttons.Children.Add(ok);
            w.ShowDialog();
            return result;
        }

        public static void OpenFile(string path)
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
            catch (Exception ex) { Info("തുറക്കാൻ കഴിഞ്ഞില്ല", ex.Message); }
        }

        public static void ShowInFolder(string path)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); }
            catch { }
        }
    }
}

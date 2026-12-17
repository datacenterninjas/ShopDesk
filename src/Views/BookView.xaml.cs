using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ShopDesk.Core;

namespace ShopDesk.Views
{
    /// <summary>The day book: today, this week and this month, with every entry and the closing-time cash check.</summary>
    public partial class BookView : UserControl
    {
        private string _period = "day";
        private static readonly CultureInfo Ml = CultureInfo.GetCultureInfo("ml-IN");

        public BookView()
        {
            InitializeComponent();
            Book.Changed += () => Ui.OnUi(() => { if (IsVisible) Refresh(); });
        }

        public void Refresh()
        {
            var today = DateTime.Today;
            double tToday = Book.Total(today, today);
            double tYesterday = Book.Total(today.AddDays(-1), today.AddDays(-1));
            var ws = Book.WeekStart(today);
            double tWeek = Book.Total(ws, today);
            double tLastWeek = Book.Total(ws.AddDays(-7), ws.AddDays(-1));
            var ms = Book.MonthStart(today);
            double tMonth = Book.Total(ms, today);
            double tLastMonth = Book.Total(ms.AddMonths(-1), ms.AddDays(-1));

            TodayAmount.Text = Fmt.Money(tToday);
            TodayCompare.Text = $"ഇന്നലെ {Fmt.Money(tYesterday)}";
            WeekAmount.Text = Fmt.Money(tWeek);
            WeekCompare.Text = $"കഴിഞ്ഞ ആഴ്ച {Fmt.Money(tLastWeek)}  (തിങ്കൾ മുതൽ)";
            MonthAmount.Text = Fmt.Money(tMonth);
            MonthCompare.Text = $"കഴിഞ്ഞ മാസം {Fmt.Money(tLastMonth)}";

            foreach (var (card, p) in new[] { (TodayCard, "day"), (WeekCard, "week"), (MonthCard, "month") })
            {
                card.BorderBrush = Ui.Res(p == _period ? "Accent" : "LineStrong");
                card.BorderThickness = new Thickness(p == _period ? 2 : 1);
            }

            DrawChart();
            ShowBreakdown();
            ShowEntries();
            ShowQuickItems();
            ExpectedText.Text = Fmt.Money(tToday);
            var closing = Book.Closing(today);
            ClosingSaved.Text = closing == null ? "" : $"സേവ് ചെയ്തത്: പണം {Fmt.Money(closing.Value.cash)}, UPI {Fmt.Money(closing.Value.upi)} ({Db.ParseTime(closing.Value.ts):h:mm tt})";
            Closing_Changed(null, null);
        }

        private void Period_Click(object sender, RoutedEventArgs e)
        {
            _period = (string)((Button)sender).Tag;
            Refresh();
        }

        private void Chart_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) DrawChart(); }

        private void DrawChart()
        {
            var today = DateTime.Today;
            DateTime from = ChartMonth.IsChecked == true ? Book.MonthStart(today) : today.AddDays(-6);
            var data = Book.ByDay(from, today);
            int days = (int)(today - from).TotalDays + 1;
            double max = Math.Max(1, data.Values.DefaultIfEmpty(0).Max());

            ChartGrid.Children.Clear();
            ChartGrid.ColumnDefinitions.Clear();
            for (int i = 0; i < days; i++)
            {
                ChartGrid.ColumnDefinitions.Add(new ColumnDefinition());
                var d = from.AddDays(i);
                data.TryGetValue(Db.Day(d), out var amt);
                var col = new DockPanel { Margin = new Thickness(days > 10 ? 2 : 8, 0, days > 10 ? 2 : 8, 0) };
                var label = new TextBlock
                {
                    Text = days > 10 ? d.Day.ToString() : d.ToString("ddd d", Ml),
                    FontSize = days > 10 ? 11 : 13, Foreground = Ui.Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap
                };
                DockPanel.SetDock(label, Dock.Bottom);
                col.Children.Add(label);
                var bars = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
                if (days <= 10 || amt > 0)
                    bars.Children.Add(new TextBlock
                    {
                        Text = amt > 0 ? Fmt.Money(amt) : "", FontSize = days > 10 ? 10 : 13, HorizontalAlignment = HorizontalAlignment.Center,
                        TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(0, 0, 0, 2)
                    });
                bars.Children.Add(new Rectangle
                {
                    Height = Math.Max(2, 130 * amt / max), RadiusX = 3, RadiusY = 3,
                    Fill = d == today ? Ui.Res("Accent") : new SolidColorBrush(Color.FromRgb(0x9F, 0xE1, 0xCB))
                });
                col.Children.Add(bars);
                Grid.SetColumn(col, i);
                ChartGrid.Children.Add(col);
            }
        }

        private (DateTime from, string title) PeriodRange()
        {
            var today = DateTime.Today;
            return _period switch
            {
                "week" => (Book.WeekStart(today), "ഈ ആഴ്ച"),
                "month" => (Book.MonthStart(today), "ഈ മാസം"),
                _ => (today, "ഇന്ന്")
            };
        }

        private void ShowBreakdown()
        {
            var (from, title) = PeriodRange();
            BreakdownTitle.Text = $"{title} — തരം തിരിച്ച്";
            BreakdownPanel.Children.Clear();
            var rows = Book.ByKind(from, DateTime.Today);
            if (rows.Count == 0) { BreakdownPanel.Children.Add(Ui.Text("ഒന്നുമില്ല", 16, Ui.Res("Muted"))); return; }
            foreach (var (kind, amount, count) in rows)
            {
                var dp = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
                var amt = Ui.Text(Fmt.Money(amount), 18, null, FontWeights.SemiBold);
                DockPanel.SetDock(amt, Dock.Right);
                dp.Children.Add(amt);
                Book.KindNames.TryGetValue(kind, out var name);
                dp.Children.Add(Ui.Text($"{name ?? kind}  ({count})", 17));
                BreakdownPanel.Children.Add(dp);
            }
        }

        private void ShowEntries()
        {
            EntriesPanel.Children.Clear();
            var entries = Book.Entries(DateTime.Today);
            if (entries.Count == 0) { EntriesPanel.Children.Add(Ui.Text("ഇന്ന് ഇതുവരെ ജോലികൾ ഇല്ല.", 16, Ui.Res("Muted"))); return; }
            foreach (var e in entries)
            {
                var row = new Border { BorderBrush = Ui.Res("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 8, 0, 8) };
                var dp = new DockPanel();
                var right = new StackPanel { Orientation = Orientation.Horizontal };
                var amt = Ui.Text(Fmt.Money(e.Amount), 18, e.Voided ? Ui.Res("Muted") : null, FontWeights.SemiBold);
                amt.VerticalAlignment = VerticalAlignment.Center;
                if (e.Voided) amt.TextDecorations = TextDecorations.Strikethrough;
                right.Children.Add(amt);
                if (!e.Voided)
                {
                    var del = new Button { Content = "നീക്കം ചെയ്യുക", Style = (Style)Application.Current.Resources["LinkBtn"], Margin = new Thickness(10, 0, 0, 0), Foreground = Ui.Res("Bad") };
                    var id = e.Id;
                    var item = e.Item;
                    del.Click += (s, a) =>
                    {
                        var reason = Ui.Ask("നീക്കം ചെയ്യുക", $"'{item}' കണക്കിൽ നിന്ന് മാറ്റണോ? കാരണം എഴുതുക.", "തെറ്റായി ചേർത്തു");
                        if (reason == null) return;
                        Book.Void(id, string.IsNullOrWhiteSpace(reason) ? "കാരണം പറഞ്ഞില്ല" : reason.Trim());
                    };
                    right.Children.Add(del);
                }
                DockPanel.SetDock(right, Dock.Right);
                dp.Children.Add(right);

                var left = new StackPanel();
                Book.KindNames.TryGetValue(e.Kind, out var kname);
                var title = Ui.Text(e.Item, 16, e.Voided ? Ui.Res("Muted") : null);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.TextWrapping = TextWrapping.NoWrap;
                left.Children.Add(title);
                var detail = $"{e.Time:h:mm tt} · {kname ?? e.Kind}";
                if (e.Pages > 0 && e.Kind != "extra") detail += $" · {e.Pages} പേജ് × {e.Copies}";
                if (e.Color) detail += " · കളർ";
                if (!string.IsNullOrEmpty(e.OverrideReason)) detail += $" · സാധാരണ {Fmt.Money(e.ListAmount)} ({e.OverrideReason})";
                if (e.Voided) detail += $" · നീക്കം ചെയ്തു: {e.VoidReason}";
                left.Children.Add(Ui.Text(detail, 13, Ui.Res(e.Voided ? "Bad" : "Muted")));
                dp.Children.Add(left);
                row.Child = dp;
                EntriesPanel.Children.Add(row);
            }
        }

        private void ShowQuickItems()
        {
            QuickPanel.Children.Clear();
            foreach (var (name, price) in Pricing.QuickItems())
            {
                var b = new Button
                {
                    Style = (Style)Application.Current.Resources["Btn"],
                    Margin = new Thickness(0, 0, 8, 8),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            new TextBlock { Text = name, FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxWidth = 150 },
                            new TextBlock { Text = Fmt.Money(price), FontSize = 14, Foreground = Ui.Res("Muted") }
                        }
                    }
                };
                var n = name;
                var p = price;
                b.Click += (s, e) =>
                {
                    var qty = Ui.Ask(n, $"എത്ര എണ്ണം? (ഒന്നിന് {Fmt.Money(p)})", "1", numeric: true);
                    if (qty == null || !double.TryParse(qty.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var q) || q <= 0) return;
                    var total = Math.Round(p * q, 2);
                    Book.Add("extra", q == 1 ? n : $"{n} × {q:0.##}", total, total, q, p, copies: 1);
                };
                QuickPanel.Children.Add(b);
            }
        }

        private void Other_Click(object sender, RoutedEventArgs e)
        {
            var what = Ui.Ask("മറ്റ് ജോലി", "എന്ത് ജോലി? (ഉദാ: ബസ് ടിക്കറ്റ് ബുക്കിംഗ്)", "");
            if (string.IsNullOrWhiteSpace(what)) return;
            var amt = Ui.Ask("തുക", "എത്ര രൂപ?", "", numeric: true);
            var v = Fmt.ParseMoney(amt);
            if (double.IsNaN(v) || v <= 0) return;
            Book.Add("extra", what.Trim(), v, v, 1, v);
        }

        private void Closing_Changed(object sender, TextChangedEventArgs e)
        {
            var cash = Fmt.ParseMoney(CashBox.Text);
            var upi = Fmt.ParseMoney(UpiBox.Text);
            if (double.IsNaN(cash) && double.IsNaN(upi)) { DiffBox.Visibility = Visibility.Collapsed; return; }
            var got = (double.IsNaN(cash) ? 0 : cash) + (double.IsNaN(upi) ? 0 : upi);
            var expected = Book.Total(DateTime.Today, DateTime.Today);
            var diff = got - expected;
            DiffBox.Visibility = Visibility.Visible;
            if (Math.Abs(diff) < 0.5) { DiffBox.Background = Ui.Res("GoodSoft"); DiffText.Foreground = Ui.Res("Good"); DiffText.Text = $"കിട്ടിയത് {Fmt.Money(got)} — കണക്ക് ശരിയാണ് ✓"; }
            else if (diff < 0) { DiffBox.Background = Ui.Res("WarnSoft"); DiffText.Foreground = Ui.Res("Warn"); DiffText.Text = $"കിട്ടിയത് {Fmt.Money(got)} — {Fmt.Money(-diff)} കുറവ്"; }
            else { DiffBox.Background = Ui.Res("WarnSoft"); DiffText.Foreground = Ui.Res("Warn"); DiffText.Text = $"കിട്ടിയത് {Fmt.Money(got)} — {Fmt.Money(diff)} കൂടുതൽ (ചില ജോലികൾ ചേർക്കാൻ വിട്ടുപോയോ?)"; }
        }

        private void SaveClosing_Click(object sender, RoutedEventArgs e)
        {
            var cash = Fmt.ParseMoney(CashBox.Text);
            var upi = Fmt.ParseMoney(UpiBox.Text);
            if (double.IsNaN(cash) && double.IsNaN(upi)) { Ui.Info("തുക നൽകുക", "കയ്യിലുള്ള പണമോ UPI തുകയോ നൽകുക."); return; }
            Book.SaveClosing(DateTime.Today, Book.Total(DateTime.Today, DateTime.Today), double.IsNaN(cash) ? 0 : cash, double.IsNaN(upi) ? 0 : upi);
            CashBox.Text = UpiBox.Text = "";
            Refresh();
        }
    }
}

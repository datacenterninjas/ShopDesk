using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ShopDesk.Core;
using D = System.Drawing;

namespace ShopDesk.Views
{
    public partial class PrintView : UserControl
    {
        private static readonly Dictionary<long, string> Passwords = new Dictionary<long, string>();
        private static readonly Dictionary<long, ImageSource> Thumbs = new Dictionary<long, ImageSource>();
        private readonly SemaphoreSlim _thumbGate = new SemaphoreSlim(1, 1);

        private ObservableCollection<FileCard> _cards = new ObservableCollection<FileCard>();
        private FileItem _sel;
        private IDoc _doc;
        private int _pageCount;
        private int _copies = 1;
        private double? _override;
        private string _overrideReason;
        private Quote _quote;
        private int _loadToken;
        private long _loadedId = -1;
        private PrintSession _session;
        private bool _busy;
        private Point _dragStart;
        private bool _ready;

        public PrintView()
        {
            InitializeComponent();
            _ready = true;
            FileStore.Changed += () => Ui.OnUi(() => { if (IsVisible && !_busy) Refresh(); });
            IsVisibleChanged += (s, e) => { if (IsVisible) Refresh(); };
            ResetOptions();
        }

        // ---------------------------------------------------------------- list

        public void Refresh(long? selectId = null)
        {
            var keep = selectId ?? _sel?.Id;
            var items = TabToday.IsChecked == true ? FileStore.Today() : FileStore.Earlier();
            _cards = new ObservableCollection<FileCard>(items.Select(f =>
            {
                var c = new FileCard(f);
                if (Thumbs.TryGetValue(f.Id, out var t)) c.Thumb = t;
                return c;
            }));
            List.ItemsSource = _cards;
            EmptyText.Text = TabToday.IsChecked == true
                ? "ഇന്ന് ഫയലുകൾ ഒന്നും വന്നിട്ടില്ല.\n\nവാട്സാപ്പ് വെബിൽ ഫയൽ ഡൗൺലോഡ് ചെയ്താൽ ഇവിടെ കാണാം."
                : "പഴയ ഫയലുകൾ ഇല്ല.";
            EmptyText.Visibility = _cards.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var target = _cards.FirstOrDefault(c => c.F.Id == keep) ?? (_sel == null ? _cards.FirstOrDefault() : null);
            if (target != null) List.SelectedItem = target;
            else if (_sel != null && _cards.All(c => c.F.Id != _sel.Id)) ClearPreview();
            _ = LoadThumbsAsync(_cards.ToList());
        }

        private async Task LoadThumbsAsync(List<FileCard> cards)
        {
            foreach (var c in cards)
            {
                if (c.Thumb != null || c.F.IsOffice || !File.Exists(c.F.Path)) continue;
                await _thumbGate.WaitAsync();
                try
                {
                    Passwords.TryGetValue(c.F.Id, out var pw);
                    using var doc = await DocLoader.OpenAsync(c.F.Path, pw);
                    using var bmp = await doc.RenderAsync(0, 108, 140);
                    c.Thumb = Ui.ToImage(bmp);
                    Thumbs[c.F.Id] = c.Thumb;
                    if (c.F.Pages != doc.PageCount) { FileStore.SetPages(c.F.Id, doc.PageCount); c.F.Pages = doc.PageCount; }
                }
                catch { /* locked or password-protected: keep the icon */ }
                finally { _thumbGate.Release(); }
            }
        }

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            ClearPreview();
            Refresh();
        }

        private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (List.SelectedItem is not FileCard card) return;
            if (card.F.Id == _loadedId) { _sel = card.F; return; } // same file after a list refresh: keep the preview
            _sel = card.F;
            _ = LoadPreviewAsync(card.F);
        }

        // Drag a file from the list straight into WhatsApp Web or an upload page.
        private void List_MouseDown(object sender, MouseButtonEventArgs e) => _dragStart = e.GetPosition(null);

        private void List_MouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(null);
            if (Math.Abs(p.X - _dragStart.X) < 12 && Math.Abs(p.Y - _dragStart.Y) < 12) return;
            var item = ItemsControl.ContainerFromElement(List, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (item?.DataContext is FileCard c && File.Exists(c.F.Path))
            {
                var data = new DataObject(DataFormats.FileDrop, new[] { c.F.Path });
                DragDrop.DoDragDrop(item, data, DragDropEffects.Copy);
            }
        }

        // ---------------------------------------------------------------- preview

        private void ClearPreview()
        {
            _loadToken++;
            _loadedId = -1;
            _doc?.Dispose();
            _doc = null;
            _sel = null;
            PagesPanel.Children.Clear();
            DocTitle.Text = "ഒരു ഫയൽ തിരഞ്ഞെടുക്കുക";
            DocMeta.Text = "";
            ShowMsg("ഇടതുവശത്തെ ലിസ്റ്റിൽ നിന്ന് ഒരു ഫയൽ തിരഞ്ഞെടുക്കുക.");
            OpenBtn.IsEnabled = FolderBtn.IsEnabled = UploadBtn.IsEnabled = PrintBtn.IsEnabled = false;
            MarkBtn.Visibility = Visibility.Collapsed;
        }

        private void ShowMsg(string text, bool password = false)
        {
            PreviewMsg.Visibility = Visibility.Visible;
            PreviewMsgText.Text = text;
            PasswordBtn.Visibility = password ? Visibility.Visible : Visibility.Collapsed;
        }

        private void HideMsg() => PreviewMsg.Visibility = Visibility.Collapsed;

        private void ResetOptions()
        {
            _copies = 1;
            CopiesText.Text = "1";
            Bw.IsChecked = true;
            AllPages.IsChecked = true;
            OneSide.IsChecked = true;
            SizeFull.IsChecked = true;
            PageRange.Text = "";
            _override = null;
            _overrideReason = null;
            StatusBox.Visibility = Visibility.Collapsed;
        }

        private async Task LoadPreviewAsync(FileItem f)
        {
            var token = ++_loadToken;
            _loadedId = f.Id;
            _doc?.Dispose();
            _doc = null;
            _pageCount = 0;
            PagesPanel.Children.Clear();
            ResetOptions();
            DocTitle.Text = f.Name;
            DocMeta.Text = $"{(f.Source == "scan" ? "സ്കാൻ" : f.Source == "upload" ? "അപ്‌ലോഡ് കോപ്പി" : "ഡൗൺലോഡ്")} · {Fmt.Ago(f.Added)} · {Fmt.Bytes(f.Size)}";
            PrintBtn.IsEnabled = false;
            MarkBtn.Visibility = Visibility.Collapsed;
            bool exists = File.Exists(f.Path);
            OpenBtn.IsEnabled = FolderBtn.IsEnabled = exists;
            UploadBtn.IsEnabled = false;
            SizeBox.Visibility = f.IsImage ? Visibility.Visible : Visibility.Collapsed;
            PagesBox.Visibility = SidesBox.Visibility = Visibility.Collapsed;
            UpdatePrice();

            if (!exists) { ShowMsg("ഈ ഫയൽ ഇപ്പോൾ ലഭ്യമല്ല. (മാറ്റുകയോ ഡിലീറ്റ് ചെയ്യുകയോ ചെയ്തിരിക്കാം)"); return; }
            ShowMsg(f.IsOffice ? "Word/Excel ഫയൽ PDF ആക്കുന്നു… കുറച്ച് സെക്കൻഡ് എടുക്കും." : "തുറക്കുന്നു…");

            try
            {
                Passwords.TryGetValue(f.Id, out var pw);
                var doc = await DocLoader.OpenAsync(f.Path, pw);
                if (token != _loadToken) { doc.Dispose(); return; }
                _doc = doc;
                _pageCount = doc.PageCount;
                if (f.Pages != _pageCount) { FileStore.SetPages(f.Id, _pageCount); f.Pages = _pageCount; }
                DocMeta.Text += $" · {_pageCount} പേജ്";
                HideMsg();
                PrintBtn.IsEnabled = true;
                UploadBtn.IsEnabled = true;
                PagesBox.Visibility = SidesBox.Visibility = _pageCount >= 2 && !f.IsImage ? Visibility.Visible : Visibility.Collapsed;
                if (f.IsImage) FillSecondImages(f);
                UpdatePrice();

                int show = Math.Min(_pageCount, 40);
                for (int i = 0; i < show; i++)
                {
                    using var bmp = await doc.RenderAsync(i, 900, 1270);
                    if (token != _loadToken) return;
                    var img = new Image { Source = Ui.ToImage(bmp), Stretch = Stretch.Uniform, MaxWidth = 760 };
                    var frame = new Border
                    {
                        Background = Brushes.White, BorderBrush = Ui.Res("LineStrong"), BorderThickness = new Thickness(1),
                        Child = img, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center
                    };
                    PagesPanel.Children.Add(frame);
                    if (_pageCount > 1)
                        PagesPanel.Children.Add(new TextBlock { Text = $"പേജ് {i + 1}", FontSize = 13, Foreground = Ui.Res("Muted"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) });
                }
                if (_pageCount > show)
                    PagesPanel.Children.Add(Ui.Text($"+ {_pageCount - show} പേജുകൾ കൂടി ഉണ്ട് (പ്രിന്റിൽ ഉൾപ്പെടും)", 15, Ui.Res("Muted")));
            }
            catch (PasswordNeededException pe)
            {
                if (token != _loadToken) return;
                ShowMsg(pe.WrongPassword ? "പാസ്‌വേഡ് തെറ്റാണ്. വീണ്ടും ശ്രമിക്കുക." : "ഈ PDF-ന് പാസ്‌വേഡ് ഉണ്ട്.", password: true);
                if (!pe.WrongPassword) Password_Click(null, null);
            }
            catch (CannotPreviewException ce)
            {
                if (token != _loadToken) return;
                ShowMsg(ce.Message);
                MarkBtn.Visibility = Visibility.Visible;
            }
            catch (Exception ex)
            {
                if (token != _loadToken) return;
                Log.Error("Preview " + f.Path, ex);
                ShowMsg("ഫയൽ തുറക്കാൻ കഴിഞ്ഞില്ല. 'ഫയൽ തുറക്കുക' ഉപയോഗിച്ച് നോക്കുക.\n\n" + ex.Message);
                MarkBtn.Visibility = Visibility.Visible;
            }
        }

        private class SecondOpt
        {
            public FileItem F;
            public string Label;
            public override string ToString() => Label;
        }

        private void FillSecondImages(FileItem f)
        {
            var list = new List<SecondOpt> { new SecondOpt { Label = "ഇല്ല" } };
            foreach (var c in _cards.Where(c => c.F.Id != f.Id && c.F.IsImage && File.Exists(c.F.Path)))
                list.Add(new SecondOpt { F = c.F, Label = $"{c.F.Name}  ({Fmt.Ago(c.F.Added)})" });
            SecondImage.ItemsSource = list;
            SecondImage.SelectedIndex = 0;
        }

        private FileItem SecondFile => (SecondImage.SelectedItem as SecondOpt)?.F;

        private void Password_Click(object sender, RoutedEventArgs e)
        {
            if (_sel == null) return;
            var pw = Ui.Ask("പാസ്‌വേഡ്", "ഈ PDF തുറക്കാൻ പാസ്‌വേഡ് വേണം.", secret: true,
                hint: "e-Aadhaar: പേരിന്റെ ആദ്യ 4 അക്ഷരം ഇംഗ്ലീഷ് വലിയക്ഷരത്തിൽ + ജനിച്ച വർഷം. ഉദാ: RAJE1975");
            if (string.IsNullOrEmpty(pw)) return;
            Passwords[_sel.Id] = pw;
            _ = LoadPreviewAsync(_sel);
        }

        private void Open_Click(object sender, RoutedEventArgs e) { if (_sel != null) Ui.OpenFile(_sel.Path); }
        private void Folder_Click(object sender, RoutedEventArgs e) { if (_sel != null) Ui.ShowInFolder(_sel.Path); }

        private async void Upload_Click(object sender, RoutedEventArgs e)
        {
            if (_sel == null || _doc == null) return;
            var f = _sel;
            Passwords.TryGetValue(f.Id, out var pw);
            var id = await UploadTool.MakeAsync(f.Name, async () =>
            {
                using var doc = await DocLoader.OpenAsync(f.Path, pw);
                var pages = new List<(D.Bitmap, double)>();
                for (int i = 0; i < Math.Min(doc.PageCount, 20); i++)
                    pages.Add((await doc.RenderAsync(i, 2000, 2000), 200));
                return pages;
            });
            if (id != null) Refresh(selectId: id);
        }

        // ---------------------------------------------------------------- options and price

        private void Minus_Click(object sender, RoutedEventArgs e) { if (_copies > 1) { _copies--; OptionsChanged(); } }
        private void Plus_Click(object sender, RoutedEventArgs e) { if (_copies < 99) { _copies++; OptionsChanged(); } }

        private void Option_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready) return;
            var some = SomePages.IsChecked == true;
            PageRange.Visibility = RangeHint.Visibility = some ? Visibility.Visible : Visibility.Collapsed;
            if (some && string.IsNullOrWhiteSpace(PageRange.Text)) PageRange.Text = _pageCount > 1 ? $"1-{_pageCount}" : "1";
            OptionsChanged();
        }

        private void Second_Changed(object sender, SelectionChangedEventArgs e) { if (_ready) OptionsChanged(); }
        private void Range_Changed(object sender, TextChangedEventArgs e) { if (_ready) OptionsChanged(); }

        private void OptionsChanged()
        {
            CopiesText.Text = _copies.ToString();
            _override = null;
            _overrideReason = null;
            UpdatePrice();
        }

        private List<int> SelectedPages()
        {
            if (_pageCount <= 0) return new List<int>();
            if (_sel != null && _sel.IsImage) return new List<int> { 0 };
            if (SomePages.IsChecked != true) return Enumerable.Range(0, _pageCount).ToList();
            return Layout.ParseRange(PageRange.Text, _pageCount);
        }

        private bool TwoSided => TwoSides.IsChecked == true && SidesBox.Visibility == Visibility.Visible;

        private void UpdatePrice()
        {
            var pages = SelectedPages();
            bool bad = pages == null;
            RangeHint.Foreground = Ui.Res(bad ? "Bad" : "Muted");
            RangeHint.Text = bad ? $"പേജ് നമ്പർ ശരിയല്ല (1 മുതൽ {_pageCount} വരെ). ഉദാ: 1-3, 5" : "ഉദാഹരണം: 1-3, 5";
            int n = bad ? 0 : pages.Count;
            bool color = Col.IsChecked == true;
            _quote = Pricing.For("print", color, n, _copies, TwoSided && n >= 2);
            PriceText.Text = Fmt.Money(_override ?? _quote.Amount);
            PriceCalc.Text = _override != null
                ? $"സാധാരണ തുക {Fmt.Money(_quote.Amount)} · മാറ്റിയത്: {_overrideReason}"
                : $"{n} പേജ് × {_copies} കോപ്പി × {Fmt.Money(_quote.Rate)}" + (TwoSided && Settings.Get("duplex.billing") == "sheet" ? " (ഷീറ്റ് കണക്കിൽ)" : "");
            if (_doc != null && !_busy) PrintBtn.IsEnabled = !bad && n > 0;
        }

        private void ChangePrice_Click(object sender, RoutedEventArgs e)
        {
            var t = Ui.Ask("തുക മാറ്റുക", "ഈ ജോലിക്ക് വാങ്ങുന്ന തുക (₹)", (_override ?? _quote?.Amount ?? 0).ToString("0.##"), numeric: true);
            if (t == null) return;
            var v = Fmt.ParseMoney(t);
            if (double.IsNaN(v) || v < 0) { Ui.Info("തുക ശരിയല്ല", "ഒരു സംഖ്യ നൽകുക."); return; }
            if (_quote != null && Math.Abs(v - _quote.Amount) < 0.001) { _override = null; UpdatePrice(); return; }
            var reason = Ui.Ask("കാരണം", "എന്തുകൊണ്ടാണ് തുക മാറ്റുന്നത്?", "ഡിസ്കൗണ്ട്");
            if (reason == null) return;
            _override = v;
            _overrideReason = string.IsNullOrWhiteSpace(reason) ? "കാരണം പറഞ്ഞില്ല" : reason.Trim();
            UpdatePrice();
        }

        // ---------------------------------------------------------------- printing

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
            PrintBtn.IsEnabled = !busy && _doc != null;
            CancelBtn.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            List.IsEnabled = !busy;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (_session != null && Ui.Confirm("റദ്ദാക്കണോ?", "ഈ പ്രിന്റ് റദ്ദാക്കണോ?", "റദ്ദാക്കുക", "വേണ്ട")) _session.Cancel();
        }

        private async Task<PrintOutcome> Send(bool color, string title, IList<PageSpec> pages)
        {
            _session = new PrintSession(color, title);
            _session.Problem += p => Ui.OnUi(() => SetStatus(p ?? "പ്രിന്റ് ചെയ്യുന്നു…", p == null ? "Accent" : "Warn"));
            try { return await _session.RunAsync(pages); }
            finally { _session = null; }
        }

        private async void Print_Click(object sender, RoutedEventArgs e)
        {
            if (_sel == null || _doc == null || _busy) return;
            var f = _sel;
            var pages = SelectedPages();
            if (pages == null || pages.Count == 0) return;
            bool color = Col.IsChecked == true;
            int copies = _copies;
            bool duplex = TwoSided && pages.Count >= 2;
            var amount = _override;
            var reason = _overrideReason;
            var quote = _quote;

            SetBusy(true);
            SetStatus("പ്രിന്റ് ചെയ്യുന്നു…", "Accent");
            int pagesDone = 0;
            string error = null;
            try
            {
                Passwords.TryGetValue(f.Id, out var pw);
                using var doc = await DocLoader.OpenAsync(f.Path, pw);
                using var cache = new PageCache(doc);

                if (f.IsImage)
                {
                    var specs = new List<PageSpec>();
                    var sizeA = await Task.Run(() => { using var b = cache.Page(0); return b.Size; });
                    PageCache cache2 = null;
                    IDoc doc2 = null;
                    D.Size sizeB = default;
                    try
                    {
                        if (SecondFile != null)
                        {
                            doc2 = await DocLoader.OpenAsync(SecondFile.Path);
                            cache2 = new PageCache(doc2);
                            sizeB = await Task.Run(() => { using var b = cache2.Page(0); return b.Size; });
                        }
                        for (int c = 0; c < copies; c++) specs.Add(ImagePage(cache, sizeA, cache2, sizeB));
                        var r = await Send(color, f.Name, specs);
                        if (r.Ok) pagesDone = copies; else error = r.Message;
                    }
                    finally { cache2?.Dispose(); doc2?.Dispose(); }
                }
                else if (!duplex)
                {
                    var specs = new List<PageSpec>();
                    for (int c = 0; c < copies; c++)
                        foreach (var p in pages) { var page = p; specs.Add(new FitPage { Get = () => cache.Page(page) }); }
                    var r = await Send(color, f.Name, specs);
                    if (r.Ok) pagesDone = pages.Count * copies; else error = r.Message;
                }
                else
                {
                    var fronts = pages.Where((p, i) => i % 2 == 0).ToList();
                    var backs = pages.Where((p, i) => i % 2 == 1).ToList();
                    if (Settings.GetBool("duplex.reverse")) backs.Reverse();
                    bool odd = pages.Count % 2 == 1;
                    for (int c = 0; c < copies && error == null; c++)
                    {
                        string label = copies > 1 ? $" (കോപ്പി {c + 1}/{copies})" : "";
                        SetStatus("മുൻവശം പ്രിന്റ് ചെയ്യുന്നു…" + label, "Accent");
                        var r1 = await Send(color, f.Name + " front", fronts.Select(p => (PageSpec)new FitPage { Get = () => cache.Page(p) }).ToList());
                        if (!r1.Ok) { error = r1.Message; break; }
                        pagesDone += fronts.Count;
                        var steps = new List<string>
                        {
                            "മുൻവശം പ്രിന്റ് ആയി. പ്രിന്റ് ആയ പേപ്പറുകൾ ക്രമം മാറ്റാതെ മുന്നിലെ ട്രേയിൽ നിന്ന് എടുക്കുക. മഷി ഉണങ്ങാൻ കുറച്ച് നിമിഷം കാത്തിരിക്കുക."
                        };
                        if (odd) steps.Add("പേജുകൾ ഒറ്റ എണ്ണം ആയതിനാൽ ഏറ്റവും മുകളിലെ ഒരു ഷീറ്റ് മാറ്റി വയ്ക്കുക. അതിന് പിൻവശം ഇല്ല.");
                        steps.Add("പേപ്പർ കെട്ട് മുഴുവനായി, പുസ്തകത്തിന്റെ പേജ് മറിക്കുന്നതുപോലെ, ഇടത്തുനിന്ന് വലത്തോട്ട് മറിക്കുക. പ്രിന്റ് ചെയ്ത വശം ഇപ്പോൾ താഴേക്ക്.");
                        steps.Add("നേരത്തെ പ്രിന്ററിലേക്ക് ആദ്യം കയറിയ അറ്റം തന്നെ താഴേക്ക് വരുന്ന രീതിയിൽ, കെട്ട് പ്രിന്ററിന്റെ പിന്നിലെ ട്രേയിൽ വയ്ക്കുക.");
                        if (!Ui.Steps("പിൻവശം പ്രിന്റ് ചെയ്യാൻ" + label, steps.ToArray(), "പിൻവശം പ്രിന്റ് ചെയ്യുക", "നിർത്തുക"))
                        {
                            error = "പിൻവശം പ്രിന്റ് ചെയ്തില്ല.";
                            break;
                        }
                        SetStatus("പിൻവശം പ്രിന്റ് ചെയ്യുന്നു…" + label, "Accent");
                        var r2 = await Send(color, f.Name + " back", backs.Select(p => (PageSpec)new FitPage { Get = () => cache.Page(p) }).ToList());
                        if (!r2.Ok) { error = r2.Message; break; }
                        pagesDone += backs.Count;
                    }
                }
            }
            catch (PasswordNeededException) { error = "പാസ്‌വേഡ് വേണം."; }
            catch (Exception ex)
            {
                Log.Error("Print " + f.Path, ex);
                error = "പ്രിന്റ് ചെയ്യാൻ കഴിഞ്ഞില്ല: " + ex.Message;
            }
            finally { SetBusy(false); }

            if (pagesDone > 0)
            {
                int perCopy = f.IsImage ? 1 : pages.Count;
                bool complete = error == null;
                double charge;
                double listAmount;
                if (complete) { listAmount = quote.Amount; charge = amount ?? quote.Amount; }
                else
                {
                    var partial = f.IsImage
                        ? Pricing.For("print", color, 1, pagesDone, false)
                        : Pricing.For("print", color, pagesDone, 1, false);
                    listAmount = partial.Amount;
                    charge = partial.Amount;
                }
                var units = complete ? quote.Units : pagesDone;
                Book.Add("print", f.Name, charge, listAmount, units, quote.Rate, color,
                    perCopy, complete ? copies : 1, f.Id, complete ? reason : "പകുതി മാത്രം പ്രിന്റ് ചെയ്തു");
                FileStore.MarkPrinted(f.Id);
                f.Status = "printed";
                f.PrintCount++;
                Refresh(selectId: f.Id);
            }

            if (error == null) SetStatus($"പ്രിന്റ് ചെയ്തു ✓  {Fmt.Money(amount ?? quote.Amount)}", "Good");
            else SetStatus(error, pagesDone > 0 ? "Warn" : "Bad");
        }

        /// <summary>A photo laid out on A4: full page, half page or card size, optionally with a second photo below.</summary>
        private PageSpec ImagePage(PageCache a, D.Size sizeA, PageCache b, D.Size sizeB)
        {
            if (b == null && SizeFull.IsChecked == true) return new FitPage { Get = () => a.Page(0) };
            var page = new PlacedPage();
            const float margin = 12f;
            if (SizeCard.IsChecked == true)
            {
                var r1 = Layout.Card(sizeA, 20);
                page.Items.Add((() => a.Page(0), r1));
                if (b != null) page.Items.Add((() => b.Page(0), Layout.Card(sizeB, r1.Bottom + 15)));
            }
            else
            {
                var half = (Layout.A4H - margin * 3) / 2;
                page.Items.Add((() => a.Page(0), Layout.Fit(sizeA, new D.RectangleF(margin, margin, Layout.A4W - 2 * margin, half))));
                if (b != null)
                    page.Items.Add((() => b.Page(0), Layout.Fit(sizeB, new D.RectangleF(margin, margin * 2 + half, Layout.A4W - 2 * margin, half))));
            }
            return page;
        }

        /// <summary>For files that can't be shown here: record a print made from another program.</summary>
        private void Mark_Click(object sender, RoutedEventArgs e)
        {
            if (_sel == null) return;
            var t = Ui.Ask("എത്ര പേജ്?", "പ്രിന്റ് ചെയ്ത ആകെ പേജുകൾ (എല്ലാ കോപ്പിയും ചേർത്ത്)", "1", numeric: true);
            if (t == null || !int.TryParse(t.Trim(), out var n) || n <= 0) return;
            bool color = Col.IsChecked == true;
            var q = Pricing.For("print", color, n, 1, false);
            if (!Ui.Confirm("രേഖപ്പെടുത്തണോ?", $"{_sel.Name}\n{n} പേജ് {(color ? "കളർ" : "ബ്ലാക്ക് ആൻഡ് വൈറ്റ്")} = {Fmt.Money(q.Amount)}")) return;
            Book.Add("print", _sel.Name, q.Amount, q.Amount, q.Units, q.Rate, color, n, 1, _sel.Id);
            FileStore.MarkPrinted(_sel.Id);
            SetStatus($"രേഖപ്പെടുത്തി ✓  {Fmt.Money(q.Amount)}", "Good");
            Refresh(selectId: _sel.Id);
        }
    }
}

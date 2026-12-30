using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Velopack;
using Velopack.Sources;

namespace KeroTrade;

public sealed record Chip(string Text, Brush Brush);
public sealed record CandidateView(string Id, string Slot, string Name, Brush NameBrush, string Sub, string Verdict, Brush VerdictBrush, string Score, List<Chip> Chips, List<string> Alerts);

public sealed record SaleRow(string Id, string Name, Brush NameBrush, string State, string Action, double Opacity);

static class Palette
{
    static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    public static readonly Brush Fire = B("#FF8F66"), Cold = B("#82CAFF"), Light = B("#FFE272"), Chaos = B("#DC9BFF");
    public static readonly Brush Up = B("#1C6B56"), Down = B("#8A2B38"), Good = B("#74DCC0"), Bad = B("#FF9D9D"), Rare = B("#F0DC5A"), UniqueItem = B("#F08B45"), Track = B("#26FFFFFF");
    public static Brush Rarity(Item i) => i.Unique ? UniqueItem : Rare;
    public static Brush Element(string e) => e switch { "fire" => Fire, "cold" => Cold, "light" => Light, _ => Chaos };
}

public partial class MainWindow : Window
{
    readonly Store store;
    readonly bool test;
    readonly Dictionary<string, TextBox> find = [], sheet = [];
    string selected = "", lastRead = "", latest = "", selling = "", pricing = "";
    Action? undo;
    static readonly string[] Currencies = ["崇高石", "混沌石", "神聖石"];
    bool ready, setup;
    static readonly string[] Worn = ["helmet", "chest", "gloves", "boots", "belt", "amulet", "ring1", "ring2", "w1"];
    nint hwnd;
    UpdateManager? updater;
    UpdateInfo? update;

    static readonly (string Key, string Label)[] FindFields =
        [("life", "生命"), ("ms", "跑速 %"), ("fire", "火抗 %"), ("cold", "冰抗 %"), ("light", "電抗 %"), ("ele", "三抗總和"), ("spirit", "精魂"), ("as", "攻速 %"), ("pdps", "物理 DPS"), ("melee", "近戰等級"), ("lvl", "等級上限"), ("max", "預算（崇高石）")];
    static readonly (string Key, string Label)[] SheetFields =
        [("lvl", "等級"), ("life", "生命"), ("fire", "火抗"), ("cold", "冰抗"), ("light", "電抗"), ("chaos", "混沌抗"), ("str", "力量"), ("dex", "敏捷"), ("int", "智慧"), ("spirit", "精魂")];
    static readonly (string Label, double Penalty)[] Acts =
        [("第 1 章（不扣）", 0), ("第 2 章（-10%）", 10), ("第 3 章（-20%）", 20), ("第 4 章（-30%）", 30), ("第 5 章（-40%）", 40), ("第 6 章（-50%）", 50), ("地圖（-60%）", 60)];
    static readonly string[] FindSlots = ["gloves", "boots", "ring1", "ring2", "belt", "amulet", "helmet", "chest", "w1", "w2o"];

    public MainWindow(Store store, bool test = false)
    {
        this.store = store;
        this.test = test;
        InitializeComponent();

        foreach (var (k, l) in FindFields) Field(Find, find, k, l);
        foreach (var (k, l) in SheetFields) Field(Sheet, sheet, k, l);
        Act.ItemsSource = Acts.Select(a => a.Label).ToList();
        Act.SelectedIndex = Math.Max(0, Array.FindIndex(Acts, a => a.Penalty == store.Me["act"]));
        FindSlot.ItemsSource = FindSlots.Select(Core.SlotName).ToList();
        FindSlot.SelectedIndex = 0;
        League.Text = store.League;
        SellCurrency.ItemsSource = Currencies;
        RestoreBounds_();
        setup = store.Gear.Count == 0;
        ready = true;
        Refresh();
        FillFind();
        Say(setup ? "先登記身上的裝備，才能比較。" : "裝備已讀取，改動會自動存。");
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste, (_, _) => FromClipboard(ReadText(), Native.Source.Game, true)));
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.V || Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            e.Handled = true;
            FromClipboard(ReadText(), Native.Source.Game, true);
        };
    }

    static void Field(Panel parent, Dictionary<string, TextBox> map, string key, string label)
    {
        var box = map[key] = new TextBox { MinWidth = 0 };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        var p = new StackPanel { Margin = new(0, 0, 6, 8) };
        var t = new TextBlock { Text = label, FontSize = 13, Margin = new(0, 0, 0, 3), TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        p.Children.Add(t);
        p.Children.Add(box);
        parent.Children.Add(p);
    }

    void Say(string t) { Status.Text = t; undo = null; Undo.Visibility = Visibility.Collapsed; }

    void Commit(string? message = null)
    {
        try { store.Save(); if (message is not null) Say(message); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { Say("沒有存到：" + e.Message); }
        Refresh();
    }

    // ---------- 顯示 ----------

    void Refresh()
    {
        if (!ready) return;
        var o = Core.Total(store.Gear, store.Me);

        Resist.Children.Clear();
        foreach (var e in new[] { "fire", "cold", "light", "chaos" })
        {
            var v = Math.Min(o[e], 75);
            var gap = !store.Me.Calibrated ? "" : o[e] > 75 ? $"多 {Core.N(o[e] - 75)}" : o[e] == 75 ? "滿" : $"缺 {Core.N(75 - o[e])}";
            var top = new DockPanel();
            var g = Small(gap);
            DockPanel.SetDock(g, System.Windows.Controls.Dock.Right);
            top.Children.Add(g);
            top.Children.Add(Small(Core.Label(e)));
            Resist.Children.Add(new StackPanel
            {
                Margin = new(0, 0, 10, 0),
                Children =
                {
                    top,
                    new TextBlock { Text = store.Me.Calibrated ? Core.N(v) + "%" : "--", FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Palette.Element(e) },
                    new ProgressBar { Maximum = 75, Value = store.Me.Calibrated ? Math.Max(0, v) : 0, Height = 4, Foreground = Palette.Element(e), Margin = new(0, 3, 0, 0) },
                },
            });
        }
        Figures.Children.Clear();
        foreach (var k in new[] { "life", "str", "dex", "int", "spirit" })
            Figures.Children.Add(new StackPanel { Children = { Small(Core.Label(k)), new TextBlock { Text = store.Me.Calibrated ? Core.N(Math.Round(o[k])) : "--", FontWeight = FontWeights.SemiBold, FontSize = 15 } } });

        ShowQuest();
        ShowDoll();
        ShowSetup();

        var list = store.Candidates.Select(c => (c.Key, c.Value, J: Core.Judge(c.Value, store.Gear, store.Me))).OrderByDescending(x => x.Key == latest).ThenByDescending(x => x.J.Score).Select(x =>
        {
            var (id, i, j) = x;
            var known = store.Gear.ContainsKey(j.Slot);
            var (verdict, brush) = !known ? ("還不能比", Foreground) : j.Score > 80 ? ("值得換", Palette.Good) : j.Score > 20 ? ("稍微好一點", Palette.Good) : j.Score > -20 ? ("差不多", Foreground) : ("不要換", Palette.Bad);
            var chips = Core.Labels.Where(l => j.Diff[l.Key] != 0).Select(l =>
            {
                var d = j.Diff[l.Key];
                return new Chip($"{l.Value} {(d > 0 ? "+" : "")}{Core.N(d)}{(Core.Percent.Contains(l.Key) ? "%" : "")}", d > 0 ? Palette.Up : Palette.Down);
            }).ToList();
            return new CandidateView(id, j.Slot, i.Title, Palette.Rarity(i), $"{(id == latest ? "剛讀到，" : "")}換掉{Core.SlotName(j.Slot)}{(i.Price is null ? "" : "，" + i.Price)}", verdict, brush, !known ? "" : $"{(j.Score > 0 ? "+" : "")}{Math.Round(j.Score)} 分", chips, j.Alerts);
        }).ToList();
        Candidates.ItemsSource = list;
        NoCandidates.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearCandidates.Visibility = list.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        ShowSales();
    }

    void ShowSales()
    {
        if (!store.Sales.TryGetValue(selling, out var s) || s.Sold || s.Listed)
        {
            selling = store.Sales.FirstOrDefault(x => !x.Value.Sold && !x.Value.Listed).Key ?? "";
            store.Sales.TryGetValue(selling, out s);
        }
        static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        var waiting = store.Sales.Count(x => !x.Value.Sold && !x.Value.Listed);
        SellIntro.Text = s is null ? "停在這一頁，在遊戲裡指著要賣的裝備按 Ctrl+C，就會出現在這裡。" : waiting > 1 ? $"還有 {waiting} 件沒掛，先弄這一件。再按 Ctrl+C 可以繼續加。" : "先弄這一件。在遊戲裡再按 Ctrl+C，可以繼續加。";
        SellCard.Visibility = V(s is not null);
        if (s is not null)
        {
            var i = s.Item;
            var best = Core.Suggest(s.Seen);
            SellName.Text = i.Title;
            SellName.Foreground = Palette.Rarity(i);
            SellStats.Text = i.Summary;
            SellWeak.Visibility = V(!i.Unique && i.S["pdps"] == 0 && i.S["spirit"] == 0 && Core.Elements.Sum(e => i.S[e]) < 35 && i.S["life"] < 60);
            SellHint.Text = best is not null ? $"別人掛：{string.Join("、", s.Seen.Split(' '))} {s.Currency}。"
                : pricing == selling ? "在剛打開的交易所頁面按 Ctrl+A，再按 Ctrl+C。價格會自動出現在這裡。" + (Auto.IsChecked == true ? "" : "你關了自動讀取，複製完要按上面的「讀剪貼簿」。")
                : "會打開官方交易所，搜出跟這件差不多的，便宜的在前面。";
            SellSuggest.Text = best is { } p ? $"建議掛 {Core.N(p)} {s.Currency}" : "";
            SellSuggest.Visibility = V(best is not null);
            SellSuggest.Foreground = Palette.Good;
            if (!SellAsk.IsKeyboardFocused) SellAsk.Text = s.Ask;
            SellCurrency.SelectedItem = s.Currency;
            // 只有下一步要按的那顆是亮的
            SellSearch.SetResourceReference(StyleProperty, best is null && s.Ask == "" ? "AccentButtonStyle" : typeof(Button));
            SellListed.SetResourceReference(StyleProperty, best is null && s.Ask == "" ? typeof(Button) : "AccentButtonStyle");
            SellSearch.Content = best is null ? "查行情" : "重新查行情";
        }
        SaleList.ItemsSource = store.Sales.Where(x => x.Key != selling).OrderBy(x => x.Value.Sold).ThenBy(x => x.Value.Listed)
            .Select(x => new SaleRow(x.Key, x.Value.Item.Title, Palette.Rarity(x.Value.Item),
                x.Value.Sold ? $"賣掉了，{x.Value.Ask} {x.Value.Currency}" : x.Value.Listed ? $"掛著，{x.Value.Ask} {x.Value.Currency}" : "還沒掛",
                x.Value.Sold ? "移除" : x.Value.Listed ? "賣掉了" : "弄這件", x.Value.Sold ? .6 : 1)).ToList();
        ClearSales.Visibility = V(waiting > 1);
        var got = store.Sales.Values.Where(x => x.Sold && Core.Num(x.Ask) > 0).GroupBy(x => x.Currency).Select(g => $"{Core.N(g.Sum(x => Core.Num(x.Ask)))} {g.Key}").ToList();
        Earned.Text = got.Count > 0 ? "已回血：" + string.Join("、", got) : "";
    }

    static TextBlock Small(string t)
    {
        var x = new TextBlock { Text = t, FontSize = 12 };
        x.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return x;
    }

    string? MissingQuest()
    {
        if (store.Me.NoQuestHint || store.Gear.Count == 0) return null;
        return Core.Elements.FirstOrDefault(e => Core.Elements.All(x => x == e || store.Me[x] - store.Me[e] >= 10));
    }

    void ShowQuest()
    {
        var e = MissingQuest();
        Quest.Visibility = e is null ? Visibility.Collapsed : Visibility.Visible;
        if (e is null) return;
        var where = e switch { "fire" => "第 3 章「吉卡尼的機械迷城」打「遺忘的黑顎」，用掉火焰核心", "cold" => "第 1 章的頭目 Beira", _ => "第 2 章 The Spires of Deshar 的神壇" };
        QuestText.Text = $"{Core.Label(e)}可能漏了永久獎勵 +10%：{where}。";
        QuestYes.Content = $"我拿到了，{Core.Label(e)} +10%";
    }

    static readonly Dictionary<string, (int Row, int Col, int Span)> Place = new()
    {
        ["w1"] = (0, 0, 2), ["helmet"] = (0, 1, 1), ["w2m"] = (0, 2, 1), ["chest"] = (1, 1, 2), ["w2o"] = (1, 2, 1), ["ring1"] = (2, 0, 1),
        ["amulet"] = (2, 2, 1), ["gloves"] = (3, 0, 2), ["belt"] = (3, 1, 2), ["ring2"] = (3, 2, 1), ["boots"] = (4, 2, 1),
    };

    void ShowDoll()
    {
        Doll.Children.Clear();
        foreach (var (slot, name) in Core.Slots)
        {
            store.Gear.TryGetValue(slot, out var g);
            var p = new StackPanel { Children = { Small(name) } };
            var title = new TextBlock { Text = g is null ? "空" : g.Name != "" ? g.Name : g.Base, FontWeight = FontWeights.SemiBold, FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new(0, 1, 0, 2) };
            if (g is not null) title.Foreground = Palette.Rarity(g);
            p.Children.Add(title);
            if (g is not null)
            {
                var st = g.Stats.ToList();
                p.Children.Add(Small(string.Join("\n", st.Take(4)) + (st.Count > 4 ? "\n…" : "")));
            }
            var b = new Button
            {
                Content = p, Tag = slot, Margin = new(0, 0, 6, 6), Padding = new(8, 6, 6, 6), MinHeight = 78, MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
            };
            if (slot == selected) { b.BorderBrush = Palette.Good; b.BorderThickness = new(2); }
            b.Click += (_, _) => { selected = selected == slot ? "" : slot; ShowDoll(); };
            var (row, col, span) = Place[slot];
            Grid.SetRow(b, row); Grid.SetColumn(b, col); Grid.SetRowSpan(b, span);
            Doll.Children.Add(b);
        }
        Detail.Visibility = selected == "" ? Visibility.Collapsed : Visibility.Visible;
        if (selected == "") return;
        var item = store.Gear.GetValueOrDefault(selected);
        DetailName.Text = item?.Title ?? Core.SlotName(selected) + "還沒貼";
        DetailStats.Text = item?.Summary ?? "在遊戲裡指著這件按 Ctrl+C，就會填進來。";
        DetailSell.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---------- 讀進裝備 ----------

    static string ReadText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (ExternalException) { return ""; } // 剪貼簿正被別的程式占用
    }

    void ReadClipboard(object sender, RoutedEventArgs e) => FromClipboard(ReadText(), Native.Source.Game, true);

    /// <summary>依現在停在哪一頁、從哪裡複製的，決定這段文字要做什麼。</summary>
    public void FromClipboard(string text, Native.Source from, bool asked = false)
    {
        if (Core.LooksLikeItem(text))
        {
            var browser = from == Native.Source.Browser;
            if (browser && Tabs.SelectedIndex == 3 && pricing != "" && Core.Parse(text).Price is not null) { AddPrices(text, false); return; }
            // 從交易所複製的一定是想買的，不會是身上的
            Take(browser ? "c" : setup ? "g" : Tabs.SelectedIndex switch { 1 => "g", 3 => "s", _ => "c" }, text);
        }
        else if (Core.Prices(text) is not null && store.Sales.ContainsKey(pricing != "" ? pricing : selling)) AddPrices(text, true);
        else if (Store.IsBackup(text)) { if (setup) Import(text); else Say("剪貼簿裡是備份。要還原的話，到「裝備」頁按「從剪貼簿還原」。"); }
        else if (asked) Say("剪貼簿裡沒有裝備或價格。先指著裝備按 Ctrl+C。");
    }

    void AddPrices(string text, bool fresh)
    {
        var id = pricing != "" ? pricing : selling;
        if (Core.Prices(text) is not { } p || !store.Sales.TryGetValue(id, out var s)) return;
        var old = !fresh && s.Seen != "" && s.Currency == p.Currency ? s.Seen.Split(' ').Select(Core.Num) : [];
        s.Seen = string.Join(" ", old.Concat(p.Values).Order().Select(Core.N));
        s.Currency = p.Currency;
        s.Ask = Core.N(Core.Suggest(s.Seen) ?? 0);
        selling = id;
        if (fresh) pricing = "";
        Tabs.SelectedIndex = 3;
        Commit($"讀到 {p.Values.Count} 筆價格，建議掛 {s.Ask} {s.Currency}。");
    }

    public void Take(string mode, string text)
    {
        var all = Core.Split(text).Select(Core.Parse).ToList();
        var ok = all.Where(i => !i.Unknown).ToList();
        if (ok.Count == 0) { Say($"這種還不支援：{all.FirstOrDefault()?.Cls}。"); return; }
        var back = store.Snapshot();
        string added = "", same = "";
        foreach (var i in ok)
        {
            if (mode == "g")
            {
                var slot = i.Slot == "ring" ? RingSlot(i) : i.Slot;
                if (store.Gear.TryGetValue(slot, out var cur) && cur.Text == i.Text) { same = $"{i.Title} 已經登記過了。"; continue; }
                store.Gear[slot] = i;
                added = $"身上的{Core.SlotName(slot)}：{i.Title}。";
            }
            else if (mode == "s")
            {
                var dup = store.Sales.FirstOrDefault(x => !x.Value.Sold && x.Value.Item.Text == i.Text).Key;
                if (dup is not null) { same = $"{i.Title} 已經在清單裡了。"; if (!store.Sales[dup].Listed) selling = dup; continue; }
                store.Sales[selling = Store.NewId()] = new Sale { Item = i };
                added = $"要賣：{i.Title}。";
            }
            else
            {
                if (store.Gear.Values.Any(g => g.Text == i.Text)) { same = $"{i.Title} 就是你身上那件。"; continue; }
                var dup = store.Candidates.FirstOrDefault(x => x.Value.Text == i.Text).Key;
                latest = dup ?? Store.NewId();
                store.Candidates[latest] = i;
                if (dup is null) added = $"比較：{i.Title}。"; else same = $"{i.Title} 已經在比較裡，移到最上面了。";
            }
        }
        if (mode == "c") Tabs.SelectedIndex = 0;
        if (mode == "s") Tabs.SelectedIndex = 3;
        if (added == "") { Refresh(); Say(same); return; }
        Commit(ok.Count > 1 ? $"讀到 {ok.Count} 件。" : added);
        CanUndo(back);
        if (setup && mode == "g" && Worn.All(store.Gear.ContainsKey)) FinishSetup();
    }

    void CanUndo(Action back) { undo = back; Undo.Visibility = Visibility.Visible; }
    void UndoClick(object sender, RoutedEventArgs e) { undo?.Invoke(); Commit("已復原。"); }

    void ShowSetup()
    {
        SetupCard.Visibility = setup ? Visibility.Visible : Visibility.Collapsed;
        SetupAgain.Visibility = setup ? Visibility.Collapsed : Visibility.Visible;
        if (!setup) return;
        var left = Worn.Where(k => !store.Gear.ContainsKey(k)).Select(Core.SlotName).ToList();
        SetupBar.Value = Worn.Length - left.Count;
        SetupTitle.Text = $"先登記身上的裝備（{Worn.Length - left.Count} / {Worn.Length}）";
        SetupText.Text = "在遊戲裡打開背包，指著身上的裝備按 Ctrl+C，一件一件來，這裡會自動打勾。" + (left.Count > 0 ? $"還缺：{string.Join("、", left)}。" : "都有了。");
    }

    void SetupStart(object sender, RoutedEventArgs e) { setup = true; Refresh(); Say("現在讀進來的都算身上的，新的會蓋掉舊的。"); }

    void SetupDone(object sender, RoutedEventArgs e) => FinishSetup();

    void FinishSetup()
    {
        setup = false;
        Refresh();
        if (store.Me.Calibrated) { Say("登記好了，可以開始比較。"); return; }
        Tabs.SelectedIndex = 1;
        SheetBox.IsExpanded = true;
        Dispatcher.BeginInvoke(() => SheetBox.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background);
        Say("最後一步：在城鎮按 C，照角色面板把數字填進去，按「校正」。");
    }

    string RingSlot(Item i)
    {
        if (!setup) return Ring2.IsChecked == true ? "ring2" : "ring1";
        if (!store.Gear.TryGetValue("ring1", out var a) || a.Text == i.Text) return "ring1";
        if (!store.Gear.TryGetValue("ring2", out var b) || b.Text == i.Text) return "ring2";
        return Ring2.IsChecked == true ? "ring2" : "ring1";
    }

    static T Vm<T>(object sender) => (T)((FrameworkElement)sender).DataContext;

    void Equip(object sender, RoutedEventArgs e)
    {
        var c = Vm<CandidateView>(sender);
        if (!store.Candidates.Remove(c.Id, out var n)) return;
        var had = store.Gear.TryGetValue(c.Slot, out var old);
        if (had) store.Sales[Store.NewId()] = new Sale { Item = old! };
        store.Gear[c.Slot] = n;
        Commit($"{n.Title} 已裝上{(had ? "，舊的排進「賣」" : "")}。");
    }

    void ClearCandidatesClick(object sender, RoutedEventArgs e) { var b = store.Snapshot(); store.Candidates.Clear(); Commit("比較清空了。"); CanUndo(b); }
    void RemoveCandidate(object sender, RoutedEventArgs e) { store.Candidates.Remove(Vm<CandidateView>(sender).Id); Commit(); }

    // ---------- 裝備頁 ----------

    void SellGear(object sender, RoutedEventArgs e)
    {
        if (!store.Gear.TryGetValue(selected, out var i)) return;
        Take("s", i.Text);
    }

    void FindBetter(object sender, RoutedEventArgs e)
    {
        var n = Array.IndexOf(FindSlots, selected);
        if (n >= 0) { FindSlot.SelectedIndex = n; FillFind(); }
        Tabs.SelectedIndex = 2;
    }

    void ActChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || Act.SelectedIndex < 0) return;
        store.Me["act"] = Acts[Act.SelectedIndex].Penalty;
        Commit();
        FillFind();
    }

    void CalibrateClick(object sender, RoutedEventArgs e)
    {
        var v = sheet.Where(x => x.Value.Text.Trim() != "").ToDictionary(x => x.Key, x => Core.Num(x.Value.Text));
        if (v.Count == 0) { Say("先填至少一個數字。"); return; }
        store.Me = Core.Calibrate(store.Gear, store.Me, v);
        foreach (var b in sheet.Values) b.Text = "";
        Commit("校正好了。");
        FillFind();
    }

    void QuestDone(object sender, RoutedEventArgs e) { if (MissingQuest() is { } k) { store.Me[k] += 10; Commit("已加上 10%。"); } }
    void QuestHide(object sender, RoutedEventArgs e) { store.Me.NoQuestHint = true; Commit(); }

    void ExportClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(store.Export()); Say("備份已複製。"); }
        catch (ExternalException) { Say("剪貼簿正被別的程式占用，再按一次。"); }
    }

    void ImportClick(object sender, RoutedEventArgs e)
    {
        if (Store.IsBackup(ReadText())) Import(ReadText());
        else Say("剪貼簿裡不是備份。先到網頁版按「產生並複製」。");
    }

    void Import(string text)
    {
        var back = store.Snapshot();
        var n = store.Import(text);
        if (n < 0) { Say("剪貼簿裡不是備份。先到網頁版按「產生並複製」。"); return; }
        ready = false;
        Act.SelectedIndex = Math.Max(0, Array.FindIndex(Acts, a => a.Penalty == store.Me["act"]));
        ready = true;
        setup = store.Gear.Count == 0;
        Refresh();
        FillFind();
        Say($"還原了 {n} 件。");
        CanUndo(back);
    }

    // ---------- 搜尋 ----------

    void FindSlotChanged(object sender, SelectionChangedEventArgs e) => FillFind();

    void FillFind()
    {
        if (!ready || FindSlot.SelectedIndex < 0) return;
        var v = Core.Preset(FindSlots[FindSlot.SelectedIndex], store.Gear, store.Me);
        foreach (var (k, b) in find) if (k is not ("lvl" or "max")) b.Text = v.TryGetValue(k, out var x) ? Core.N(x) : "";
        find["lvl"].Text = Core.N(store.Me["lvl"]);
    }

    void LeagueChanged(object sender, RoutedEventArgs e)
    {
        store.League = League.Text.Trim() is { Length: > 0 } l ? l : Core.DefaultLeague;
        League.Text = store.League;
        Commit();
    }

    void OpenSearch(object sender, RoutedEventArgs e)
    {
        var min = find.Where(x => x.Key is not ("lvl" or "max")).ToDictionary(x => x.Key, x => Core.Num(x.Value.Text));
        Open(Core.SearchUrl(FindSlots[FindSlot.SelectedIndex], min, store.League, Core.Num(find["lvl"].Text), Core.Num(find["max"].Text)));
    }

    void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Win32Exception e) { Say("打不開瀏覽器：" + e.Message); }
    }

    // ---------- 賣 ----------

    Sale? Current => store.Sales.GetValueOrDefault(selling);

    void SearchPrice(object sender, RoutedEventArgs e)
    {
        if (Current is not { } s) return;
        pricing = selling;
        s.Seen = "";
        Commit("在交易所頁面按 Ctrl+A，再按 Ctrl+C。");
        Open(Core.SimilarUrl(s.Item, store.League));
    }

    void SellAskChanged(object sender, RoutedEventArgs e) { if (Current is { } s && s.Ask != SellAsk.Text.Trim()) { s.Ask = SellAsk.Text.Trim(); Commit(); } }
    void SellCurrencyChanged(object sender, SelectionChangedEventArgs e) { if (ready && Current is { } s && SellCurrency.SelectedItem is string c && s.Currency != c) { s.Currency = c; Commit(); } }

    void MarkListed(object sender, RoutedEventArgs e)
    {
        if (Current is not { } s) return;
        if (Core.Num(SellAsk.Text) <= 0) { Say("先填你掛的價格。"); return; }
        var b = store.Snapshot();
        s.Ask = SellAsk.Text.Trim();
        s.Listed = true;
        Commit($"{s.Item.Title} 掛 {s.Ask} {s.Currency}。賣掉後在下面按「賣掉了」。");
        CanUndo(b);
    }

    void RemoveCurrentSale(object sender, RoutedEventArgs e) => RemoveSale(selling);
    void RemoveSale(string id) { var b = store.Snapshot(); if (store.Sales.Remove(id, out var s)) { Commit($"{s.Item.Title} 已移除。"); CanUndo(b); } }

    void RowAction(object sender, RoutedEventArgs e)
    {
        var id = Vm<SaleRow>(sender).Id;
        if (!store.Sales.TryGetValue(id, out var s)) return;
        if (s.Sold) { RemoveSale(id); return; }
        if (!s.Listed) { selling = id; Refresh(); return; }
        var b = store.Snapshot();
        s.Sold = true;
        Commit($"賣掉了，回血 {s.Ask} {s.Currency}。");
        CanUndo(b);
    }

    void ClearSalesClick(object sender, RoutedEventArgs e)
    {
        var b = store.Snapshot();
        foreach (var k in store.Sales.Where(x => !x.Value.Sold && !x.Value.Listed).Select(x => x.Key).ToList()) store.Sales.Remove(k);
        Commit("還沒掛的都清掉了。");
        CanUndo(b);
    }

    // ---------- 視窗 ----------

    double Saved(string k) => store.Window[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : double.NaN;
    bool On(string k, bool fallback) => store.Window[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    void RestoreBounds_()
    {
        double l = Saved("l"), t = Saved("t"), w = Saved("w"), h = Saved("h");
        if (double.IsNaN(l + t + w + h) || w < MinWidth || h < MinHeight) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        Width = w; Height = h;
        // 螢幕拔掉時，不要開在看不到的地方
        if (l + w < SystemParameters.VirtualScreenLeft + 60 || l > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
            || t < SystemParameters.VirtualScreenTop - 10 || t > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60) { WindowStartupLocation = WindowStartupLocation.CenterScreen; return; }
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = l; Top = t;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (test) return;
        hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)!.AddHook(Hook);
        Pin.IsChecked = Topmost = On("top", false);
        Key.IsChecked = On("key", true) && Native.Hotkey(hwnd, true);
        SetAuto(On("auto", true));
        _ = CheckUpdate();
    }

    nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == Native.WM_CLIPBOARDUPDATE) { handled = true; _ = OnCopied(Native.Foreground()); return 0; }
        if (msg != Native.WM_HOTKEY || w != Native.HotkeyId) return 0;
        handled = true;
        var t = ReadText();
        var fresh = t != lastRead && Core.LooksLikeItem(t);
        if (IsActive && !fresh) { WindowState = WindowState.Minimized; return 0; }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (fresh) { lastRead = t; FromClipboard(t, Native.Source.Game); }
        return 0;
    }

    /// <summary>你按一次 Ctrl+C，就讀一次。只看遊戲和瀏覽器，密碼管理員標成不公開的內容不碰。</summary>
    async Task OnCopied(Native.Source from)
    {
        if (from == Native.Source.Other) return;
        for (var i = 0; i < 6; i++)
        {
            await Task.Delay(40); // 等對方放開剪貼簿
            try
            {
                if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || Clipboard.ContainsData("Clipboard Viewer Ignore") || !Clipboard.ContainsText()) return;
                lastRead = Clipboard.GetText();
                FromClipboard(lastRead, from);
                return;
            }
            catch (ExternalException) { }
        }
    }

    void SetAuto(bool on)
    {
        Auto.IsChecked = on;
        ReadNow.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Native.ListenClipboard(hwnd, on);
    }

    void AutoClick(object sender, RoutedEventArgs e)
    {
        var on = Auto.IsChecked == true;
        SetAuto(on);
        store.Window["auto"] = on;
        Commit(on ? "自動讀取已開：在遊戲或瀏覽器按 Ctrl+C 就會讀進來。" : "自動讀取已關，複製後要按「讀剪貼簿」。");
    }

    void DockLeft(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Native.Dock(hwnd, true, 430); }
    void DockRight(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Native.Dock(hwnd, false, 430); }
    void PinClick(object sender, RoutedEventArgs e) { Topmost = Pin.IsChecked == true; store.Window["top"] = Topmost; Commit(Topmost ? "已固定在最上層。遊戲要用視窗化或無邊框全螢幕。" : "已取消置頂。"); }

    void KeyClick(object sender, RoutedEventArgs e)
    {
        var on = Key.IsChecked == true;
        var ok = Native.Hotkey(hwnd, on);
        if (on && !ok) { Key.IsChecked = false; Say("Ctrl+Shift+D 被其他程式用掉了。"); return; }
        store.Window["key"] = on;
        Commit(on ? "快捷鍵已開：Ctrl+Shift+D 叫出或收起視窗。" : "快捷鍵已關。");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!test)
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            (store.Window["l"], store.Window["t"], store.Window["w"], store.Window["h"]) = (b.Left, b.Top, b.Width, b.Height);
            Native.Hotkey(hwnd, false);
            Native.ListenClipboard(hwnd, false);
            Commit();
        }
        base.OnClosing(e);
    }

    // ---------- 更新 ----------

    async Task CheckUpdate()
    {
        try
        {
            updater = new UpdateManager(new GithubSource("https://github.com/Jkeroromk/KeroTrade", null, false));
            if (!updater.IsInstalled || await updater.CheckForUpdatesAsync() is not { } u) return;
            await updater.DownloadUpdatesAsync(u);
            update = u;
            Update.Content = $"更新到 {u.TargetFullRelease.Version}";
            Update.Visibility = Visibility.Visible;
        }
        catch (Exception e) { Debug.WriteLine(e); } // 沒網路就下次再查
    }

    void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (updater is null || update is null) return;
        Commit();
        updater.ApplyUpdatesAndRestart(update);
    }
}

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

static class Palette
{
    static SolidColorBrush B(string hex) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); b.Freeze(); return b; }
    public static readonly Brush Ink = B("#F3F0EC"), Soft = B("#B5AFB9"), Good = B("#66D1B4"), Bad = B("#FF9A94"), GoodBox = B("#1D4A40"), BadBox = B("#4C2528"), FlatBox = B("#322F38");
    public static readonly Brush Rare = B("#F0DC5A"), UniqueItem = B("#F08B45"), RareLine = B("#6B6330"), UniqueLine = B("#7A4926"), Line = B("#3C3843");
    public static Brush Rarity(Item i) => i.Unique ? UniqueItem : Rare;
    static readonly Brush Fire = B("#FF8F66"), Cold = B("#82CAFF"), Light = B("#FFE272"), Chaos = B("#DC9BFF");
    public static Brush Element(string e) => e switch { "fire" => Fire, "cold" => Cold, "light" => Light, _ => Chaos };
}

public sealed record HistoryRow(string Id, string Name, Brush NameBrush, string Verdict, Brush VerdictBrush);

/// <summary>要賣的一件。查價 → 掛上去 → 賣掉，每個階段只有一顆主要按鈕。</summary>
public sealed class SaleRow(string id, Sale s, Action save)
{
    static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    readonly double? best = Core.Suggest(s.Seen);
    readonly (int Level, string Why) worth = Core.Worth(s.Item);
    bool Priced => best is not null || s.Ask != "";
    public string Id => id;
    public string Name => s.Item.Title;
    public Brush NameBrush => Palette.Rarity(s.Item);
    public string Stats => s.Item.Summary;
    public double Opacity => s.Sold ? .55 : 1;
    public string Line => s.Sold ? $"賣掉了，{s.Ask} {s.Currency}" : s.Listed ? $"掛著 {s.Ask} {s.Currency}"
        : best is { } p ? $"建議掛 {Core.N(p)} {s.Currency}" : s.Ask != "" ? $"準備掛 {s.Ask} {s.Currency}"
        : worth.Level == 0 ? $"大概不值錢，{worth.Why}。分解或賣商人就好。" : worth.Level == 1 ? $"可以查查看，{worth.Why}。" : $"值得查，{worth.Why}。";
    public Brush LineBrush => s.Sold ? Palette.Soft : Priced || worth.Level == 2 ? Palette.Good : Palette.Ink;
    public double LineSize => Priced && !s.Sold ? 20 : 15;
    public string Others => best is null ? "" : $"別人掛 {string.Join("、", s.Seen.Split(' '))}。賣不掉就每天降一點。";
    public Visibility EditVisibility => V(Priced && !s.Listed && !s.Sold);
    public Visibility ActionVisibility => V(!s.Sold);
    public string Action => s.Listed ? "賣掉了" : Priced ? "在遊戲裡掛好了" : "查價格";
    public string Second => s.Listed ? "改價格" : Priced ? "重查" : "自己填";
    public Visibility SecondVisibility => V(!s.Sold);
    public static string[] Currencies { get; } = ["崇高石", "混沌石", "神聖石"];
    public string Ask { get => s.Ask; set { if (s.Ask == value.Trim()) return; s.Ask = value.Trim(); save(); } }
    public string Currency { get => s.Currency; set { if (value is null || s.Currency == value) return; s.Currency = value; save(); } }
}

public partial class MainWindow : Window
{
    readonly Store store;
    readonly bool test;
    readonly Dictionary<string, TextBox> find = [], sheet = [];
    string view = "look", selected = "", current = "", lastRead = "", pricing = "";
    bool ready, setup;
    nint hwnd;
    Action? undo;
    PriceWindow? prices;
    UpdateManager? updater;
    UpdateInfo? update;

    static readonly string[] Worn = ["helmet", "chest", "gloves", "boots", "belt", "amulet", "ring1", "ring2", "w1"];
    static readonly (string Key, string Label)[] FindFields =
        [("life", "生命"), ("fire", "火抗 %"), ("cold", "冰抗 %"), ("light", "電抗 %"), ("ele", "三抗總和"), ("ms", "跑速 %"), ("spirit", "精魂"), ("as", "攻速 %"), ("pdps", "物理 DPS"), ("melee", "近戰等級"), ("lvl", "等級上限"), ("max", "預算 崇高石")];
    static readonly (string Key, string Label)[] SheetFields =
        [("lvl", "等級"), ("life", "生命"), ("fire", "火抗"), ("cold", "冰抗"), ("light", "電抗"), ("chaos", "混沌抗"), ("str", "力量"), ("dex", "敏捷"), ("int", "智慧"), ("spirit", "精魂")];
    static readonly (string Label, double Penalty)[] Acts =
        [("第 1 章", 0), ("第 2 章", 10), ("第 3 章", 20), ("第 4 章", 30), ("第 5 章", 40), ("第 6 章", 50), ("地圖", 60)];
    static readonly string[] FindSlots = ["gloves", "boots", "ring1", "ring2", "belt", "amulet", "helmet", "chest", "w1", "w2o"];

    public MainWindow(Store store, bool test = false)
    {
        (this.store, this.test) = (store, test);
        InitializeComponent();
        foreach (var (k, l) in FindFields) Field(Find, find, k, l);
        foreach (var (k, l) in SheetFields) Field(Sheet, sheet, k, l);
        Act.ItemsSource = Acts.Select(a => a.Label).ToList();
        Act.SelectedIndex = ActIndex;
        League.Text = store.League;
        About.Text = $"KeroTrade {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}。非官方工具，與 Grinding Gear Games 無關。";
        PlaceWindow();
        setup = store.Gear.Count == 0;
        current = store.Candidates.Keys.LastOrDefault() ?? "";
        ready = true;
        Go("look");
        Say("");
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.V || Keyboard.Modifiers != ModifierKeys.Control || Keyboard.FocusedElement is TextBox) return;
            e.Handled = true;
            FromClipboard(ReadText(), Native.Source.Game, true);
        };
    }

    int ActIndex => Math.Max(0, Array.FindIndex(Acts, a => a.Penalty == store.Me["act"]));

    static void Field(Panel parent, Dictionary<string, TextBox> map, string key, string label)
    {
        var box = map[key] = new TextBox { MinWidth = 0 };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        parent.Children.Add(new StackPanel { Margin = new(0, 0, 6, 8), Children = { T(label, 13, Palette.Soft, trim: true), box } });
    }

    static TextBlock T(string text, double size, Brush brush, bool bold = false, bool trim = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = trim ? TextWrapping.NoWrap : TextWrapping.Wrap, TextTrimming = trim ? TextTrimming.CharacterEllipsis : TextTrimming.None,
    };
    static Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
    static T1 Vm<T1>(object sender) => (T1)((FrameworkElement)sender).DataContext;

    // ---------- 換頁、訊息、存檔 ----------

    public void Go(string to)
    {
        view = to;
        ViewLook.Visibility = V(to == "look"); ViewSell.Visibility = V(to == "sell"); ViewGear.Visibility = V(to == "gear"); ViewSettings.Visibility = V(to == "settings");
        foreach (var t in new[] { TabLook, TabSell, TabGear }) t.IsChecked = (string)t.Tag == to;
        Refresh();
    }

    void TabChecked(object sender, RoutedEventArgs e) { if (ready && (string)((RadioButton)sender).Tag is var to && to != view) Go(to); }
    void SettingsClick(object sender, RoutedEventArgs e) => Go(view == "settings" ? "look" : "settings");

    void Say(string t, Action? back = null)
    {
        Status.Text = t;
        undo = back;
        Undo.Visibility = V(back is not null);
        Toast.Visibility = V(t != "");
    }

    void Commit(string t, Action? back = null)
    {
        try { store.Save(); Say(t, back); }
        catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { Say("沒有存到：" + e.Message, back); }
        Refresh();
    }

    void UndoClick(object sender, RoutedEventArgs e) { undo?.Invoke(); current = store.Candidates.ContainsKey(current) ? current : store.Candidates.Keys.LastOrDefault() ?? ""; Commit("已復原。"); }

    void Refresh()
    {
        if (!ready) return;
        ShowNumbers();
        TabSell.Content = store.Sales.Count(s => !s.Value.Sold) is > 0 and var n ? $"要賣 {n}" : "要賣";
        if (view == "look") { ShowSetup(); ShowLook(); }
        if (view == "sell") ShowSales();
        if (view == "gear") { ShowQuest(); ShowDoll(); }
    }

    void ShowNumbers()
    {
        Strip.Visibility = V(view is "look" or "gear" && !setup);
        Numbers.Children.Clear();
        if (!store.Me.Calibrated)
        {
            var b = new Button { Content = "填一下角色數字，抗性才會準", Padding = new(12, 6, 12, 6) };
            b.SetResourceReference(StyleProperty, "Btn");
            b.Click += (_, _) => Go("settings");
            Numbers.Children.Add(b);
            return;
        }
        var o = Core.Total(store.Gear, store.Me);
        foreach (var e in new[] { "fire", "cold", "light", "chaos" })
            Numbers.Children.Add(new StackPanel
            {
                ToolTip = o[e] >= 75 ? $"{Core.Label(e)}滿了，多 {Core.N(o[e] - 75)}%" : $"{Core.Label(e)}還缺 {Core.N(75 - o[e])}%",
                Children = { T(Core.Label(e), 12, Palette.Soft), T(Core.N(Math.Min(o[e], 75)) + "%", 18, Palette.Element(e), true) },
            });
        Numbers.Children.Add(new StackPanel { Children = { T("生命", 12, Palette.Soft), T(Core.N(o["life"]), 18, Palette.Ink, true) } });
    }

    // ---------- 看裝備 ----------

    void ShowSetup()
    {
        SetupCard.Visibility = V(setup);
        if (!setup) return;
        SetupTitle.Text = $"先登記身上的裝備　{Worn.Count(store.Gear.ContainsKey)} / {Worn.Length}";
        SetupSlots.Children.Clear();
        foreach (var k in Worn)
        {
            var has = store.Gear.ContainsKey(k);
            SetupSlots.Children.Add(new Border { Background = has ? Palette.GoodBox : Palette.FlatBox, CornerRadius = new(6), Padding = new(10, 4, 10, 4), Margin = new(0, 0, 6, 6), Child = T((has ? "✓ " : "") + Core.SlotName(k), 14, has ? Palette.Good : Palette.Soft) });
        }
    }

    (string Text, Brush Brush, Brush Box, bool Better) Verdict(Judgement j) =>
        !store.Gear.ContainsKey(j.Slot) ? ("還不知道你穿哪件", Palette.Ink, Palette.FlatBox, false)
        : j.Score > 80 ? ("換上這件", Palette.Good, Palette.GoodBox, true)
        : j.Score > 20 ? ("稍微好一點", Palette.Good, Palette.GoodBox, true)
        : j.Score > -20 ? ("差不多，不用換", Palette.Ink, Palette.FlatBox, false)
        : ("身上那件比較好", Palette.Bad, Palette.BadBox, false);

    void ShowLook()
    {
        var has = store.Candidates.TryGetValue(current, out var i);
        EmptyLook.Visibility = V(!has && !setup);
        LookCard.Visibility = V(has);
        if (has)
        {
            var j = Core.Judge(i!, store.Gear, store.Me);
            var known = store.Gear.TryGetValue(j.Slot, out var old);
            var v = Verdict(j);
            var worth = Core.Worth(i!);
            LookSub.Text = Core.SlotName(j.Slot) + (i!.Price is null ? "" : $"　賣 {i.Price}") + (known ? $"　比 {old!.Name}" : "");
            LookName.Text = i.Title;
            LookName.Foreground = Palette.Rarity(i);
            (WearText.Text, WearText.Foreground, WearBox.Background) = (v.Text, v.Brush, v.Box);
            SellText.Foreground = Palette.Ink;
            SellText.Text = i.Price is not null || v.Better ? "" : worth.Level switch { 0 => $"拿去賣大概不值錢，{worth.Why}。", 1 => $"可以查查看賣多少，{worth.Why}。", _ => $"可能很值錢，{worth.Why}。" };
            SellText.Visibility = V(SellText.Text != "");
            ShowDiff(i, j, known);
            Alerts.ItemsSource = known ? j.Alerts : [];
            var sell = i.Price is null && !v.Better && worth.Level > 0;
            WearBtn.Content = i.Price is null ? "穿上" : "買了，穿上";
            WearBtn.SetResourceReference(StyleProperty, v.Better ? "Main" : "Btn");
            PriceBtn.Content = i.Price is null ? "查價格" : "找類似的";
            PriceBtn.SetResourceReference(StyleProperty, sell ? "Main" : "Btn");
        }
        var rest = store.Candidates.Where(c => c.Key != current).Reverse().Select(c =>
        {
            var v = Verdict(Core.Judge(c.Value, store.Gear, store.Me));
            return new HistoryRow(c.Key, c.Value.Title, Palette.Rarity(c.Value), v.Text, v.Brush);
        }).ToList();
        History.ItemsSource = rest;
        HistoryHead.Visibility = V(rest.Count > 0);
    }

    void ShowDiff(Item i, Judgement j, bool known)
    {
        Diff.Children.Clear(); Diff.RowDefinitions.Clear(); Diff.ColumnDefinitions.Clear();
        foreach (var w in new[] { new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(76) }) Diff.ColumnDefinitions.Add(new() { Width = w });
        void Row(string a, string b, string c, Brush brush)
        {
            var r = Diff.RowDefinitions.Count;
            Diff.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var cells = new[] { T(a, 15, Palette.Soft), T(b, 15, Palette.Ink), T(c, 16, brush, true) };
            for (var k = 0; k < 3; k++)
            {
                cells[k].Margin = new(0, 2, 0, 2);
                if (k > 0) cells[k].HorizontalAlignment = HorizontalAlignment.Right;
                Grid.SetRow(cells[k], r); Grid.SetColumn(cells[k], k);
                Diff.Children.Add(cells[k]);
            }
        }
        foreach (var (k, label) in Core.Labels)
        {
            var u = Core.Percent.Contains(k) ? "%" : "";
            if (!known) { if (i.S[k] != 0) Row(label, "", Core.N(i.S[k]) + u, Palette.Ink); continue; }
            var d = j.Diff[k];
            // 沒校正前，總數不準，只看差多少
            if (d != 0) Row(label, store.Me.Calibrated ? $"{Core.N(j.Now[k])}{u} → {Core.N(j.After[k])}{u}" : "", (d > 0 ? "+" : "") + Core.N(d) + u, d > 0 ? Palette.Good : Palette.Bad);
        }
    }

    void WearClick(object sender, RoutedEventArgs e) => Wear(true);
    void AlreadyClick(object sender, RoutedEventArgs e) => Wear(false);

    /// <summary>換上目前這件；真的換裝時，舊的排進要賣。</summary>
    void Wear(bool sellOld)
    {
        if (!store.Candidates.TryGetValue(current, out var i)) return;
        var back = store.Snapshot();
        var slot = Core.Judge(i, store.Gear, store.Me).Slot;
        var had = store.Gear.TryGetValue(slot, out var old);
        if (had && sellOld) store.Sales[Store.NewId()] = new Sale { Item = old! };
        store.Gear[slot] = i;
        store.Candidates.Remove(current);
        current = "";
        Commit(had && sellOld ? $"換上了。舊的{Core.SlotName(slot)}放到「要賣」。" : $"記住你身上的{Core.SlotName(slot)}了。", back);
    }

    void SkipClick(object sender, RoutedEventArgs e)
    {
        var back = store.Snapshot();
        store.Candidates.Remove(current);
        current = "";
        Commit("略過了。", back);
    }

    void PriceClick(object sender, RoutedEventArgs e)
    {
        if (!store.Candidates.TryGetValue(current, out var i)) return;
        if (i.Price is not null) { Browse(Core.SimilarUrl(i, store.League)); return; }
        store.Candidates.Remove(current);
        current = "";
        var id = AddSale(i);
        Commit("放到「要賣」了。");
        Go("sell");
        OpenPrices(id);
    }

    void HistoryClick(object sender, RoutedEventArgs e) { current = Vm<HistoryRow>(sender).Id; Refresh(); ViewLook.ScrollToTop(); }
    void ClearClick(object sender, RoutedEventArgs e)
    {
        var back = store.Snapshot();
        foreach (var k in store.Candidates.Keys.Where(k => k != current).ToList()) store.Candidates.Remove(k);
        Commit("清空了。", back);
    }

    // ---------- 讀進來 ----------

    static string ReadText()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; }
        catch (ExternalException) { return ""; } // 剪貼簿正被別的程式占用
    }

    /// <summary>剛複製的東西要做什麼：登記中和「我身上」頁是更新身上的，「要賣」頁是加進去，其他都是拿來比。</summary>
    public void FromClipboard(string text, Native.Source from, bool asked = false)
    {
        if (Core.LooksLikeItem(text))
        {
            var items = Core.Split(text).Select(Core.Parse).Where(i => !i.Unknown).ToList();
            if (items.Count == 0) { Say("這種東西還看不懂，只支援裝備、武器和飾品。"); return; }
            var mine = from != Native.Source.Browser; // 從交易所複製的不會是自己的
            foreach (var i in items)
                if (mine && (setup || view == "gear")) Register(i);
                else if (mine && view == "sell") Sell(i);
                else Look(i);
        }
        else if (Core.Prices(text) is not null && pricing != "") UsePrices(pricing, text);
        else if (Store.IsBackup(text)) { if (setup) Import(text); else Say("看到一份備份。要還原的話，到設定按「從剪貼簿還原」。"); }
        else if (asked) Say("沒有看到裝備。先指著裝備按 Ctrl+C。");
    }

    void Look(Item i)
    {
        if (store.Gear.FirstOrDefault(g => g.Value.Text == i.Text).Key is { } worn) { Say($"{i.Title} 就是你身上的{Core.SlotName(worn)}。"); return; }
        // 看過的移到最新，不重複放；最多留 30 件
        foreach (var k in store.Candidates.Where(c => c.Value.Text == i.Text).Select(c => c.Key).Concat(store.Candidates.Keys.Take(Math.Max(0, store.Candidates.Count - 29))).Distinct().ToList()) store.Candidates.Remove(k);
        store.Candidates[current = Store.NewId()] = i;
        Commit("");
        Go("look");
        ViewLook.ScrollToTop();
    }

    void Register(Item i)
    {
        var slot = i.Slot;
        if (slot == "ring")
        {
            bool Free(string k) => !store.Gear.TryGetValue(k, out var x) || x.Text == i.Text;
            slot = Free("ring1") ? "ring1" : Free("ring2") ? "ring2" : selected is "ring1" or "ring2" ? selected : "";
            if (slot == "") { Say("兩個戒指都有了。先點要換掉的那一格，再按一次 Ctrl+C。"); return; }
        }
        if (store.Gear.TryGetValue(slot, out var cur) && cur.Text == i.Text) { Say($"{Core.SlotName(slot)}已經登記過了。"); return; }
        var back = store.Snapshot();
        store.Gear[slot] = i;
        Commit($"{Core.SlotName(slot)}：{i.Title}", back);
        if (setup && Worn.All(store.Gear.ContainsKey)) FinishSetup();
    }

    void SetupStart(object sender, RoutedEventArgs e) { setup = true; Go("look"); }
    void SetupDone(object sender, RoutedEventArgs e) => FinishSetup();
    void FinishSetup()
    {
        setup = false;
        Go(store.Me.Calibrated ? "look" : "settings");
        Say(store.Me.Calibrated ? "登記好了。" : "最後一步：照角色面板填這幾個數字。");
    }

    // ---------- 要賣 ----------

    string AddSale(Item i)
    {
        if (store.Sales.FirstOrDefault(x => !x.Value.Sold && x.Value.Item.Text == i.Text).Key is { } had) return had;
        var id = Store.NewId();
        store.Sales[id] = new Sale { Item = i };
        return id;
    }

    void Sell(Item i)
    {
        var back = store.Snapshot();
        var n = store.Sales.Count;
        AddSale(i);
        if (store.Sales.Count == n) { Say($"{i.Title} 已經在這裡了。"); return; }
        Commit($"加進來了：{i.Title}", back);
        ViewSell.ScrollToTop();
    }

    void ShowSales()
    {
        // 還沒處理的在上面，最新的先
        SaleList.ItemsSource = store.Sales.Reverse().OrderBy(x => x.Value.Sold ? 2 : x.Value.Listed ? 1 : 0).Select(x => new SaleRow(x.Key, x.Value, () => Commit("存好了。"))).ToList();
        EmptySell.Visibility = V(store.Sales.Count == 0);
        var got = store.Sales.Values.Where(x => x.Sold && Core.Num(x.Ask) > 0).GroupBy(x => x.Currency).Select(g => $"{Core.N(g.Sum(x => Core.Num(x.Ask)))} {g.Key}").ToList();
        Earned.Text = "已經賺回 " + string.Join("、", got);
        Earned.Visibility = V(got.Count > 0);
    }

    void OpenPrices(string id)
    {
        if (!store.Sales.TryGetValue(id, out var s)) return;
        pricing = id;
        if (test) return;
        prices?.Close();
        prices = new PriceWindow(s.Item, store.League, t => { UsePrices(id, t); Activate(); }, url =>
        {
            Browse(url);
            Say("在交易所點一下空白處，按 Ctrl+A 再按 Ctrl+C，價格會自動帶回來。");
        });
        _ = prices.Open();
    }

    void UsePrices(string id, string text)
    {
        if (Core.Prices(text) is not { } p || !store.Sales.TryGetValue(id, out var s)) return;
        var back = store.Snapshot();
        s.Seen = string.Join(" ", p.Values.Select(Core.N));
        s.Currency = p.Currency;
        s.Ask = Core.N(Core.Suggest(s.Seen) ?? 0);
        s.Listed = false;
        pricing = "";
        Go("sell");
        Commit($"看了 {p.Values.Count} 個價格。", back);
    }

    void ActionClick(object sender, RoutedEventArgs e)
    {
        var id = Vm<SaleRow>(sender).Id;
        if (!store.Sales.TryGetValue(id, out var s)) return;
        if (!s.Listed && s.Seen == "" && s.Ask == "") { OpenPrices(id); return; }
        if (Core.Num(s.Ask) <= 0) { Say("價格要填數字。"); return; }
        var back = store.Snapshot();
        if (s.Listed) { s.Sold = true; Commit($"賺回 {s.Ask} {s.Currency}。", back); }
        else { s.Listed = true; Commit("記住了，賣掉再回來按。", back); }
    }

    void SecondClick(object sender, RoutedEventArgs e)
    {
        var id = Vm<SaleRow>(sender).Id;
        if (!store.Sales.TryGetValue(id, out var s)) return;
        if (s.Listed) { s.Listed = false; Commit("改好再按「在遊戲裡掛好了」。"); }
        else if (s.Seen == "" && s.Ask == "") { s.Ask = "1"; Commit("填你想賣的價格。"); }
        else OpenPrices(id);
    }

    void RemoveClick(object sender, RoutedEventArgs e)
    {
        var back = store.Snapshot();
        if (store.Sales.Remove(Vm<SaleRow>(sender).Id, out var s)) Commit($"移除了 {s.Item.Title}。", back);
    }

    void Browse(string url)
    {
        if (test) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Win32Exception e) { Say("打不開瀏覽器：" + e.Message); }
    }

    // ---------- 我身上 ----------

    string? MissingQuest() => store.Me.NoQuestHint || !store.Me.Calibrated || store.Gear.Count == 0 ? null
        : Core.Elements.FirstOrDefault(e => Core.Elements.All(x => x == e || store.Me[x] - store.Me[e] >= 10));

    void ShowQuest()
    {
        var e = MissingQuest();
        Quest.Visibility = V(e is not null);
        if (e is null) return;
        var where = e switch { "fire" => "第 3 章「吉卡尼的機械迷城」打「遺忘的黑顎」，用掉火焰核心", "cold" => "第 1 章的頭目 Beira", _ => "第 2 章 The Spires of Deshar 的神壇" };
        QuestText.Text = $"你可能漏了永久{Core.Label(e)} +10%。{where}。";
        QuestYes.Content = "我拿到了";
    }
    void QuestDone(object sender, RoutedEventArgs e) { if (MissingQuest() is { } k) { var b = store.Snapshot(); store.Me[k] += 10; Commit($"{Core.Label(k)} +10%。", b); } }
    void QuestHide(object sender, RoutedEventArgs e) { store.Me.NoQuestHint = true; Commit(""); }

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
            var p = new StackPanel { Children = { T(name, 12, Palette.Soft) } };
            if (g is not null)
            {
                p.Children.Add(T(g.Name != "" ? g.Name : g.Base, 14, Palette.Rarity(g), true));
                p.Children.Add(T(string.Join("\n", g.Stats.Take(4)), 13, Palette.Ink));
            }
            var b = new Button
            {
                Content = p, Margin = new(0, 0, 6, 6), Padding = new(8, 5, 6, 6), MinHeight = 80, FontWeight = FontWeights.Normal,
                HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
            };
            b.SetResourceReference(StyleProperty, "Btn");
            b.SetResourceReference(BackgroundProperty, slot == selected ? "Raised" : "Panel");
            b.BorderBrush = slot == selected ? Palette.Good : g is null ? Palette.Line : g.Unique ? Palette.UniqueLine : Palette.RareLine;
            System.Windows.Automation.AutomationProperties.SetName(b, name + " " + (g?.Title ?? "空"));
            b.Click += (_, _) => { selected = selected == slot ? "" : slot; ShowDoll(); if (selected != "") Detail.Dispatcher.BeginInvoke(() => Detail.BringIntoView(), System.Windows.Threading.DispatcherPriority.Background); };
            var (row, col, span) = Place[slot];
            Grid.SetRow(b, row); Grid.SetColumn(b, col); Grid.SetRowSpan(b, span);
            Doll.Children.Add(b);
        }
        Detail.Visibility = V(selected != "");
        if (selected == "") return;
        var item = store.Gear.GetValueOrDefault(selected);
        DetailName.Text = item?.Title ?? Core.SlotName(selected) + "還沒登記";
        DetailName.Foreground = item is null ? Palette.Ink : Palette.Rarity(item);
        DetailStats.Text = item?.Summary ?? "在遊戲裡指著這件按 Ctrl+C。";
        FindBox.Visibility = V(FindSlots.Contains(selected));
        if (!FindSlots.Contains(selected)) return;
        var v = Core.Preset(selected, store.Gear, store.Me);
        foreach (var (k, b) in find) if (k is not ("lvl" or "max")) b.Text = v.TryGetValue(k, out var x) ? Core.N(x) : "";
        find["lvl"].Text = store.Me.Calibrated ? Core.N(store.Me["lvl"]) : "";
    }

    void OpenSearch(object sender, RoutedEventArgs e)
    {
        var min = find.Where(x => x.Key is not ("lvl" or "max")).ToDictionary(x => x.Key, x => Core.Num(x.Value.Text));
        Browse(Core.SearchUrl(selected, min, store.League, Core.Num(find["lvl"].Text), Core.Num(find["max"].Text)));
        Say("看到喜歡的，按商品旁的複製鈕，馬上幫你比。");
    }

    // ---------- 設定 ----------

    void ActChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ready || Act.SelectedIndex < 0) return;
        store.Me["act"] = Acts[Act.SelectedIndex].Penalty;
        Commit($"抗性改用{Acts[Act.SelectedIndex].Label}算。");
    }

    void CalibrateClick(object sender, RoutedEventArgs e)
    {
        var v = sheet.Where(x => x.Value.Text.Trim() != "").ToDictionary(x => x.Key, x => Core.Num(x.Value.Text));
        if (v.Count == 0) { Say("至少填一個數字。"); return; }
        var back = store.Snapshot();
        store.Me = Core.Calibrate(store.Gear, store.Me, v);
        foreach (var b in sheet.Values) b.Text = "";
        Commit("存好了。", back);
        Go("look");
    }

    void LeagueChanged(object sender, RoutedEventArgs e)
    {
        var l = League.Text.Trim() is { Length: > 0 } x ? x : Core.DefaultLeague;
        League.Text = l;
        if (l == store.League) return;
        store.League = l;
        Commit("聯盟改好了。");
    }

    void ExportClick(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(store.Export()); Say("備份已複製。"); }
        catch (ExternalException) { Say("剪貼簿正被別的程式占用，再按一次。"); }
    }

    void ImportClick(object sender, RoutedEventArgs e)
    {
        var t = ReadText();
        if (Store.IsBackup(t)) Import(t); else Say("剪貼簿裡不是備份。先複製備份那段文字，再按一次。");
    }

    void Import(string text)
    {
        var back = store.Snapshot();
        var n = store.Import(text);
        if (n < 0) { Say("這份備份不完整，請重新複製。"); return; }
        ready = false;
        Act.SelectedIndex = ActIndex;
        ready = true;
        setup = store.Gear.Count == 0;
        Go("gear");
        Say($"還原了 {n} 件。", back);
    }

    // ---------- 視窗 ----------

    double Saved(string k) => store.Window[k] is JsonValue v && v.TryGetValue<double>(out var d) ? d : double.NaN;
    bool On(string k, bool fallback) => store.Window[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;

    void PlaceWindow()
    {
        double l = Saved("l"), t = Saved("t"), w = Saved("w"), h = Saved("h");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (double.IsNaN(l + t + w + h) || w < MinWidth || h < MinHeight) return;
        (Width, Height) = (w, h);
        // 螢幕拔掉時，不要開在看不到的地方
        if (l + w < SystemParameters.VirtualScreenLeft + 60 || l > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 60
            || t < SystemParameters.VirtualScreenTop - 10 || t > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 60) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Left, Top) = (l, t);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (test) return;
        hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(hwnd)!.AddHook(Hook);
        SetPin(On("top", false));
        Key.IsChecked = On("key", true) && Native.Hotkey(hwnd, true);
        Auto.IsChecked = On("auto", true);
        Native.ListenClipboard(hwnd, Auto.IsChecked == true);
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

    /// <summary>你按一次複製，就讀一次。只看遊戲和瀏覽器，密碼管理員標成不公開的內容不碰。</summary>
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

    void AutoClick(object sender, RoutedEventArgs e)
    {
        var on = Auto.IsChecked == true;
        Native.ListenClipboard(hwnd, on);
        store.Window["auto"] = on;
        Commit(on ? "自動讀取開了。" : "自動讀取關了。複製後，在這個視窗按 Ctrl+V。");
    }

    void KeyClick(object sender, RoutedEventArgs e)
    {
        var on = Key.IsChecked == true;
        if (!Native.Hotkey(hwnd, on)) { Key.IsChecked = false; Say("Ctrl+Shift+D 被其他程式用掉了。"); return; }
        store.Window["key"] = on;
        Commit(on ? "快捷鍵開了。" : "快捷鍵關了。");
    }

    void SetPin(bool on) { Topmost = on; PinBtn.Foreground = on ? Palette.Good : Palette.Soft; PinBtn.Content = on ? "\uE840" : "\uE718"; }
    void PinClick(object sender, RoutedEventArgs e) { SetPin(!Topmost); store.Window["top"] = Topmost; Commit(Topmost ? "固定在最上面了。遊戲要用視窗化或無邊框全螢幕。" : "取消固定了。"); }
    void DockLeft(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Native.Dock(hwnd, true, 420); }
    void DockRight(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Native.Dock(hwnd, false, 420); }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!test)
        {
            var b = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            (store.Window["l"], store.Window["t"], store.Window["w"], store.Window["h"]) = (b.Left, b.Top, b.Width, b.Height);
            Native.Hotkey(hwnd, false);
            Native.ListenClipboard(hwnd, false);
            prices?.Close();
            Commit("");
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
            Update.Content = "有新版，更新";
            Update.ToolTip = u.TargetFullRelease.Version.ToString();
            Update.Visibility = Visibility.Visible;
        }
        catch (Exception e) { Debug.WriteLine(e); } // 沒網路就下次再查
    }

    void UpdateClick(object sender, RoutedEventArgs e)
    {
        if (updater is null || update is null) return;
        Commit("");
        updater.ApplyUpdatesAndRestart(update);
    }
}

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace KeroTrade;

/// <summary>發布前在雲端跑的自動檢查：核對計算、存檔，並把每一頁畫成圖。</summary>
static class Smoke
{
    const string Gloves = "物品種類: 手套\n稀有度: 稀有\nGloom Nails\n鎧甲護手\n--------\n護甲: 74\n閃避值: 67\n--------\n需求: 等級 52, 32 力量, 32 敏捷\n--------\n物品等級: 67\n--------\n+18%冰冷抗性 (rune)\n命定: +20最大生命\n--------\n{ 前綴 }\n+144(120-149)最大生命\n+28點敏捷\n+27(26-30)%火焰抗性\n--------\n備註: ~b/o 5 exalted";
    const string OldGloves = "物品種類: 手套\n稀有度: 稀有\n測試 舊手套\n盤繞裹手\n--------\n閃避值: 67\n能量護盾: 23\n--------\n需求: 等級 33, 24 敏捷, 24 智慧\n--------\n+154命中值\n+25最大生命\n增加9%攻擊速度";
    const string Boots = "Item Class: Boots\nRarity: Unique\nSample Treads\nStone Greaves\n--------\nArmour: 179\n--------\nRequires: Level 33, 45 Str\n--------\n20% increased Movement Speed\n+60 to maximum Life\n+29% to Fire Resistance\n+12% to all Elemental Resistances";
    const string Sword = "物品種類: 雙手劍\n稀有度: 稀有\n測試 長劍\n酋長長劍\n--------\n物理傷害: 81 到 155\n元素傷害: 2 到 6, 2 到 70\n每秒攻擊次數: 1.25\n--------\n需求: 等級 47, 38 力量, 27 敏捷\n--------\n全部近戰技能的等級+3";
    const string Ring = "物品種類: 戒指\n稀有度: 稀有\n測試 戒指\n黃玉戒指\n--------\n需求: 等級 19\n--------\n+23%閃電抗性\n--------\n+10點智慧\n+42最大生命";

    static readonly StringBuilder log = new();
    static bool ok = true;
    static void Is<T>(string what, T got, T want)
    {
        var pass = EqualityComparer<T>.Default.Equals(got, want);
        ok &= pass;
        log.AppendLine($"{(pass ? "ok  " : "FAIL")} {what}: {got}{(pass ? "" : $"（應為 {want}）")}");
    }

    public static int Run(string dir)
    {
        Directory.CreateDirectory(dir);
        try { Check(dir); }
        catch (Exception e) { ok = false; log.AppendLine(e.ToString()); }
        File.WriteAllText(Path.Combine(dir, "result.txt"), log.ToString());
        return ok ? 0 : 1;
    }

    static void Check(string dir)
    {
        var g = Core.Parse(Gloves);
        Is("手套部位", g.Slot, "gloves"); Is("生命", g.S["life"], 144.0); Is("火抗", g.S["fire"], 27.0); Is("冰抗", g.S["cold"], 18.0);
        Is("護甲閃避", g.S["def"], 141.0); Is("要價", g.Price, "5 崇高石"); Is("需求等級", g.ReqLevel, 52); Is("需求敏捷", g.Req["dex"], 32.0);
        var b = Core.Parse(Boots);
        Is("英文鞋子", b.Slot, "boots"); Is("英文火抗", b.S["fire"], 41.0); Is("英文跑速", b.S["ms"], 20.0); Is("英文力量需求", b.Req["str"], 45.0); Is("傳奇", b.Unique, true);
        var w = Core.Parse(Sword);
        Is("雙手劍", w.Slot, "w1"); Is("物理 DPS", w.S["pdps"], 147.5); Is("元素 DPS", w.S["edps"], 50.0); Is("近戰等級", w.S["melee"], 3.0);
        Is("分開兩件", Core.Split(Gloves + "\n" + Boots).Count, 2);
        var p = Core.Prices("~b/o 2 exalted\n~b/o 5 exalted ~b/o 6 exalted\n~b/o 9 exalted ~b/o 10 exalted ~b/o 1 chaos")!.Value;
        Is("抓價格", string.Join(" ", p.Values) + p.Currency, "2 5 6 9 10崇高石"); Is("建議價", Core.Suggest("2 5 6 9 10"), 5.0);

        var file = Path.Combine(dir, "data.json");
        var s = new Store(file);
        s.Gear["gloves"] = Core.Parse(OldGloves); s.Gear["boots"] = b; s.Gear["w1"] = w; s.Gear["ring2"] = Core.Parse(Ring);
        s.Me = Core.Calibrate(s.Gear, s.Me, new Dictionary<string, double> { ["lvl"] = 52, ["fire"] = 44, ["cold"] = 59, ["light"] = 61, ["chaos"] = 0, ["life"] = 1259, ["str"] = 168, ["dex"] = 52, ["int"] = 33, ["spirit"] = 136 });
        var t = Core.Total(s.Gear, s.Me);
        Is("校正後和面板相同", $"{t["fire"]} {t["cold"]} {t["light"]} {t["life"]} {t["dex"]}", "44 59 61 1259 52");
        var j = Core.Judge(g, s.Gear, s.Me);
        Is("換手套火抗差", j.Diff["fire"], 27.0); Is("換手套生命差", j.Diff["life"], 124.0); Is("值得換", j.Score > 80, true);
        s.Sales["a"] = new Sale { Item = Core.Parse(Ring), Seen = "2 5 6 9 10" };
        s.Save();
        var again = new Store(file);
        Is("存檔再讀", $"{again.Gear.Count} {again.Sales.Count} {again.Me["fire"] == s.Me["fire"]}", "4 1 True");
        Is("備份還原", new Store(Path.Combine(dir, "x.json")).Import(s.Export()), 5);
        Is("不是備份", s.Import("hello"), -1);
        var url = Uri.UnescapeDataString(Core.SearchUrl("gloves", Core.Preset("gloves", s.Gear, s.Me), s.League, 52));
        Is("搜尋連結", url.Contains("armour.gloves") && url.Contains("\"max\":52"), true);
        log.AppendLine(url);

        var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        var win = new MainWindow(again, test: true);
        win.Show();
        win.Take("c", Gloves);
        win.Take("c", Gloves);
        Is("重複的不再加", again.Candidates.Count, 1);
        win.Take("c", OldGloves);
        Is("身上那件不比", again.Candidates.Count, 1);
        win.Tabs.SelectedIndex = 3;
        win.FromClipboard(Gloves, Native.Source.Game); win.FromClipboard(Gloves, Native.Source.Game);
        Is("賣同一件只算一次", again.Sales.Count, 2);
        win.FromClipboard("隨便的文字", Native.Source.Browser);
        win.FromClipboard("~b/o 2 exalted ~b/o 5 exalted ~b/o 6 exalted ~b/o 9 exalted", Native.Source.Browser);
        Is("價格自動填", again.Sales.Values.Last().Ask, "5");
        win.FromClipboard(Boots.Replace("+60", "+61"), Native.Source.Browser);
        Is("交易所複製的進比較", again.Candidates.Count, 2);
        win.Tabs.SelectedIndex = 1;
        win.FromClipboard(Ring.Replace("42", "44"), Native.Source.Game);
        Is("裝備頁更新身上的", again.Gear["ring1"].S["life"], 44.0);
        foreach (var (i, name) in new[] { "compare", "gear", "search", "sell" }.Index())
        {
            win.Tabs.SelectedIndex = i;
            win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Thread.Sleep(400);
            win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            Shot(win, Path.Combine(dir, name + ".jpg"));
        }
        win.Close();

        var empty = new Store(Path.Combine(dir, "empty.json"));
        var first = new MainWindow(empty, test: true);
        first.Show();
        first.FromClipboard(Gloves, Native.Source.Browser);
        first.FromClipboard(Ring, Native.Source.Game); first.FromClipboard(Ring.Replace("42", "43"), Native.Source.Game);
        Is("兩個戒指分開放", empty.Gear.ContainsKey("ring1") && empty.Gear.ContainsKey("ring2"), true);
        first.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Shot(first, Path.Combine(dir, "first.jpg"));
        first.Close();
    }

    static void Shot(MainWindow win, string path)
    {
        var r = win.Root;
        int w = (int)r.ActualWidth + 12, h = (int)r.ActualHeight + 8;
        var v = new DrawingVisual();
        using (var d = v.RenderOpen())
        {
            d.DrawRectangle(new SolidColorBrush(Color.FromRgb(32, 32, 32)), null, new Rect(0, 0, w, h));
            d.DrawRectangle(new VisualBrush(r) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(12, 8, w - 12, h - 8));
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var e = new JpegBitmapEncoder { QualityLevel = 72 };
        e.Frames.Add(BitmapFrame.Create(bmp));
        using var f = File.Create(path);
        e.Save(f);
    }
}

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace KeroTrade;

/// <summary>打開官方交易所的搜尋頁。只有按下「用這些價格」時，才讀一次畫面上看得到的要價。</summary>
public sealed class PriceWindow : Window
{
    // 官方頁面每件商品的要價欄；抓不到就退回整頁文字
    const string ReadVisible = """
        (() => {
          const a = [...document.querySelectorAll('[data-field="price"]')].map(p => {
            const n = (p.innerText.match(/[\d.]+/) || [])[0], c = p.querySelector('img')?.alt;
            return n && c ? `~b/o ${n} ${c}` : '';
          }).filter(Boolean);
          return a.length ? a.join('\n') : document.body.innerText;
        })()
        """;

    readonly WebView2 web = new();
    readonly TextBlock hint = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 15 };
    readonly Item item;
    readonly string league;
    readonly Action<string> use;
    readonly Action<string> browse;
    string url;

    public PriceWindow(Item item, string league, Action<string> use, Action<string> browse)
    {
        (this.item, this.league, this.use, this.browse) = (item, league, use, browse);
        url = Core.SimilarUrl(item, league);
        Title = "查價格：" + item.Title;
        (Width, Height, MinWidth, MinHeight) = (1080, 820, 640, 420);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        hint.SetResourceReference(StyleProperty, "Text");
        hint.Text = item.Unique ? "等結果出來，確認是同一件，再按右邊。" : "等結果出來，看起來差不多就按右邊。";

        var bar = new DockPanel { Margin = new(16, 10, 16, 10) };
        Button Add(string text, string style, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Margin = new(8, 0, 0, 0) };
            b.SetResourceReference(StyleProperty, style);
            b.Click += click;
            DockPanel.SetDock(b, Dock.Right);
            bar.Children.Add(b);
            return b;
        }
        Add("用這些價格", "Main", async (_, _) => await Use());
        Add("沒結果？放寬條件", "Btn", (_, _) => { url = Core.SimilarUrl(item, league, .5); web.CoreWebView2?.Navigate(url); hint.Text = "已放寬，會多出一些比較差的。"; });
        Add("改用瀏覽器", "Quiet", (_, _) => { browse(url); Close(); });
        bar.Children.Add(hint);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(web);
        Content = root;
        Closed += (_, _) => web.Dispose();
    }

    async Task Init()
    {
        // 放在安裝資料夾外面，更新時才不會被清掉
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KeroTrade.Web");
        await web.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, data));
        web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; if (e.Uri.StartsWith("https://")) web.CoreWebView2.Navigate(e.Uri); };
    }

    public async Task Open()
    {
        Show();
        try { await Init(); web.CoreWebView2.Navigate(url); }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            browse(url); // 這台電腦沒有 WebView2，就用原本的瀏覽器
            Close();
        }
    }

    async Task<string> Read() => JsonSerializer.Deserialize<string>(await web.CoreWebView2.ExecuteScriptAsync(ReadVisible)) ?? "";

    async Task Use()
    {
        if (web.CoreWebView2 is null) return;
        var t = await Read();
        if (Core.Prices(t) is null) { hint.Text = "這頁還沒有價格。等結果出來再按，或放寬條件。"; return; }
        use(t);
        Close();
    }

    internal async Task<string> TestRead(string html)
    {
        Show();
        await Init();
        var done = new TaskCompletionSource();
        web.CoreWebView2.NavigationCompleted += (_, _) => done.TrySetResult();
        web.CoreWebView2.NavigateToString(html);
        await done.Task;
        return await Read();
    }
}

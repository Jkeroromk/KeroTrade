# KeroTrade 剔骨市集小幫手

流亡黯道 2 的裝備比較和買賣小工具，放在遊戲旁邊用。繁體中文介面，也讀得懂英文版的裝備文字。

## 下載

到 [Releases](https://github.com/Jkeroromk/KeroTrade/releases/latest) 下載 `KeroTrade-Setup-x.x.x.exe`，打開就會裝好，不用另外裝 .NET。需要 64 位元的 Windows 10 或 11。之後有新版會自動下載，按視窗上的「更新」就換過去。

安裝檔沒有買程式碼簽章，Windows 第一次可能會跳出 SmartScreen 提醒。

## 怎麼用

在遊戲裡指著裝備按 `Ctrl+C`，就會告訴你這件該穿、該賣，還是該丟。交易所商品的複製鈕也可以。

- **看裝備**：換上後抗性、生命、屬性從多少變多少，屬性夠不夠穿。第一次使用會帶你登記身上的裝備。
- **要賣**：按「查價格」打開官方交易所，看到差不多的按「用這些價格」，會算出建議價。
- **我身上**：點一格，照你缺的抗性找更好的。

遊戲要用視窗化或無邊框全螢幕，小幫手才能蓋在上面。

## 它不做什麼

- 不讀遊戲記憶體、遊戲檔案或畫面。
- 不呼叫交易所接口，也不碰帳號或密碼。查價視窗就是一般的瀏覽器，只有按下「用這些價格」時，才讀一次畫面上的要價。
- 不自動購買、不自動操作遊戲。
- 只在你按 `Ctrl+C`、而且前景是遊戲或瀏覽器時，讀一次剪貼簿。不是裝備或價格的內容直接忽略，不會存也不會傳出去。上方「自動讀取」可以關掉。

資料只存在你電腦的 `%APPDATA%\KeroTrade\data.json`。

## 開發

C# / WPF，.NET 10，安裝和更新用 [Velopack](https://velopack.io)。

```
dotnet run --project src
```

- `src/Core.cs`：讀裝備文字、計算抗性和分數、組交易所連結
- `src/Store.cs`：存檔和備份
- `src/MainWindow.xaml`、`src/PriceWindow.cs`：介面和查價視窗
- `src/Smoke.cs`：發布前的自動檢查

改 `src/KeroTrade.csproj` 的 `Version` 和 `NOTES.md` 再推到 `main`，GitHub Actions 就會編譯、測試、打包並發布 Release。

這是玩家自製的非官方工具，與 Grinding Gear Games 無關，也未獲其認可。

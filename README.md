# KeroTrade 剔骨市集小幫手

流亡黯道 2 的裝備比較和買賣小工具，放在遊戲旁邊用。繁體中文介面，也讀得懂英文版的裝備文字。

## 下載

到 [Releases](https://github.com/Jkeroromk/KeroTrade/releases/latest) 下載 `KeroTrade-Setup-x.x.x.exe`，打開就會裝好。之後有新版會自動下載，按視窗上的「更新」就換過去。

安裝檔沒有買程式碼簽章，Windows 第一次可能會跳出 SmartScreen 提醒。

## 怎麼用

1. 遊戲裡指著裝備按 `Ctrl+C`。
2. 按 `Ctrl+Shift+D`，小幫手會跳出來並讀進那件裝備。
3. 看換上後抗性、生命、屬性差多少，以及夠不夠屬性穿。

第一次使用，先把「貼上後要做什麼」選成「是我身上的」，把身上每件都貼一次，再到「裝備」頁校正角色數字。

- **搜尋**：照你缺的抗性填好條件，打開官方交易所的搜尋頁。
- **賣**：在交易所結果頁按 `Ctrl+A`、`Ctrl+C`，貼到「看到的最低價」，會抓出要價並建議賣多少。

遊戲要用視窗化或無邊框全螢幕，小幫手才能蓋在上面。

## 它不做什麼

- 不讀遊戲記憶體、遊戲檔案或畫面。
- 不呼叫交易所接口，不碰帳號、密碼或 cookie。
- 不自動購買、不自動操作遊戲。
- 只在你按下快捷鍵時讀一次剪貼簿，沒有背景監看。

資料只存在你電腦的 `%APPDATA%\KeroTrade\data.json`。

## 開發

```
npm install
npm start
```

改 `package.json` 的 `version`，推一個同號的 tag（例如 `v1.0.1`），GitHub Actions 就會測試、打包並發布 Release。

這是玩家自製的非官方工具，與 Grinding Gear Games 無關，也未獲其認可。

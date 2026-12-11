TrayBattery v1.2.0 — Windows 系統列多品牌外設電量監控工具
==========================================================

系統需求
--------
- Windows 10 (1803 或更新版本) / Windows 11
- 系統內建 .NET Framework 4.7.2（免另外安裝執行期套件）

支援品牌與協定
--------------
- 通用藍牙與標準 USB HID 電量（支援多數藍牙滑鼠、鍵盤、耳機）
- 羅技 Logitech HID++ 2.0（LIGHTSPEED 接收器／有線連接）
- 雷蛇 Razer 2.4GHz（支援多款 Viper / DeathAdder / Basilisk / 鍵盤）
- Sony PlayStation 手把（DualSense / DualShock 4 USB 與藍牙）
- 電競無線耳機（SteelSeries Arctis/Nova、HyperX Cloud II/Alpha/III、Corsair）
- ASUS ROG 與常見公版 2.4GHz 滑鼠（VGN / VXE / ATK / MCHOSE / Darmoshark / Dareu）
- 自訂 JSON 規則（%AppData%\TrayBattery\custom_protocols.json）

首次執行提醒（Windows SmartScreen）
------------------------------------
由於本程式為個人開發工具，尚未購買商用程式碼簽章憑證：
若首次開啟時 Windows 跳出「Windows 已保護您的電腦」藍色視窗，
請點選「其他資訊」→「仍要執行」即可正常使用。

使用方式
--------
1. 啟動後會常駐於螢幕右下角系統匣（通知區域）。
2. 左鍵點擊右下角圖示：開啟簡潔電量浮動面板（顯示目前電量與預估剩餘續航）。
3. 點擊面板右上角展開按鈕：開啟完整裝置視窗，可瀏覽電量、近 7 天電量趨勢、
   點擊頂部版本膠囊檢查 GitHub 新版本並一鍵靜默升級、點擊「+」手動添加電腦上
   連接的 USB 設備、原地點擊名稱直接改名，或對不需要的設備點右鍵刪除。
4. 右鍵點擊右下角圖示 →「設定」可單獨開關各品牌電量協定；「裝置診斷資訊」
   可一鍵匯出完整 VID/PID 與 HID 報告格式（.txt）。

設定與紀錄位置 / 移除方式
-------------------------
- 設定與自訂規則：%AppData%\TrayBattery\config.json / custom_protocols.json
- 本地電量紀錄：%AppData%\TrayBattery\history.json（自動僅保留近 7 天）
- 安裝版移除方式：從 Windows「設定 → 應用程式 → 已安裝的應用程式」中解除安裝 TrayBattery。
- 免安裝版移除方式：結束程式並取消「開機自動啟動」後刪除資料夾即可。

# 桌面電量小工具 (TrayBattery)

一款隱藏於 Windows 任務欄右下角（系統匣）的輕量級外設電量監控工具，無需安裝或開啟各品牌肥大的官方驅動，即可即時掌握滑鼠、鍵盤、無線耳機、遊戲手把與自訂 USB 裝置的電量狀態。

- **純淨輕量**：基於 Windows 內建 `.NET Framework 4.7.2` 與 WinForms 開發，**零外部 NuGet 相依套件**，編譯後僅單一 `.exe`（約 420 KB）。
- **免安裝官方驅動**：透過 Windows PnP、Bluetooth、HID Feature / Output / Input Report 與原廠公開／社群逆向協定直接讀取電量。

---

## 支援品牌與協定

| 品牌 / 類別 | 支援裝置與協定說明 |
| :--- | :--- |
| **藍牙通用裝置** | 支援多數透過 Windows 藍牙連線並回報系統電量的滑鼠、鍵盤、耳機 |
| **標準 USB HID** | 支援符合標準 HID Power Device / Battery System Descriptor 的外設 |
| **Logitech 羅技** | 支援 HID++ 2.0 協定（LIGHTSPEED 2.4G 接收器與 USB 有線連線自動智慧合併） |
| **Razer 雷蛇** | 支援多款 Viper / DeathAdder / Basilisk / Naga / Cobra / BlackWidow 等 2.4G 無線設備（90-byte Feature Report 含 CRC 校驗） |
| **Sony PlayStation** | 支援 DualSense / DualSense Edge / DualShock 4（USB 與藍牙唯讀解析電量與充電狀態） |
| **電競無線耳機** | 支援 SteelSeries Arctis / Nova、HyperX Cloud II / Alpha / III Wireless、Corsair Void / HS70 系列 |
| **ASUS ROG / 公版 2.4G** | 支援常見 ASUS ROG 無線滑鼠／鍵盤與 VGN / VXE / ATK / MCHOSE / Darmoshark / Dareu 等 2.4G 方案 |
| **自訂 JSON 規則** | 可透過 `%AppData%\TrayBattery\custom_protocols.json` 新增或擴充新裝置，免重新編譯 |
| **手動 USB 設備清單** | 可挑選任意接在電腦 USB 埠上的設備（含 XInput 遊戲手把或連線狀態監控）加入主頁面顯示 |

---

## 主要功能

- **系統匣單圖示／多圖示切換**：預設精簡單一圖示，點擊展開懸浮電量面板；亦可在設定切換多圖示或數字電量圖示。
- **簡約視覺化主視窗**：自動依滑鼠、鍵盤、耳機、手把、麥克風與 USB 接收器繪製向量圖示與品牌／充電狀態徽章。
- **本地 7 天電量紀錄與續航估算**：自動於本機 `%AppData%\TrayBattery\history.json` 記錄近 7 天電量變化，於主視窗繪製迷你趨勢圖並估算剩餘可使用時間。
- **順手操作**：左鍵點擊名稱即可原地改名（留空則維持不變）、右鍵選單快速刪除或隱藏裝置。
- **品牌協定獨立開關與一鍵匯出診斷報告**：可單獨關閉特定品牌協定避免與官方驅動衝突；「裝置診斷資訊」可列出所有 HID 介面的 `VID` / `PID` / `UsagePage` / 封包長度並匯出 `.txt` 報告。
- **低電量提醒與深淺主題**：支援深色、淺色與跟隨 Windows 系統主題，可自訂低電量通知門檻與開機自動啟動。
- **GitHub 一鍵檢查更新與靜默升級**：主視窗頂部版本膠囊可即時檢查 GitHub Releases 最新版本，下載時嚴格限制受信任的 GitHub HTTPS 來源並校驗檔案大小與 SHA-256 雜湊，支援安裝版與免安裝版自動靜默升級重啟。
- **高 DPI 螢幕適配（PerMonitorV2）**：全視窗與自繪向量圖示支援 125% / 150% / 200% 與跨螢幕動態縮放。

---

## 下載與安裝（一般使用者）

請前往 GitHub 本專案右側 **Releases** 頁面下載最新版：
1. **安裝精靈（推薦）**：下載 `TrayBattery-Setup-x.x.x.exe` 執行即可（無須系統管理員權限，自動建立捷徑與開機啟動選項）。
2. **綠色免安裝版**：下載 `TrayBattery-x.x.x-Portable.zip`，解壓縮至固定資料夾後直接執行 `TrayBattery.exe`。

> **首次開啟提示**：由於個人開發程式尚未購買商用程式碼簽章憑證，若 Windows SmartScreen 顯示「Windows 已保護您的電腦」，點擊「**其他資訊 → 仍要執行**」即可。

---

## 自行編譯與打包

### 環境需求
- Windows 10 (1803+) / Windows 11
- Visual Studio 2022（或 MSBuild Tools，需含 `.NET Framework 4.7.2` 開發套件）
- （選用）[Inno Setup 6](https://jrsoftware.org/isdl.php)（用於編譯 `.exe` 安裝精靈）

### 建置指令
```powershell
# 建置 Release 版本並自動打包 Portable ZIP 與 Inno Setup 安裝檔
powershell -ExecutionPolicy Bypass -File ".\Installer\Build-Installer.ps1"

# 執行無頭自動化單元測試（含編解碼器、歷史紀錄與 UI 繪製驗證）
.\bin\Release\TrayBattery.exe --self-test
```

---

## 專案結構

- `Models/`：設定結構（`AppConfig`）、裝置資訊、歷史紀錄與 JSON 規則模型
- `Native/`：Win32 P/Invoke 宣告（HID、SetupAPI、CfgMgr32、DWM、XInput）
- `Providers/`：各品牌與系統層電量探測器（共用 `HidProtocolHelper` 與 `PollScanCache`）
- `Services/`：背景輪詢排程（`BatteryMonitorService`）、設定讀寫、電量歷史、GitHub 自動更新（`UpdateService`）、開機啟動與主題管理
- `UI/`：系統匣控制、懸浮列表（`FlyoutForm`）、主面板（`DashboardForm`）、更新對話框（`UpdateDialogForm`）、設定、診斷與 USB 加入視窗
- `SelfTestRunner.cs`：獨立自動化回歸測試套件（由 `--self-test` 觸發）
- `Installer/`：Inno Setup 6 安裝腳本（`TrayBattery.iss`）、一鍵打包腳本（`Build-Installer.ps1`，自動讀取組件版號）與說明檔

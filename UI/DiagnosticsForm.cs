using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Native;
using TrayBattery.Providers;
using TrayBattery.Services;

namespace TrayBattery.UI
{
    public sealed class DiagnosticsForm : Form
    {
        private readonly BatteryMonitorService _monitor;
        private readonly ThemeService _themeService;
        private readonly Font _baseFont;
        private Font _monoFont;

        private TextBox _outputBox;
        private Button _rescanBtn;
        private Button _copyBtn;
        private Button _exportBtn;
        private Button _closeBtn;
        private Label _hintLabel;

        public DiagnosticsForm(BatteryMonitorService monitor, ThemeService themeService)
        {
            _monitor = monitor;
            _themeService = themeService;

            SuspendLayout();
            _baseFont = new Font("Microsoft JhengHei UI", 9.5f);
            Text = "TrayBattery 裝置診斷資訊";
            Width = 760;
            Height = 520;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(600, 380);
            Font = _baseFont;
            UiDrawingHelper.ApplyAppIcon(this);

            BuildLayout();
            UiDrawingHelper.EnableDpiScaling(this);
            ResumeLayout(false);
            PerformLayout();
            ApplyTheme();
            RunScanAsync();
        }

        private void BuildLayout()
        {
            _hintLabel = new Label
            {
                Text = "列出系統目前偵測到的藍牙與 USB HID 外設（含 VID / PID 與 UsagePage），可供日後擴充特定 2.4GHz 協定參考：",
                Location = new Point(14, 12),
                Width = 716,
                Height = 24,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            _monoFont = new Font("Consolas", 9.5f);
            _outputBox = new TextBox
            {
                Location = new Point(14, 42),
                Width = 716,
                Height = 382,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = _monoFont,
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
            };

            _rescanBtn = new Button
            {
                Text = "重新掃描",
                Location = new Point(14, 436),
                Width = 100,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _rescanBtn.FlatAppearance.BorderSize = 0;
            _rescanBtn.Click += (s, e) => RunScanAsync();

            _copyBtn = new Button
            {
                Text = "複製全部資訊",
                Location = new Point(124, 436),
                Width = 120,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _copyBtn.FlatAppearance.BorderSize = 0;
            _copyBtn.Click += (s, e) =>
            {
                if (!string.IsNullOrEmpty(_outputBox.Text))
                {
                    try
                    {
                        Clipboard.SetText(_outputBox.Text);
                        _copyBtn.Text = "已複製！";
                    }
                    catch
                    {
                        _copyBtn.Text = "複製失敗";
                    }
                }
            };

            _exportBtn = new Button
            {
                Text = "匯出報告 (.txt)",
                Location = new Point(254, 436),
                Width = 132,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Left
            };
            _exportBtn.FlatAppearance.BorderSize = 0;
            _exportBtn.Click += OnExportClicked;

            _closeBtn = new Button
            {
                Text = "關閉",
                Location = new Point(642, 436),
                Width = 88,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            _closeBtn.FlatAppearance.BorderSize = 0;
            _closeBtn.Click += (s, e) => Close();

            Controls.Add(_hintLabel);
            Controls.Add(_outputBox);
            Controls.Add(_rescanBtn);
            Controls.Add(_copyBtn);
            Controls.Add(_exportBtn);
            Controls.Add(_closeBtn);
            CancelButton = _closeBtn;
        }

        public void ApplyTheme()
        {
            ThemePalette palette = _themeService.GetFlyoutPalette(_monitor.GetConfigSnapshot().FlyoutTheme);
            BackColor = palette.WindowBackground;
            ForeColor = palette.PrimaryText;
            _hintLabel.ForeColor = palette.SecondaryText;
            _outputBox.BackColor = palette.CardBackground;
            _outputBox.ForeColor = palette.PrimaryText;

            foreach (Button btn in new[] { _rescanBtn, _copyBtn, _exportBtn, _closeBtn })
            {
                btn.BackColor = palette.ButtonBackground;
                btn.ForeColor = palette.PrimaryText;
            }

            UiDrawingHelper.ApplyDwmDarkAndCorners(Handle, palette.IsDarkApp, roundedCorners: false);
            Invalidate(true);
        }

        private void RunScanAsync()
        {
            _rescanBtn.Enabled = false;
            _copyBtn.Text = "複製全部資訊";
            _outputBox.Text = "正在掃描藍牙與 USB HID 裝置，請稍候...";

            ThreadPool.QueueUserWorkItem(_ =>
            {
                string report;
                try
                {
                    List<DiagnosticDeviceEntry> entries = _monitor.CollectAllDiagnostics();
                    AppConfig cfg = _monitor.GetConfigSnapshot();
                    string rulesPath = CustomHidRuleProvider.GetDefaultRulesPath();
                    int ruleCount = new CustomHidRuleProvider(rulesPath).GetLoadedRuleCount();

                    var sb = new StringBuilder();
                    sb.AppendLine("TrayBattery 裝置診斷報告 (" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + ")");
                    sb.AppendFormat("品牌協定狀態: 羅技={0} | Razer={1} | Sony={2} | 電競耳機={3} | ROG/2.4G={4} | JSON規則={5} ({6} 條)",
                        cfg.IsProviderEnabled("logitech") ? "開" : "關",
                        cfg.IsProviderEnabled("razer") ? "開" : "關",
                        cfg.IsProviderEnabled("sony") ? "開" : "關",
                        cfg.IsProviderEnabled("headset") ? "開" : "關",
                        cfg.IsProviderEnabled("vendor_wireless") ? "開" : "關",
                        cfg.IsProviderEnabled("custom_hid") ? "開" : "關",
                        ruleCount).AppendLine();
                    sb.AppendLine("自訂規則路徑: " + rulesPath);
                    sb.AppendLine(new string('=', 88));

                    if (entries.Count == 0)
                    {
                        sb.AppendLine("未偵測到任何藍牙或 USB HID 裝置。");
                    }
                    else
                    {
                        foreach (var item in entries)
                        {
                            sb.AppendFormat("[{0}] {1}", item.Source, item.Name).AppendLine();
                            sb.AppendFormat("    VID={0}  PID={1}  UsagePage={2}  Usage={3}",
                                item.VendorId, item.ProductId, item.UsagePage, item.Usage).AppendLine();
                            sb.AppendFormat("    電量狀態: {0} | 細節: {1}",
                                item.BatteryNote, item.Details).AppendLine();
                            sb.AppendLine();
                        }
                    }

                    report = sb.ToString();
                }
                catch (Exception ex)
                {
                    report = "掃描裝置診斷資訊時發生錯誤：" + ex.Message;
                }

                if (!IsDisposed && IsHandleCreated)
                {
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (!IsDisposed)
                            {
                                _outputBox.Text = report;
                                _rescanBtn.Enabled = true;
                            }
                        }));
                    }
                    catch
                    {
                        // Ignore if form closed during scan
                    }
                }
            });
        }

        private void OnExportClicked(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_outputBox.Text)) return;

            using (var dlg = new SaveFileDialog())
            {
                dlg.Title = "匯出 TrayBattery 裝置診斷報告";
                dlg.Filter = "文字檔 (*.txt)|*.txt|所有檔案 (*.*)|*.*";
                dlg.FileName = "TrayBattery-Diagnostics-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    try
                    {
                        File.WriteAllText(dlg.FileName, _outputBox.Text, new UTF8Encoding(true));
                        _exportBtn.Text = "已匯出！";
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show(this, "匯出失敗：" + ex.Message, "TrayBattery", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _baseFont?.Dispose();
                _monoFont?.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using TrayBattery.Models;
using TrayBattery.Providers;
using TrayBattery.Services;
using TrayBattery.UI;

namespace TrayBattery
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool isSelfTest = false;
            bool isDemo = false;
            string selfTestLogPath = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        isSelfTest = true;
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            selfTestLogPath = args[i + 1];
                            i++;
                        }
                    }
                    else if (string.Equals(args[i], "--demo", StringComparison.OrdinalIgnoreCase))
                    {
                        isDemo = true;
                    }
                }
            }

            if (isSelfTest)
            {
                return RunSelfTest(selfTestLogPath);
            }

            bool createdNew;
            using (var singleInstanceMutex = new Mutex(true, @"Local\TrayBattery_SingleInstance_Mutex", out createdNew))
            {
                if (!createdNew)
                {
                    return 0;
                }

                var configService = new ConfigService();
                using (var themeService = new ThemeService())
                using (var monitorService = new BatteryMonitorService(configService, isDemo))
                using (var context = new TrayApplicationContext(monitorService, themeService))
                {
                    Application.Run(context);
                }
            }

            return 0;
        }

        private static int RunSelfTest(string logPath)
        {
            var sb = new StringBuilder();
            bool passed = true;

            Action<string, Action> check = (label, action) =>
            {
                try
                {
                    action();
                    sb.AppendLine("[PASS] " + label);
                }
                catch (Exception ex)
                {
                    passed = false;
                    sb.AppendLine("[FAIL] " + label + " -> " + ex);
                }
            };

            string tempConfigPath = Path.Combine(Path.GetTempPath(), "traybattery_selftest_" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                check("ConfigService roundtrip and v1->v2 migration", () =>
                {
                    var svc = new ConfigService(tempConfigPath);

                    // Verify v1 JSON without ConfigVersion migrates cleanly to single-icon dark defaults
                    File.WriteAllText(tempConfigPath, "{\"MultiIconMode\":true,\"PollIntervalSeconds\":180}", Encoding.UTF8);
                    var migrated = svc.Load();
                    if (migrated.ConfigVersion != 2 || migrated.MultiIconMode || migrated.UseNumericTrayIcon || migrated.FlyoutTheme != "Dark")
                        throw new InvalidOperationException("v1->v2 config migration mismatch.");

                    var cfg = new AppConfig
                    {
                        MultiIconMode = true,
                        UseNumericTrayIcon = true,
                        FlyoutTheme = "Light",
                        PollIntervalSeconds = 300,
                        LowBatteryThreshold = 15,
                        PinnedDeviceId = "bt:test"
                    };
                    cfg.CustomNames["bt:test"] = "測試滑鼠";
                    cfg.SetHidden("hid:1234:5678", true);
                    svc.Save(cfg);

                    var loaded = svc.Load();
                    if (!loaded.MultiIconMode || !loaded.UseNumericTrayIcon || loaded.FlyoutTheme != "Light" || loaded.PollIntervalSeconds != 300 || loaded.LowBatteryThreshold != 15)
                        throw new InvalidOperationException("Numeric/bool config mismatch.");
                    if (loaded.CustomNames["bt:test"] != "測試滑鼠" || !loaded.IsHidden("hid:1234:5678"))
                        throw new InvalidOperationException("Dictionary/List config mismatch.");

                    // Verify atomic overwrite on existing file & CloneSnapshot isolation
                    var clone = loaded.CloneSnapshot();
                    clone.CustomNames["bt:test"] = "修改後";
                    clone.SetHidden("hid:new", true);
                    if (loaded.CustomNames["bt:test"] != "測試滑鼠" || loaded.IsHidden("hid:new"))
                        throw new InvalidOperationException("CloneSnapshot shared mutable state with original.");

                    svc.Save(clone);
                    var reloaded = svc.Load();
                    if (reloaded.CustomNames["bt:test"] != "修改後" || !reloaded.IsHidden("hid:new"))
                        throw new InvalidOperationException("Atomic overwrite failed.");
                });

                check("TrayIconRenderer numeric & compact icons across all states and themes", () =>
                {
                    int?[] levels = { null, 0, 15, 50, 100 };
                    bool[] themes = { true, false };
                    foreach (bool dark in themes)
                    {
                        foreach (int? lvl in levels)
                        {
                            using (Icon i1 = TrayIconRenderer.RenderBatteryIcon(lvl, false, false, 20, dark))
                            using (Icon i2 = TrayIconRenderer.RenderBatteryIcon(lvl, true, false, 20, dark))
                            using (Icon i3 = TrayIconRenderer.RenderBatteryIcon(lvl, false, true, 20, dark))
                            using (Icon c1 = TrayIconRenderer.RenderCompactStatusIcon(lvl, false, false, false, 20, dark))
                            using (Icon c2 = TrayIconRenderer.RenderCompactStatusIcon(lvl, true, true, false, 20, dark))
                            using (Icon c3 = TrayIconRenderer.RenderCompactStatusIcon(lvl, false, false, true, 20, dark))
                            {
                                if (i1.Width <= 0 || i2.Width <= 0 || i3.Width <= 0 || c1.Width <= 0 || c2.Width <= 0 || c3.Width <= 0)
                                    throw new InvalidOperationException("Rendered icon has invalid dimensions.");
                            }
                        }
                    }
                });

                check("BluetoothBatteryProvider scan", () =>
                {
                    var bt = new BluetoothBatteryProvider();
                    IList<DeviceBatteryInfo> devs = bt.QueryDevices();
                    IList<DiagnosticDeviceEntry> diag = bt.CollectDiagnostics();
                    sb.AppendLine("       Bluetooth batteries=" + devs.Count + ", diagnostics=" + diag.Count);
                });

                check("StandardHidBatteryProvider scan", () =>
                {
                    var hid = new StandardHidBatteryProvider();
                    IList<DeviceBatteryInfo> devs = hid.QueryDevices();
                    IList<DiagnosticDeviceEntry> diag = hid.CollectDiagnostics();
                    sb.AppendLine("       Standard HID batteries=" + devs.Count + ", diagnostics=" + diag.Count);
                });

                check("LogitechHidppProvider scan", () =>
                {
                    var logi = new LogitechHidppProvider();
                    IList<DeviceBatteryInfo> devs = logi.QueryDevices();
                    IList<DiagnosticDeviceEntry> diag = logi.CollectDiagnostics();
                    sb.AppendLine("       Logitech HID++ batteries=" + devs.Count + ", diagnostics=" + diag.Count);
                });

                check("UsbDeviceScanner & ManualUsbDevice lifecycle", () =>
                {
                    var usbList = UsbDeviceScanner.ScanConnectedUsbDevices();
                    sb.AppendLine("       Physical USB devices detected=" + usbList.Count);
                    for (int i = 0; i < Math.Min(5, usbList.Count); i++)
                    {
                        sb.AppendLine("         - " + usbList[i].DisplayName + " (" + usbList[i].VendorId.ToString("X4") + ":" + usbList[i].ProductId.ToString("X4") + ")");
                    }

                    var svc = new ConfigService(tempConfigPath);
                    using (var theme = new ThemeService())
                    using (var monitor = new BatteryMonitorService(svc, true))
                    using (var addForm = new AddDeviceForm(monitor, theme))
                    {
                        var manualEntry = new ManualUsbDeviceEntry
                        {
                            Id = "manual-usb:03F0:089D:test",
                            VendorId = 0x03F0,
                            ProductId = 0x089D,
                            InstanceId = "USB\\VID_03F0&PID_089D\\TEST",
                            DefaultName = "HyperX Cloud III",
                            Category = DeviceCategory.Headset
                        };
                        monitor.AddManualUsbDevice(manualEntry, "我的耳機");
                        var snap = monitor.GetConfigSnapshot();
                        if (snap.ManualUsbDevices.Count != 1 || snap.CustomNames["manual-usb:03F0:089D:test"] != "我的耳機")
                            throw new InvalidOperationException("AddManualUsbDevice failed.");

                        monitor.RemoveManualUsbDevice("manual-usb:03F0:089D:test");
                        if (monitor.GetConfigSnapshot().ManualUsbDevices.Count != 0)
                            throw new InvalidOperationException("RemoveManualUsbDevice failed.");
                    }
                });

                check("Smart USB/2.4G merge, DashboardForm, FlyoutForm, SettingsForm & Monitor", () =>
                {
                    File.Delete(tempConfigPath);
                    var svc = new ConfigService(tempConfigPath);
                    using (var theme = new ThemeService())
                    using (var monitor = new BatteryMonitorService(svc, true))
                    using (var flyout = new FlyoutForm(monitor, theme, () => { }, () => { }, () => { }, () => { }, () => { }))
                    using (var dashboard = new DashboardForm(monitor, theme, () => { }, () => { }, () => { }))
                    using (var settings = new SettingsForm(monitor, theme))
                    using (var menu = new ContextMenuStrip())
                    {
                        var sim = new SimulatedBatteryProvider().QueryDevices();
                        if (sim.Count == 0 || sim[0].DefaultName != "PRO X2 SUPERSTRIKE-USB")
                            throw new InvalidOperationException("Simulated USB naming mismatch.");

                        bool observedNotRefreshing = false;
                        using (var done = new ManualResetEventSlim(false))
                        {
                            monitor.DevicesUpdated += (s, e) =>
                            {
                                observedNotRefreshing = !monitor.IsRefreshing;
                                done.Set();
                            };
                            monitor.RefreshNowAsync();
                            if (!done.Wait(5000))
                                throw new InvalidOperationException("Timed out waiting for DevicesUpdated.");
                        }
                        if (!observedNotRefreshing)
                            throw new InvalidOperationException("IsRefreshing was still true inside DevicesUpdated.");

                        var merged = monitor.GetMergedVisibleDevicesSnapshot();
                        int usbCount = 0;
                        int wirelessCount = 0;
                        foreach (var d in merged)
                        {
                            if (d.DefaultName == "PRO X2 SUPERSTRIKE-USB") usbCount++;
                            if (d.DefaultName == "PRO X2 SUPERSTRIKE") wirelessCount++;
                        }
                        if (usbCount != 1 || wirelessCount != 0)
                            throw new InvalidOperationException("Smart USB/2.4G merge failed (usb=" + usbCount + ", wireless=" + wirelessCount + ").");

                        menu.Items.Add("測試項目");
                        ModernMenuRenderer.ApplyTo(menu, theme.GetFlyoutPalette("Dark"), true);

                        flyout.RefreshDevices();
                        flyout.RefreshDevices();
                        dashboard.RefreshData();
                        if (flyout.Width <= 0 || dashboard.Width <= 0 || settings.Width <= 0)
                            throw new InvalidOperationException("Form dimensions invalid.");

                        // Verify DashboardForm top-bar buttons are positioned inside its width (not off-screen)
                        foreach (Control topChild in dashboard.Controls)
                        {
                            if (topChild is Panel && topChild.Dock == DockStyle.Top)
                            {
                                foreach (Control btn in topChild.Controls)
                                {
                                    if (btn.Right > dashboard.Width || btn.Left < 0)
                                        throw new InvalidOperationException("Dashboard top-bar button positioned out of bounds: " + btn.Bounds);
                                }
                            }
                        }
                    }
                });

                check("PollScanCache scope & reference reuse", () =>
                {
                    if (PollScanCache.HasActiveScope)
                        throw new InvalidOperationException("PollScanCache scope should not be active initially.");

                    using (PollScanCache.BeginScope())
                    {
                        if (!PollScanCache.HasActiveScope)
                            throw new InvalidOperationException("PollScanCache scope should be active inside BeginScope.");

                        char[] first = PollScanCache.GetPresentDeviceIdList();
                        char[] second = PollScanCache.GetPresentDeviceIdList();
                        if (!object.ReferenceEquals(first, second))
                            throw new InvalidOperationException("PollScanCache did not reuse the cached present device ID array.");
                    }

                    if (PollScanCache.HasActiveScope)
                        throw new InvalidOperationException("PollScanCache scope did not deactivate after Dispose.");
                });

                check("SonyGamepadProvider DualSense & DS4 packet parsers", () =>
                {
                    int pct;
                    bool chg;
                    bool bt;

                    byte[] dsUsb = new byte[64];
                    dsUsb[0] = 0x01;
                    dsUsb[53] = 0x07; // Discharging level 7 -> 75%
                    if (!SonyGamepadProvider.TryParseDualSenseReport(dsUsb, dsUsb.Length, out pct, out chg, out bt) || pct != 75 || chg || bt)
                        throw new InvalidOperationException("DualSense USB discharging parse failed.");

                    byte[] dsBt = new byte[78];
                    dsBt[0] = 0x31;
                    dsBt[54] = 0x15; // Charging level 5 -> 55%
                    if (!SonyGamepadProvider.TryParseDualSenseReport(dsBt, dsBt.Length, out pct, out chg, out bt) || pct != 55 || !chg || !bt)
                        throw new InvalidOperationException("DualSense BT charging parse failed.");

                    dsBt[54] = 0x2F; // Full -> 100%, charging
                    if (!SonyGamepadProvider.TryParseDualSenseReport(dsBt, dsBt.Length, out pct, out chg, out bt) || pct != 100 || !chg)
                        throw new InvalidOperationException("DualSense full charge parse failed.");

                    byte[] ds4Usb = new byte[64];
                    ds4Usb[0] = 0x01;
                    ds4Usb[30] = 0x1A; // Cable + level 10 -> 100%
                    if (!SonyGamepadProvider.TryParseDualShock4Report(ds4Usb, ds4Usb.Length, out pct, out chg, out bt) || pct != 100 || !chg || bt)
                        throw new InvalidOperationException("DualShock 4 USB cable parse failed.");

                    byte[] ds4Bt = new byte[78];
                    ds4Bt[0] = 0x11;
                    ds4Bt[32] = 0x06; // Wireless level 6 -> 65%
                    if (!SonyGamepadProvider.TryParseDualShock4Report(ds4Bt, ds4Bt.Length, out pct, out chg, out bt) || pct != 65 || chg || !bt)
                        throw new InvalidOperationException("DualShock 4 BT parse failed.");
                });

                check("RazerHidProvider 90-byte CRC & battery/charging parsers", () =>
                {
                    byte[] req = RazerHidProvider.BuildRazerReport(0x1F, 0x07, 0x80, 0x02);
                    if (req.Length != 91 || !RazerHidProvider.VerifyCrc(req))
                        throw new InvalidOperationException("Razer request CRC invalid.");

                    byte[] batResp = RazerHidProvider.BuildRazerReport(0x1F, 0x07, 0x80, 0x02);
                    batResp[1] = 0x02;
                    batResp[10] = 204; // ~80%
                    batResp[89] = RazerHidProvider.CalculateCrc(batResp);
                    int pct;
                    if (!RazerHidProvider.TryParseBatteryResponse(batResp, out pct) || pct != 80)
                        throw new InvalidOperationException("Razer battery parse mismatch: " + pct);

                    byte[] chgResp = RazerHidProvider.BuildRazerReport(0x1F, 0x07, 0x84, 0x02);
                    chgResp[1] = 0x02;
                    chgResp[10] = 0x01;
                    chgResp[89] = RazerHidProvider.CalculateCrc(chgResp);
                    bool chg;
                    if (!RazerHidProvider.TryParseChargingResponse(chgResp, out chg) || !chg)
                        throw new InvalidOperationException("Razer charging parse mismatch.");

                    batResp[89] ^= 0xFF; // Corrupt CRC
                    if (RazerHidProvider.TryParseBatteryResponse(batResp, out pct))
                        throw new InvalidOperationException("Corrupted Razer CRC was not rejected.");
                });

                check("GamingHeadsetProvider multi-brand packet parsers", () =>
                {
                    int pct;
                    bool chg;

                    if (!GamingHeadsetProvider.TryParseSteelSeriesArctisClassic(new byte[] { 0x06, 0x18, 82, 0x00 }, 4, out pct, out chg) || pct != 82 || chg)
                        throw new InvalidOperationException("SteelSeries Arctis Classic parse failed.");

                    if (!GamingHeadsetProvider.TryParseSteelSeriesNova7(new byte[] { 0xB0, 0x01, 0x03, 0x00 }, 4, out pct, out chg) || pct != 75 || !chg)
                        throw new InvalidOperationException("SteelSeries Nova 7 parse failed.");

                    byte[] cloud2 = new byte[] { 0x06, 0xFF, 0xBB, 0x02, 0x00, 0x00, 0x00, 64 };
                    if (!GamingHeadsetProvider.TryParseHyperXCloud2(cloud2, cloud2.Length, out pct, out chg) || pct != 64 || chg)
                        throw new InvalidOperationException("HyperX Cloud II parse failed.");

                    if (!GamingHeadsetProvider.TryParseHyperXCloudAlpha(new byte[] { 0x21, 0xBB, 0x0B, 91 }, 4, out pct, out chg) || pct != 91 || chg)
                        throw new InvalidOperationException("HyperX Cloud Alpha parse failed.");

                    if (!GamingHeadsetProvider.TryParseHyperXCloud3(new byte[] { 0x66, 0x89, 0x00, 0x01, 55 }, 5, out pct, out chg) || pct != 55 || !chg)
                        throw new InvalidOperationException("HyperX Cloud III Wireless parse failed.");

                    if (!GamingHeadsetProvider.TryParseCorsairVoid(new byte[] { 0x64, 0x00, 0xBD, 0x00, 0x04 }, 5, out pct, out chg) || pct != 61 || !chg)
                        throw new InvalidOperationException("Corsair Void parse failed.");
                });

                check("CustomHidRuleProvider JSON roundtrip & evaluator", () =>
                {
                    string tempRulesPath = Path.Combine(Path.GetTempPath(), "traybattery_rules_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var file = new CustomHidProtocolRuleFile();
                        file.Rules.Add(new CustomHidProtocolRule
                        {
                            Name = "Test Mouse 2.4G",
                            VendorIdHex = "0x3554",
                            ProductIdHex = "0xF501",
                            UsagePageHex = "0xFF00",
                            Transport = "Feature",
                            RequestHex = "08 04 00 00",
                            ExpectedHeaderHex = "08 04",
                            BatteryByteIndex = 4,
                            BatteryMaskHex = "7F",
                            BatteryMaxValue = 100,
                            ChargingByteIndex = 5,
                            ChargingBitMaskHex = "02",
                            Enabled = true
                        });
                        CustomHidRuleProvider.SaveRules(tempRulesPath, file);

                        var provider = new CustomHidRuleProvider(tempRulesPath);
                        var loaded = provider.LoadRules();
                        if (loaded.Count != 1 || loaded[0].Name != "Test Mouse 2.4G")
                            throw new InvalidOperationException("JSON rules roundtrip mismatch.");

                        int pct;
                        bool chg;
                        byte[] okPacket = new byte[] { 0x08, 0x04, 0x00, 0x00, 0xC8, 0x02 }; // 0xC8 & 0x7F = 72%, charging bit 0x02 set
                        if (!CustomHidRuleProvider.TryEvaluateRuleResponse(loaded[0], okPacket, okPacket.Length, out pct, out chg) || pct != 72 || !chg)
                            throw new InvalidOperationException("JSON rule evaluation failed (pct=" + pct + ", chg=" + chg + ").");

                        byte[] badHeader = new byte[] { 0x08, 0x99, 0x00, 0x00, 0x50, 0x00 };
                        if (CustomHidRuleProvider.TryEvaluateRuleResponse(loaded[0], badHeader, badHeader.Length, out pct, out chg))
                            throw new InvalidOperationException("JSON rule accepted mismatched header.");
                    }
                    finally
                    {
                        if (File.Exists(tempRulesPath)) File.Delete(tempRulesPath);
                    }
                });

                check("AppConfig DisabledProviders, SettingsForm & DiagnosticsForm layout", () =>
                {
                    File.Delete(tempConfigPath);
                    var svc = new ConfigService(tempConfigPath);
                    var cfg = svc.Load();
                    cfg.SetProviderEnabled("razer", false);
                    cfg.SetProviderEnabled("sony", true);
                    svc.Save(cfg);

                    var reloaded = svc.Load();
                    if (reloaded.IsProviderEnabled("razer") || !reloaded.IsProviderEnabled("sony") || !reloaded.IsProviderEnabled("headset"))
                        throw new InvalidOperationException("DisabledProviders persistence failed.");

                    using (var theme = new ThemeService())
                    using (var monitor = new BatteryMonitorService(svc, true))
                    using (var settings = new SettingsForm(monitor, theme))
                    using (var diag = new DiagnosticsForm(monitor, theme))
                    {
                        if (settings.Height < 640 || diag.Width < 600)
                            throw new InvalidOperationException("SettingsForm or DiagnosticsForm size invalid.");
                    }
                });

                check("VendorWirelessProvider ASUS ROG & Compx 2.4G parsers", () =>
                {
                    int pct;
                    bool chg;

                    byte[] rogDischarging = new byte[] { 0x12, 0x07, 0x00, 68 };
                    if (!VendorWirelessProvider.TryParseAsusRogBattery(rogDischarging, rogDischarging.Length, out pct, out chg) || pct != 68 || chg)
                        throw new InvalidOperationException("ASUS ROG discharging parse failed.");

                    byte[] rogWithReportId = new byte[] { 0x00, 0x12, 0x07, 0x01, 45 };
                    if (!VendorWirelessProvider.TryParseAsusRogBattery(rogWithReportId, rogWithReportId.Length, out pct, out chg) || pct != 45 || !chg)
                        throw new InvalidOperationException("ASUS ROG charging parse failed.");

                    byte[] rogSleeping = new byte[] { 0x12, 0x07, 0x00, 0x00 };
                    if (VendorWirelessProvider.TryParseAsusRogBattery(rogSleeping, rogSleeping.Length, out pct, out chg))
                        throw new InvalidOperationException("ASUS ROG sleeping zero reading was not ignored.");

                    byte[] compxReq = VendorWirelessProvider.BuildCompxBatteryRequest();
                    if (compxReq.Length != 17 || compxReq[0] != 0x08 || compxReq[1] != 0x04 || compxReq[16] != VendorWirelessProvider.CalculateCompxChecksum(compxReq))
                        throw new InvalidOperationException("Compx request packet or checksum invalid.");

                    byte[] compxResp = new byte[17];
                    compxResp[0] = 0x08;
                    compxResp[1] = 0x04;
                    compxResp[6] = 84;
                    compxResp[7] = 0x00;
                    if (!VendorWirelessProvider.TryParseCompxBattery(compxResp, compxResp.Length, out pct, out chg) || pct != 84 || chg)
                        throw new InvalidOperationException("Compx discharging parse failed.");

                    compxResp[6] = 90;
                    compxResp[7] = 0x01;
                    if (!VendorWirelessProvider.TryParseCompxBattery(compxResp, compxResp.Length, out pct, out chg) || pct != 90 || !chg)
                        throw new InvalidOperationException("Compx charging parse failed.");
                });

                check("BatteryHistoryService recording, pruning, and remaining-time estimation", () =>
                {
                    string tempHistoryPath = Path.Combine(Path.GetTempPath(), "traybattery_hist_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var hist = new BatteryHistoryService(tempHistoryPath);
                        DateTime nowUtc = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
                        string devId = "test:mouse:1";

                        var samples = new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = devId, DefaultName = "Mouse", BatteryPercent = 90, IsCharging = false }
                        };
                        hist.RecordSamples(samples, nowUtc.AddDays(-9)); // Should be pruned later
                        hist.RecordSamples(samples, nowUtc.AddHours(-6)); // 90% at -6h

                        // Same value 2 min later should not duplicate
                        hist.RecordSamples(samples, nowUtc.AddHours(-6).AddMinutes(2));
                        if (hist.GetRecentSamples(devId).Count != 1)
                            throw new InvalidOperationException("Duplicate or stale history sample was not handled.");

                        samples[0].BatteryPercent = 78; // Dropped 12% in 6h => 2%/h => 39h left
                        hist.RecordSamples(samples, nowUtc);

                        // Persist & reload from disk
                        var reloaded = new BatteryHistoryService(tempHistoryPath);
                        var recent = reloaded.GetRecentSamples(devId);
                        if (recent.Count != 2)
                            throw new InvalidOperationException("History persistence/pruning mismatch: " + recent.Count);

                        TimeSpan? est = reloaded.EstimateRemainingTime(devId, samples[0], nowUtc);
                        if (!est.HasValue || est.Value.TotalHours < 37.0 || est.Value.TotalHours > 41.0)
                            throw new InvalidOperationException("Remaining-time estimate out of expected range: " + est);

                        string formatted = BatteryHistoryService.FormatRemainingTime(est);
                        if (string.IsNullOrEmpty(formatted) || !formatted.StartsWith("約剩", StringComparison.Ordinal))
                            throw new InvalidOperationException("Formatted remaining time invalid: " + formatted);

                        // Charging state must suppress estimate
                        samples[0].IsCharging = true;
                        if (reloaded.EstimateRemainingTime(devId, samples[0], nowUtc).HasValue)
                            throw new InvalidOperationException("Charging device returned a remaining-time estimate.");
                    }
                    finally
                    {
                        if (File.Exists(tempHistoryPath)) File.Delete(tempHistoryPath);
                        string tmpFile = tempHistoryPath + ".tmp";
                        if (File.Exists(tmpFile)) File.Delete(tmpFile);
                    }
                });

                check("DashboardForm & FlyoutForm v1.1.0 paint & sparkline smoke test", () =>
                {
                    File.Delete(tempConfigPath);
                    var svc = new ConfigService(tempConfigPath);
                    using (var theme = new ThemeService())
                    using (var monitor = new BatteryMonitorService(svc, true))
                    using (var dashboard = new DashboardForm(monitor, theme, () => { }, () => { }, () => { }))
                    using (var flyout = new FlyoutForm(monitor, theme, () => { }, () => { }, () => { }, () => { }, () => { }))
                    {
                        dashboard.RefreshData();
                        flyout.RefreshDevices();
                        using (var bmp = new Bitmap(Math.Max(1, dashboard.Width), Math.Max(1, dashboard.Height)))
                        {
                            dashboard.DrawToBitmap(bmp, new Rectangle(0, 0, dashboard.Width, dashboard.Height));
                        }
                        if (dashboard.Height < 580)
                            throw new InvalidOperationException("DashboardForm v1.1.0 height unexpected: " + dashboard.Height);
                    }
                });

                check("Review regressions: report sizing, JSON syntax diag, clock isolation & wired merge", () =>
                {
                    // 1. Headset request length bounds
                    if (GamingHeadsetProvider.BuildProbeRequest(GamingHeadsetProvider.HeadsetProtocolKind.HyperXCloud2, 3) != null)
                        throw new InvalidOperationException("BuildProbeRequest should return null when report length is too small.");
                    byte[] exactReq = GamingHeadsetProvider.BuildProbeRequest(GamingHeadsetProvider.HeadsetProtocolKind.HyperXCloud2, 20);
                    if (exactReq == null || exactReq.Length != 20)
                        throw new InvalidOperationException("BuildProbeRequest did not honor exact OutputReportLength.");
                    if (!GamingHeadsetProvider.MatchesHeadsetResponse(GamingHeadsetProvider.HeadsetProtocolKind.HyperXCloud2, new byte[] { 0x06, 0xFF, 0xBB, 0x02, 0x00, 0x00, 0x00, 50 }, 8))
                        throw new InvalidOperationException("MatchesHeadsetResponse failed on valid HyperX Cloud II frame.");

                    // 2. Malformed JSON surfaces diagnostic note
                    string badJsonPath = Path.Combine(Path.GetTempPath(), "traybattery_badjson_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        File.WriteAllText(badJsonPath, "{ invalid json", Encoding.UTF8);
                        var customProv = new CustomHidRuleProvider(badJsonPath);
                        var diags = customProv.CollectDiagnostics();
                        if (diags.Count == 0 || !diags[0].BatteryNote.Contains("JSON 解析失敗"))
                            throw new InvalidOperationException("Malformed JSON did not report diagnostic error.");
                    }
                    finally
                    {
                        if (File.Exists(badJsonPath)) File.Delete(badJsonPath);
                    }

                    // 3. RecordSamples keeps per-device timestamp clamping isolated
                    string histPath = Path.Combine(Path.GetTempPath(), "traybattery_iso_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var hist = new BatteryHistoryService(histPath);
                        DateTime future = new DateTime(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
                        DateTime present = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
                        hist.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "iso:A", DefaultName = "A", BatteryPercent = 80, IsCharging = false }
                        }, future);
                        hist.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "iso:A", DefaultName = "A", BatteryPercent = 79, IsCharging = false },
                            new DeviceBatteryInfo { Id = "iso:B", DefaultName = "B", BatteryPercent = 70, IsCharging = false }
                        }, present);
                        var bSamples = hist.GetRecentSamples("iso:B");
                        if (bSamples.Count != 1 || bSamples[0].UnixSeconds != BatteryHistoryService.ToUnixSeconds(present))
                            throw new InvalidOperationException("Future sample on device A polluted device B timestamp.");
                    }
                    finally
                    {
                        if (File.Exists(histPath)) File.Delete(histPath);
                        if (File.Exists(histPath + ".tmp")) File.Delete(histPath + ".tmp");
                    }

                    // 4. Smart base-name normalization strips (Wired) and -USB
                    if (BatteryMonitorService.NormalizeDeviceBaseName("Razer Viper V3 Pro (Wired)") != "Razer Viper V3 Pro" ||
                        BatteryMonitorService.NormalizeDeviceBaseName("PRO X2-USB") != "PRO X2")
                    {
                        throw new InvalidOperationException("NormalizeDeviceBaseName regression check failed.");
                    }
                });
            }
            finally
            {
                if (File.Exists(tempConfigPath))
                {
                    File.Delete(tempConfigPath);
                }
            }

            string output = sb.ToString();
            Console.WriteLine(output);
            if (!string.IsNullOrWhiteSpace(logPath))
            {
                File.WriteAllText(logPath, output, Encoding.UTF8);
            }

            return passed ? 0 : 1;
        }
    }
}

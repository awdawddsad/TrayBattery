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
    internal static class SelfTestRunner
    {
        public static int Run(string logPath)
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

                check("UpdateService JSON parsing, security validation, integrity & UpdateDialogForm", () =>
                {
                    Version v;
                    if (!UpdateService.TryParseVersion("v1.2.0", out v) || v != new Version(1, 2, 0))
                        throw new InvalidOperationException("TryParseVersion failed for v1.2.0.");
                    if (!UpdateService.TryParseVersion("1.1.0.0", out v) || v != new Version(1, 1, 0))
                        throw new InvalidOperationException("TryParseVersion failed for 1.1.0.0.");
                    if (!UpdateService.TryParseVersion("v2.0.1-rc1", out v) || v != new Version(2, 0, 1))
                        throw new InvalidOperationException("TryParseVersion failed for v2.0.1-rc1.");

                    string fakeSha = new string('a', 64);
                    string releaseJson =
                        "{\"tag_name\":\"v1.2.0\",\"name\":\"TrayBattery v1.2.0\",\"body\":\"新增檢查更新功能\",\"html_url\":\"https://github.com/awdawddsad/TrayBattery/releases/tag/v1.2.0\",\"draft\":false,\"prerelease\":false," +
                        "\"assets\":[{\"name\":\"TrayBattery-Setup-1.2.0.exe\",\"browser_download_url\":\"https://github.com/awdawddsad/TrayBattery/releases/download/v1.2.0/TrayBattery-Setup-1.2.0.exe\",\"size\":2500000,\"digest\":\"sha256:" + fakeSha + "\"}," +
                        "{\"name\":\"TrayBattery-1.2.0-Portable.zip\",\"browser_download_url\":\"https://objects.githubusercontent.com/github-production-release-asset-123/Portable.zip\",\"size\":240000}]}";

                    UpdateCheckResult newer = UpdateService.ParseReleaseJson(releaseJson, new Version(1, 1, 0));
                    if (!newer.Success || !newer.HasUpdate || newer.LatestTag != "v1.2.0" ||
                        newer.InstallerDownloadUrl != "https://github.com/awdawddsad/TrayBattery/releases/download/v1.2.0/TrayBattery-Setup-1.2.0.exe" ||
                        newer.InstallerSha256 != fakeSha ||
                        newer.PortableDownloadUrl != "https://objects.githubusercontent.com/github-production-release-asset-123/Portable.zip")
                    {
                        throw new InvalidOperationException("ParseReleaseJson newer release check failed.");
                    }

                    // Reject path traversal filenames, untrusted hosts, HTTP downgrade, and non-HTTPS html_url
                    string maliciousJson =
                        "{\"tag_name\":\"v1.3.0\",\"name\":\"Evil\",\"body\":\"x\",\"html_url\":\"file:///C:/Windows/System32/cmd.exe\",\"draft\":false,\"prerelease\":false," +
                        "\"assets\":[" +
                        "{\"name\":\"..\\\\..\\\\evil.exe\",\"browser_download_url\":\"https://github.com/awdawddsad/TrayBattery/releases/download/v1.3.0/evil.exe\",\"size\":250000}," +
                        "{\"name\":\"TrayBattery-Setup-1.3.0.exe\",\"browser_download_url\":\"https://example.com/Setup.exe\",\"size\":250000}," +
                        "{\"name\":\"TrayBattery-1.3.0-Portable.zip\",\"browser_download_url\":\"http://github.com/awdawddsad/TrayBattery/releases/download/v1.3.0/Portable.zip\",\"size\":240000}]}";
                    UpdateCheckResult blocked = UpdateService.ParseReleaseJson(maliciousJson, new Version(1, 1, 0));
                    if (!blocked.Success ||
                        blocked.ReleasePageUrl != UpdateService.ReleasesPageUrl ||
                        !string.IsNullOrEmpty(blocked.InstallerDownloadUrl) ||
                        !string.IsNullOrEmpty(blocked.PortableDownloadUrl))
                    {
                        throw new InvalidOperationException("ParseReleaseJson did not block untrusted URL or traversal asset name.");
                    }

                    string safeTemp = UpdateService.BuildSafeUpdateTempPath(isInstaller: true);
                    if (!Path.GetFullPath(safeTemp).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(Path.GetFileName(safeTemp), "TrayBattery-Setup.exe", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("BuildSafeUpdateTempPath returned unexpected path: " + safeTemp);
                    }

                    // Verify SHA-256 and exact file size checks
                    string hashTestFile = Path.Combine(Path.GetTempPath(), "traybattery_hash_" + Guid.NewGuid().ToString("N") + ".bin");
                    try
                    {
                        byte[] payload = new byte[120000];
                        payload[0] = 0x4D;
                        payload[1] = 0x5A;
                        File.WriteAllBytes(hashTestFile, payload);
                        string actualHash = UpdateService.ComputeFileSha256(hashTestFile);
                        string verifyErr;
                        if (!UpdateService.VerifyDownloadedFile(hashTestFile, payload.Length, "sha256:" + actualHash, out verifyErr))
                            throw new InvalidOperationException("VerifyDownloadedFile failed on valid file: " + verifyErr);
                        if (UpdateService.VerifyDownloadedFile(hashTestFile, payload.Length + 1, "sha256:" + actualHash, out verifyErr))
                            throw new InvalidOperationException("VerifyDownloadedFile accepted mismatched file size.");
                        if (UpdateService.VerifyDownloadedFile(hashTestFile, payload.Length, "sha256:" + new string('0', 64), out verifyErr))
                            throw new InvalidOperationException("VerifyDownloadedFile accepted mismatched SHA-256.");
                    }
                    finally
                    {
                        if (File.Exists(hashTestFile)) File.Delete(hashTestFile);
                    }

                    UpdateCheckResult same = UpdateService.ParseReleaseJson(releaseJson, new Version(1, 2, 0));
                    if (!same.Success || same.HasUpdate)
                        throw new InvalidOperationException("ParseReleaseJson same-version check unexpectedly flagged HasUpdate.");

                    string preJson = releaseJson.Replace("\"prerelease\":false", "\"prerelease\":true");
                    UpdateCheckResult pre = UpdateService.ParseReleaseJson(preJson, new Version(1, 1, 0));
                    if (!pre.Success || pre.HasUpdate)
                        throw new InvalidOperationException("ParseReleaseJson prerelease should not flag HasUpdate.");

                    File.Delete(tempConfigPath);
                    var svc = new ConfigService(tempConfigPath);
                    using (var theme = new ThemeService())
                    using (var monitor = new BatteryMonitorService(svc, true))
                    using (var dashboard = new DashboardForm(monitor, theme, () => { }, () => { }, () => { }, () => { }))
                    using (var dlg = new UpdateDialogForm(newer, theme.GetFlyoutPalette("Dark")))
                    {
                        if (dlg.Width <= 0 || dlg.Height <= 0)
                            throw new InvalidOperationException("UpdateDialogForm dimensions invalid.");
                        if (dlg.CancelButton != null)
                            throw new InvalidOperationException("UpdateDialogForm.CancelButton must remain null so Cancel during download stays open.");

                        dashboard.Width = dashboard.MinimumSize.Width;
                        foreach (Control topChild in dashboard.Controls)
                        {
                            if (topChild is Panel && topChild.Dock == DockStyle.Top)
                            {
                                Control leftPill = null;
                                int minRightBtnLeft = int.MaxValue;
                                foreach (Control ctrl in topChild.Controls)
                                {
                                    if (ctrl.Left >= 100 && ctrl.Left < 300) leftPill = ctrl;
                                    else if (ctrl.Left >= 300 && ctrl.Left < minRightBtnLeft) minRightBtnLeft = ctrl.Left;
                                }
                                if (leftPill == null || leftPill.Right >= minRightBtnLeft)
                                    throw new InvalidOperationException("Top-bar update pill missing or overlaps right buttons.");
                            }
                        }
                    }
                });

                check("Blocker regressions: Logitech buffer sizing, config/history protection & monitor dispose safety", () =>
                {
                    // 1. Logitech HID++ report buffer sizing honors 64-byte collections
                    int wLen, rLen;
                    LogitechHidppProvider.ComputeReportBufferLengths(true, 64, 64, out wLen, out rLen);
                    if (wLen != 64 || rLen != 64)
                        throw new InvalidOperationException("LogitechHidppProvider did not honor 64B report lengths.");
                    LogitechHidppProvider.ComputeReportBufferLengths(false, 7, 7, out wLen, out rLen);
                    if (wLen != 7 || rLen != 7)
                        throw new InvalidOperationException("LogitechHidppProvider short report length mismatch.");

                    // 2. AppConfig.EnsureDefaults tolerates duplicate-case keys without throwing
                    var dupCfg = new AppConfig();
                    dupCfg.CustomNames = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        { "bt:ABC", "First" },
                        { "bt:abc", "Second" }
                    };
                    dupCfg.EnsureDefaults();
                    if (dupCfg.CustomNames.Count != 1)
                        throw new InvalidOperationException("AppConfig.EnsureDefaults failed to deduplicate case-conflicting keys.");

                    // 3. ConfigService locked-file protection & corrupt JSON backup
                    string lockCfgPath = Path.Combine(Path.GetTempPath(), "traybattery_lockcfg_" + Guid.NewGuid().ToString("N") + ".json");
                    string corruptCfgPath = Path.Combine(Path.GetTempPath(), "traybattery_corruptcfg_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var lockSvc = new ConfigService(lockCfgPath);
                        var orig = new AppConfig { LowBatteryThreshold = 35 };
                        lockSvc.Save(orig);

                        using (new FileStream(lockCfgPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        {
                            lockSvc.Load();
                            if (!lockSvc.LastLoadHadIoError)
                                throw new InvalidOperationException("ConfigService did not detect locked config file.");
                            // Background auto-save must skip overwriting locked file
                            lockSvc.Save(new AppConfig { LowBatteryThreshold = 10 }, isUserInitiated: false);
                        }

                        var recovered = lockSvc.Load();
                        if (recovered.LowBatteryThreshold != 35)
                            throw new InvalidOperationException("Locked config was unexpectedly overwritten.");

                        File.WriteAllText(corruptCfgPath, "{ broken json", Encoding.UTF8);
                        var corruptSvc = new ConfigService(corruptCfgPath);
                        corruptSvc.Load();
                        string[] backups = Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(corruptCfgPath) + ".corrupt.*");
                        if (backups.Length == 0)
                            throw new InvalidOperationException("Corrupt config file was not backed up before reset.");
                        foreach (string b in backups) File.Delete(b);
                    }
                    finally
                    {
                        if (File.Exists(lockCfgPath)) File.Delete(lockCfgPath);
                        if (File.Exists(corruptCfgPath)) File.Delete(corruptCfgPath);
                    }

                    // 4. BatteryHistoryService locked-file protection
                    string lockHistPath = Path.Combine(Path.GetTempPath(), "traybattery_lockhist_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var h1 = new BatteryHistoryService(lockHistPath);
                        DateTime t0 = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
                        h1.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "lock:dev", DefaultName = "Mouse", BatteryPercent = 88, IsCharging = false }
                        }, t0);

                        BatteryHistoryService hLocked;
                        using (new FileStream(lockHistPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        {
                            hLocked = new BatteryHistoryService(lockHistPath);
                            if (!hLocked.LastLoadHadIoError)
                                throw new InvalidOperationException("BatteryHistoryService did not detect locked history file.");
                            hLocked.RecordSamples(new List<DeviceBatteryInfo>
                            {
                                new DeviceBatteryInfo { Id = "lock:other", DefaultName = "KB", BatteryPercent = 50, IsCharging = false }
                            }, t0.AddMinutes(10));
                        }

                        var hAfter = new BatteryHistoryService(lockHistPath);
                        if (hAfter.GetRecentSamples("lock:dev").Count == 0)
                            throw new InvalidOperationException("Locked history file was wiped.");
                    }
                    finally
                    {
                        if (File.Exists(lockHistPath)) File.Delete(lockHistPath);
                        if (File.Exists(lockHistPath + ".tmp")) File.Delete(lockHistPath + ".tmp");
                    }

                    // 5. BatteryMonitorService post-Dispose calls do not throw or fire events
                    var dispSvc = new ConfigService(tempConfigPath);
                    var dispMonitor = new BatteryMonitorService(dispSvc, true);
                    bool firedAfterDispose = false;
                    dispMonitor.DevicesUpdated += (s, e) => firedAfterDispose = true;
                    dispMonitor.Dispose();
                    dispMonitor.TriggerDebouncedRefresh(10);
                    dispMonitor.UpdateSettings(c => c.LowBatteryThreshold = 25);
                    dispMonitor.RemoveDeviceFromCache("demo:mouse-usb");
                    if (firedAfterDispose)
                        throw new InvalidOperationException("BatteryMonitorService fired DevicesUpdated after Dispose.");
                });

                check("Suggestions & Nitpicks regressions: CustomHid invalid hex, Logitech IDs, merge aliases, disabled provider filter, pruning, category & DPI", () =>
                {
                    // 1. CustomHidRuleProvider rejects malformed ExpectedHeaderHex & clears stale cache on corrupt JSON
                    var badHexRule = new CustomHidProtocolRule
                    {
                        Name = "BadHex",
                        ExpectedHeaderHex = "08 ZZ",
                        BatteryByteIndex = 2,
                        BatteryMaxValue = 100,
                        Enabled = true
                    };
                    int outPct;
                    bool outChg;
                    if (CustomHidRuleProvider.TryEvaluateRuleResponse(badHexRule, new byte[] { 0x08, 0x04, 80 }, 3, out outPct, out outChg))
                        throw new InvalidOperationException("CustomHidRuleProvider accepted malformed ExpectedHeaderHex.");

                    string dynRulesPath = Path.Combine(Path.GetTempPath(), "traybattery_dynrules_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var validFile = new CustomHidProtocolRuleFile();
                        validFile.Rules.Add(new CustomHidProtocolRule { Name = "Valid", VendorIdHex = "0x3554", ProductIdHex = "0xF501", BatteryByteIndex = 2, Enabled = true });
                        CustomHidRuleProvider.SaveRules(dynRulesPath, validFile);
                        var prov = new CustomHidRuleProvider(dynRulesPath);
                        if (prov.GetLoadedRuleCount() != 1)
                            throw new InvalidOperationException("Expected 1 valid custom rule initially.");

                        Thread.Sleep(25);
                        File.WriteAllText(dynRulesPath, "{ corrupted", Encoding.UTF8);
                        File.SetLastWriteTimeUtc(dynRulesPath, DateTime.UtcNow.AddSeconds(5));
                        if (prov.GetLoadedRuleCount() != 0)
                            throw new InvalidOperationException("Corrupted custom rules file kept returning stale cached rules.");
                    }
                    finally
                    {
                        if (File.Exists(dynRulesPath)) File.Delete(dynRulesPath);
                    }

                    // 2. LogitechHidppProvider distinct stable IDs for two serial-less same-PID receivers
                    var rx1 = new HidEnumerationHelper.HidInterfaceEntry { VendorId = 0x046D, ProductId = 0xC547, DevicePath = @"\\?\hid#vid_046d&pid_c547&mi_02&col01#7&1111111&0&0000#{guid}" };
                    var rx2 = new HidEnumerationHelper.HidInterfaceEntry { VendorId = 0x046D, ProductId = 0xC547, DevicePath = @"\\?\hid#vid_046d&pid_c547&mi_02&col01#7&2222222&0&0000#{guid}" };
                    string id1 = LogitechHidppProvider.BuildStableDeviceId(rx1, isReceiver: true, deviceIndex: 1);
                    string id2 = LogitechHidppProvider.BuildStableDeviceId(rx2, isReceiver: true, deviceIndex: 1);
                    if (string.Equals(id1, id2, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Two serial-less Logitech receivers collided on stableId: " + id1);

                    // 3. DeviceBatteryInfo.InferCategory precedence ("PRO X" Headset/Keyboard vs Mouse)
                    if (DeviceBatteryInfo.InferCategory("Logitech G PRO X Wireless Headset") != DeviceCategory.Headset)
                        throw new InvalidOperationException("PRO X Wireless Headset misclassified.");
                    if (DeviceBatteryInfo.InferCategory("Logitech G PRO X TKL Keyboard") != DeviceCategory.Keyboard)
                        throw new InvalidOperationException("PRO X TKL Keyboard misclassified.");
                    if (DeviceBatteryInfo.InferCategory("PRO X2 SUPERSTRIKE") != DeviceCategory.Mouse)
                        throw new InvalidOperationException("PRO X2 SUPERSTRIKE misclassified.");
                    if (DeviceBatteryInfo.InferCategory("DualSense Wireless Controller") != DeviceCategory.Gamepad)
                        throw new InvalidOperationException("DualSense misclassified.");

                    // 4. Smart merge preserves AliasIds, CustomName, Pinned matching, and merged 7-day history
                    File.Delete(tempConfigPath);
                    var mergeSvc = new ConfigService(tempConfigPath);
                    var mergeCfg = new AppConfig();
                    mergeCfg.CustomNames["demo:mouse-wireless"] = "我的主力鼠";
                    mergeCfg.PinnedDeviceId = "demo:mouse-wireless";
                    mergeSvc.Save(mergeCfg);

                    using (var mergeMonitor = new BatteryMonitorService(mergeSvc, true))
                    {
                        using (var ready = new ManualResetEventSlim(false))
                        {
                            mergeMonitor.DevicesUpdated += (s, e) => ready.Set();
                            mergeMonitor.RefreshNowAsync();
                            if (!ready.Wait(5000)) throw new InvalidOperationException("Timed out waiting for merge refresh.");
                        }

                        var mergedList = mergeMonitor.GetMergedVisibleDevicesSnapshot();
                        if (mergedList.Count != 1)
                            throw new InvalidOperationException("Expected 1 merged demo device, got " + mergedList.Count);
                        var winner = mergedList[0];
                        if (!winner.MatchesId("demo:mouse-wireless"))
                            throw new InvalidOperationException("Merged winner did not retain wireless alias ID.");
                        if (mergeMonitor.GetConfigSnapshot().GetDisplayName(winner) != "我的主力鼠")
                            throw new InvalidOperationException("Merged winner lost custom name from wireless alias.");

                        // Disabling simulated provider hides its cached devices immediately
                        mergeMonitor.UpdateSettings(c => c.SetProviderEnabled("simulated", false));
                        if (mergeMonitor.GetVisibleDevicesSnapshot().Count != 0)
                            throw new InvalidOperationException("Disabled provider devices were not filtered out.");
                    }

                    // 5. BatteryHistoryService full 7-day pruning across disconnected devices & multi-ID merge
                    string pruneHistPath = Path.Combine(Path.GetTempPath(), "traybattery_prune_" + Guid.NewGuid().ToString("N") + ".json");
                    try
                    {
                        var h = new BatteryHistoryService(pruneHistPath);
                        DateTime now = DateTime.UtcNow;
                        h.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "stale:old", DefaultName = "Old", BatteryPercent = 40, IsCharging = false }
                        }, now.AddDays(-10));
                        h.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "alias:wireless", DefaultName = "M", BatteryPercent = 80, IsCharging = false }
                        }, now.AddHours(-3));
                        h.RecordSamples(new List<DeviceBatteryInfo>
                        {
                            new DeviceBatteryInfo { Id = "alias:usb", DefaultName = "M-USB", BatteryPercent = 95, IsCharging = true }
                        }, now.AddHours(-1));

                        if (h.GetRecentSamples("stale:old").Count != 0)
                            throw new InvalidOperationException("Disconnected stale device history was not pruned.");
                        var combined = h.GetRecentSamplesForIds(new[] { "alias:usb", "alias:wireless" });
                        if (combined.Count != 2 || combined[0].Percent != 80 || combined[1].Percent != 95)
                            throw new InvalidOperationException("Multi-ID merged history mismatch.");
                    }
                    finally
                    {
                        if (File.Exists(pruneHistPath)) File.Delete(pruneHistPath);
                        if (File.Exists(pruneHistPath + ".tmp")) File.Delete(pruneHistPath + ".tmp");
                    }

                    // 6. High-DPI AutoScaleMode.Dpi & Dashboard in-place refresh preserves open-safe ContextMenuStrip
                    File.Delete(tempConfigPath);
                    var uiSvc = new ConfigService(tempConfigPath);
                    using (var theme = new ThemeService())
                    using (var mon = new BatteryMonitorService(uiSvc, true))
                    using (var settings = new SettingsForm(mon, theme))
                    using (var addForm = new AddDeviceForm(mon, theme))
                    using (var diagForm = new DiagnosticsForm(mon, theme))
                    using (var updDlg = new UpdateDialogForm(new UpdateCheckResult(), theme.GetFlyoutPalette("Dark")))
                    using (var dash = new DashboardForm(mon, theme, () => { }, () => { }, () => { }, () => { }))
                    {
                        if (settings.AutoScaleMode != AutoScaleMode.Dpi ||
                            addForm.AutoScaleMode != AutoScaleMode.Dpi ||
                            diagForm.AutoScaleMode != AutoScaleMode.Dpi ||
                            updDlg.AutoScaleMode != AutoScaleMode.Dpi)
                        {
                            throw new InvalidOperationException("Dialog forms did not enable AutoScaleMode.Dpi.");
                        }

                        settings.ApplyTheme();
                        addForm.ApplyTheme();
                        diagForm.ApplyTheme();
                        dash.RefreshData();
                        dash.RefreshData();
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

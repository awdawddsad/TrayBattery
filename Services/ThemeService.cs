using System;
using System.Drawing;
using Microsoft.Win32;

namespace TrayBattery.Services
{
    public sealed class ThemePalette
    {
        public bool IsDarkApp { get; set; }
        public bool IsDarkTaskbar { get; set; }

        public Color WindowBackground { get; set; }
        public Color CardBackground { get; set; }
        public Color CardHoverBackground { get; set; }
        public Color BorderColor { get; set; }
        public Color PrimaryText { get; set; }
        public Color SecondaryText { get; set; }
        public Color MutedText { get; set; }
        public Color AccentColor { get; set; }
        public Color ChargingColor { get; set; }
        public Color LowBatteryColor { get; set; }
        public Color ProgressTrack { get; set; }
        public Color BadgeBackground { get; set; }
        public Color ButtonBackground { get; set; }
    }

    public sealed class ThemeService : IDisposable
    {
        private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

        public event EventHandler ThemeChanged;

        public ThemePalette Current { get; private set; }

        public ThemeService()
        {
            Current = ReadCurrentPalette();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        public void Refresh()
        {
            ThemePalette next = ReadCurrentPalette();
            if (next.IsDarkApp != Current.IsDarkApp || next.IsDarkTaskbar != Current.IsDarkTaskbar)
            {
                Current = next;
                ThemeChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                Current = next;
            }
        }

        public ThemePalette GetFlyoutPalette(string flyoutTheme)
        {
            if (string.Equals(flyoutTheme, "Light", StringComparison.OrdinalIgnoreCase))
            {
                return CreatePalette(false, Current.IsDarkTaskbar);
            }
            if (string.Equals(flyoutTheme, "System", StringComparison.OrdinalIgnoreCase))
            {
                return Current;
            }
            return CreatePalette(true, Current.IsDarkTaskbar);
        }

        public static ThemePalette CreatePalette(bool isDarkApp, bool isDarkTaskbar)
        {
            if (isDarkApp)
            {
                return new ThemePalette
                {
                    IsDarkApp = true,
                    IsDarkTaskbar = isDarkTaskbar,
                    WindowBackground = Color.FromArgb(34, 34, 34),
                    CardBackground = Color.FromArgb(43, 43, 43),
                    CardHoverBackground = Color.FromArgb(46, 46, 46),
                    BorderColor = Color.FromArgb(58, 58, 58),
                    PrimaryText = Color.FromArgb(245, 245, 245),
                    SecondaryText = Color.FromArgb(172, 172, 172),
                    MutedText = Color.FromArgb(142, 142, 142),
                    AccentColor = Color.FromArgb(42, 209, 137),
                    ChargingColor = Color.FromArgb(42, 209, 137),
                    LowBatteryColor = Color.FromArgb(248, 113, 113),
                    ProgressTrack = Color.FromArgb(72, 72, 72),
                    BadgeBackground = Color.FromArgb(58, 58, 58),
                    ButtonBackground = Color.FromArgb(52, 52, 52)
                };
            }

            return new ThemePalette
            {
                IsDarkApp = false,
                IsDarkTaskbar = isDarkTaskbar,
                WindowBackground = Color.FromArgb(243, 243, 243),
                CardBackground = Color.FromArgb(255, 255, 255),
                CardHoverBackground = Color.FromArgb(248, 249, 250),
                BorderColor = Color.FromArgb(222, 226, 230),
                PrimaryText = Color.FromArgb(24, 24, 27),
                SecondaryText = Color.FromArgb(95, 99, 104),
                MutedText = Color.FromArgb(145, 150, 158),
                AccentColor = Color.FromArgb(0, 103, 192),
                ChargingColor = Color.FromArgb(16, 137, 62),
                LowBatteryColor = Color.FromArgb(209, 52, 56),
                ProgressTrack = Color.FromArgb(228, 231, 235),
                BadgeBackground = Color.FromArgb(237, 240, 244),
                ButtonBackground = Color.FromArgb(234, 236, 239)
            };
        }

        private static ThemePalette ReadCurrentPalette()
        {
            bool appsUseLight = ReadRegistryBool(PersonalizeKeyPath, "AppsUseLightTheme", true);
            bool systemUsesLight = ReadRegistryBool(PersonalizeKeyPath, "SystemUsesLightTheme", true);
            return CreatePalette(!appsUseLight, !systemUsesLight);
        }

        private static bool ReadRegistryBool(string subKey, string valueName, bool defaultValue)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(subKey, false))
                {
                    if (key == null) return defaultValue;
                    object val = key.GetValue(valueName);
                    if (val is int intVal)
                    {
                        return intVal != 0;
                    }
                    return defaultValue;
                }
            }
            catch
            {
                return defaultValue;
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.VisualStyle)
            {
                Refresh();
            }
        }

        public void Dispose()
        {
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }
    }
}

using System.Drawing;
using Microsoft.Win32;

namespace BeeClient;

public static class Theme
{
    private static bool _dark;
    private static bool _initialized;

    public static bool? Override { get; private set; }
    public static bool Dark => _dark;
    public static event Action Changed;

    public static void Init(AppSettings settings)
    {
        if (!_initialized)
        {
            _initialized = true;
            try { SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged; } catch { }
        }
        Override = settings.ThemeMode switch
        {
            "dark" => true,
            "light" => false,
            _ => (bool?)null,
        };
        Refresh();
    }

    public static void SetOverride(bool? dark)
    {
        Override = dark;
        Refresh();
        try
        {
            var s = SessionStore.LoadSettings();
            s.ThemeMode = dark == null ? "system" : (dark.Value ? "dark" : "light");
            SessionStore.SaveSettings(s);
        }
        catch { }
    }

    public static void Refresh()
    {
        bool d = Override ?? ReadSystemDark();
        if (d != _dark)
        {
            _dark = d;
            try { Changed?.Invoke(); } catch { }
        }
    }

    private static void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Override == null) Refresh();
    }

    private static bool ReadSystemDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var v = k?.GetValue("AppsUseLightTheme");
            if (v != null) return Convert.ToInt32(v) == 0;
        }
        catch { }
        return false;
    }

    /* palette */
    public static Color Page => Dark ? Color.FromArgb(8, 14, 32) : Color.FromArgb(252, 252, 254);
    public static Color Page2 => Dark ? Color.FromArgb(6, 10, 24) : Color.FromArgb(240, 243, 250);
    public static Color Surface => Dark ? Color.FromArgb(20, 26, 46) : Color.White;
    public static Color Surface2 => Dark ? Color.FromArgb(27, 35, 60) : Color.FromArgb(244, 246, 252);
    public static Color Text => Dark ? Color.FromArgb(240, 244, 255) : Color.FromArgb(2, 0, 72);
    public static Color Muted => Dark ? Color.FromArgb(164, 176, 205) : Color.FromArgb(98, 106, 140);
    public static Color Border => Dark ? Color.FromArgb(44, 54, 86) : Color.FromArgb(224, 229, 240);
    public static Color Accent => Color.FromArgb(255, 224, 0);
    public static Color AccentInk => Color.FromArgb(2, 0, 72);
    public static Color Pink => Color.FromArgb(244, 63, 94);
    public static Color Pink2 => Color.FromArgb(255, 112, 137);
    public static Color Green => Color.FromArgb(24, 190, 120);
    public static Color Green2 => Color.FromArgb(52, 226, 153);
    public static Color Blue => Color.FromArgb(76, 125, 255);
    public static Color Blue2 => Color.FromArgb(120, 170, 255);
    public static Color Shadow => Dark ? Color.FromArgb(90, 0, 0, 0) : Color.FromArgb(38, 30, 50, 100);
}

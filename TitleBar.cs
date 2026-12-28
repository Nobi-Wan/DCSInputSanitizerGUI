using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace DCSInputSanitizerGUI;

/// <summary>
/// Colours a window's title bar like its background.
/// Windows 11: exact colour. Windows 10: dark title bar only (custom colours aren't supported there).
/// </summary>
public static class TitleBar
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;  // Windows 10 2004+ / 11: dark title bar and buttons
    const int DWMWA_CAPTION_COLOR = 35;            // Windows 11: title bar colour
    const int DWMWA_TEXT_COLOR = 36;               // Windows 11: title text colour

    static readonly Color TitleText = Color.FromRgb(0xE7, 0xE9, 0xEC);

    public static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        int dark = 1;
        DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

        if (window.Background is SolidColorBrush brush)
        {
            int caption = ToColorRef(brush.Color);
            DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref caption, sizeof(int));
        }

        int text = ToColorRef(TitleText);
        DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref text, sizeof(int));
        // On Windows 10 the last two calls just return an error code, which is harmless.
    }

    // Windows wants colours as 0x00BBGGRR
    static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);
}

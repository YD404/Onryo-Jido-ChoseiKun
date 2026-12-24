using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using AutoDuck.Engine;

namespace AutoDuck.UI;

public static class TrayIconGenerator
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static Icon CreateIcon(EngineState state)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        var isActive = state is EngineState.Active or EngineState.ReleaseHolding;
        var isDisabled = state == EngineState.Disabled;

        var bgColor = isActive
            ? Color.FromArgb(23, 23, 23)
            : isDisabled
                ? Color.FromArgb(163, 163, 163)
                : Color.FromArgb(245, 245, 245);

        var fgColor = isActive
            ? Color.FromArgb(250, 250, 250)
            : isDisabled
                ? Color.FromArgb(64, 64, 64)
                : Color.FromArgb(23, 23, 23);

        var borderColor = Color.FromArgb(38, 38, 38);

        using (var bgBrush = new SolidBrush(bgColor))
        using (var borderPen = new Pen(borderColor, 2f))
        {
            g.FillEllipse(bgBrush, 2, 2, 28, 28);
            g.DrawEllipse(borderPen, 2, 2, 28, 28);
        }

        using var barBrush = new SolidBrush(fgColor);
        if (isActive)
        {
            g.FillRectangle(barBrush, 8, 9, 4, 14);
            g.FillRectangle(barBrush, 14, 14, 4, 9);
            g.FillRectangle(barBrush, 20, 19, 4, 4);
        }
        else
        {
            g.FillRectangle(barBrush, 8, 13, 4, 10);
            g.FillRectangle(barBrush, 14, 9, 4, 14);
            g.FillRectangle(barBrush, 20, 13, 4, 10);
        }

        if (isDisabled)
        {
            using var slashPen = new Pen(Color.FromArgb(23, 23, 23), 2.5f);
            g.DrawLine(slashPen, 6, 26, 26, 6);
        }

        var hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}

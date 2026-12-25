using System;
using System.Windows;

namespace VPet.Plugin.Fisher.PackTool;

internal static class WindowPlacement
{
    /// <summary>
    /// 高 DPI / 小分辨率下按工作区收缩窗口并居中，避免窗口超出屏幕导致标题栏或内容被裁切。
    /// </summary>
    public static void Configure(Window window, double preferredWidth, double preferredHeight, double minWidth, double minHeight)
    {
        Rect work = SystemParameters.WorkArea;
        if (work.Width <= 0 || work.Height <= 0)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }
        const double margin = 12;
        double availableWidth = Math.Max(320, work.Width - margin * 2);
        double availableHeight = Math.Max(320, work.Height - margin * 2);
        double width = Math.Min(preferredWidth, availableWidth);
        double height = Math.Min(preferredHeight, availableHeight);
        window.Width = width;
        window.Height = height;
        window.MinWidth = Math.Min(minWidth, width);
        window.MinHeight = Math.Min(minHeight, height);
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = work.Left + Math.Max(0, (work.Width - width) / 2);
        window.Top = work.Top + Math.Max(0, (work.Height - height) / 2);
    }
}

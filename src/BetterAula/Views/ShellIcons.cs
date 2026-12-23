using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BetterAula.Views;

/// <summary>Application icons from the Windows shell, cached per path.</summary>
internal static class ShellIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The application's icon, or a glyph when it has none. Null means every other application.</summary>
    public static FrameworkElement Element(string? path, double size)
    {
        if (path is not null && For(path) is ImageSource image)
        {
            Image picture = new() { Source = image, Width = size, Height = size };
            RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
            return picture;
        }
        return Ui.Glyph(path is null ? "\uE7F4" : "\uE71D", size * 0.8, "Accent");
    }

    /// <summary>A slot number in a rounded square, standing in for an application's icon.</summary>
    public static Border Slot(int slot, double size) => new()
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.2),
        BorderBrush = Ui.Brush("Accent"), VerticalAlignment = VerticalAlignment.Center,
        Child = new TextBlock
        {
            Text = (slot + 1).ToString(), FontSize = size * 0.62, FontWeight = FontWeights.Bold, Foreground = Ui.Brush("Accent"),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        }
    };

    private static ImageSource? For(string path)
    {
        if (Cache.TryGetValue(path, out ImageSource? cached)) return cached;
        ImageSource? image = null;
        try
        {
            FileInfoData info = new();
            // SHGFI_ICON | SHGFI_LARGEICON, with SHGFI_USEFILEATTRIBUTES when the file is missing.
            uint flags = 0x100u | (File.Exists(path) ? 0u : 0x10u);
            if (SHGetFileInfo(path, 0x80, ref info, (uint)Marshal.SizeOf<FileInfoData>(), flags) != nint.Zero && info.Icon != nint.Zero)
            {
                image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                DestroyIcon(info.Icon);
            }
        }
        catch (Exception) { /* No icon is fine. */ }
        return Cache[path] = image;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfoData
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, ref FileInfoData info, uint size, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}

using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using Win11Cleaner.Models;

namespace Win11Cleaner.UI;

/// <summary>
/// Extracts and caches small frozen WPF ImageSource icons for installed Win32, AppX/MS Store,
/// and remote Microsoft Store search items with zero external NuGet dependencies.
/// </summary>
public static class AppIconExtractor
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;

    private static readonly ConcurrentDictionary<string, ImageSource> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };

    private static readonly Lazy<ImageSource> DefaultAppIcon = new(() => BuildBadgeIcon("#2563EB", "#60A5FA", isStore: false));
    private static readonly Lazy<ImageSource> DefaultStoreIcon = new(() => BuildBadgeIcon("#0EA5E9", "#38BDF8", isStore: true));

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFOW psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconExW(
        string lpszFile,
        int nIconIndex,
        IntPtr[]? phiconLarge,
        IntPtr[]? phiconSmall,
        uint nIcons);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public static ImageSource GetDefaultIcon(string? source)
        => string.Equals(source, "msstore", StringComparison.OrdinalIgnoreCase)
            ? DefaultStoreIcon.Value
            : DefaultAppIcon.Value;

    public static ImageSource ResolveIconForPackage(
        string? packageId,
        string? displayIcon,
        string? installLocation,
        string? uninstallString,
        string? source)
    {
        string cacheKey = $"{source}|{packageId}|{displayIcon}|{installLocation}";
        if (Cache.TryGetValue(cacheKey, out var cached))
            return cached;

        ImageSource? resolved = null;

        try
        {
            // 1. Registry DisplayIcon (supports .exe, .ico, .dll and optional ,index)
            if (!string.IsNullOrWhiteSpace(displayIcon))
            {
                var (iconPath, iconIndex) = ParseIconLocation(displayIcon);
                if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
                {
                    resolved = LoadIconFromFile(iconPath, iconIndex);
                }
            }

            // 2. AppX / MS Store manifest <Logo> PNG
            if (resolved == null && !string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                string manifestPath = Path.Combine(installLocation, "AppxManifest.xml");
                if (File.Exists(manifestPath))
                {
                    resolved = LoadAppxLogo(installLocation, manifestPath);
                }
            }

            // 3. Main executable in InstallLocation (fast top-level scan)
            if (resolved == null && !string.IsNullOrWhiteSpace(installLocation) && Directory.Exists(installLocation))
            {
                string? exePath = FindPrimaryExecutable(installLocation);
                if (!string.IsNullOrWhiteSpace(exePath))
                    resolved = LoadIconFromFile(exePath, 0);
            }

            // 4. Executable path from UninstallString
            if (resolved == null && !string.IsNullOrWhiteSpace(uninstallString))
            {
                string? exePath = ParseExecutableFromCommand(uninstallString);
                if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                    resolved = LoadIconFromFile(exePath, 0);
            }
        }
        catch
        {
            resolved = null;
        }

        resolved ??= GetDefaultIcon(source);
        Cache[cacheKey] = resolved;
        return resolved;
    }

    public static async Task LoadRemoteIconAsync(ManagedPackageItem item)
    {
        if (item == null || string.IsNullOrWhiteSpace(item.RemoteIconUrl)) return;
        string url = item.RemoteIconUrl.Trim();
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;

        if (Cache.TryGetValue($"url|{url}", out var cached))
        {
            AssignIconOnUiThread(item, cached);
            return;
        }

        try
        {
            byte[] bytes = await Http.GetByteArrayAsync(url).ConfigureAwait(false);
            if (bytes.Length < 64) return;

            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 20;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            Cache[$"url|{url}"] = bmp;
            AssignIconOnUiThread(item, bmp);
        }
        catch
        {
            // Keep default icon quietly on network/decode error.
        }
    }

    private static void AssignIconOnUiThread(ManagedPackageItem item, ImageSource icon)
    {
        var disp = Application.Current?.Dispatcher;
        if (disp == null || disp.CheckAccess())
            item.AppIcon = icon;
        else
            disp.BeginInvoke(() => item.AppIcon = icon);
    }

    private static (string path, int index) ParseIconLocation(string raw)
    {
        string s = Environment.ExpandEnvironmentVariables(raw.Trim());
        int index = 0;

        if (s.StartsWith('"'))
        {
            int endQuote = s.IndexOf('"', 1);
            if (endQuote > 1)
            {
                string tail = s[(endQuote + 1)..].Trim();
                s = s[1..endQuote];
                if (tail.StartsWith(','))
                    _ = int.TryParse(tail[1..].Trim(), out index);
                return (s, index);
            }
        }

        int comma = s.LastIndexOf(',');
        if (comma > 2 && int.TryParse(s[(comma + 1)..].Trim(), out int parsedIdx))
        {
            string left = s[..comma].Trim().Trim('"');
            if (File.Exists(left))
                return (left, parsedIdx);
        }

        return (s.Trim('"'), 0);
    }

    private static string? ParseExecutableFromCommand(string cmd)
    {
        string s = Environment.ExpandEnvironmentVariables(cmd.Trim());
        string exe;
        if (s.StartsWith('"'))
        {
            int endQuote = s.IndexOf('"', 1);
            exe = endQuote > 1 ? s[1..endQuote] : s.Trim('"');
        }
        else
        {
            int exeIdx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            exe = exeIdx >= 0 ? s[..(exeIdx + 4)] : s.Split(' ')[0];
        }

        string fileName = Path.GetFileName(exe).ToLowerInvariant();
        if (fileName is "msiexec.exe" or "cmd.exe" or "powershell.exe" or "pwsh.exe" or "rundll32.exe" or "wscript.exe" or "cscript.exe")
            return null;
        if (fileName.StartsWith("unins", StringComparison.OrdinalIgnoreCase))
            return null;
        if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return null;
        return exe;
    }

    private static string? FindPrimaryExecutable(string dir)
    {
        try
        {
            var exes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Select(p => new FileInfo(p))
                .Where(f =>
                {
                    string n = f.Name.ToLowerInvariant();
                    return !n.StartsWith("unins") &&
                           !n.Contains("uninstall") &&
                           !n.StartsWith("setup") &&
                           !n.Contains("crash") &&
                           !n.Contains("updater") &&
                           !n.Contains("update.") &&
                           !n.StartsWith("vc_redist");
                })
                .OrderByDescending(f => f.Length)
                .FirstOrDefault();
            return exes?.FullName;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? LoadAppxLogo(string installDir, string manifestPath)
    {
        try
        {
            var doc = XDocument.Load(manifestPath);
            string? logoRel = doc.Descendants()
                .FirstOrDefault(e => e.Name.LocalName == "VisualElements")?
                .Attribute("Square44x44Logo")?.Value;

            if (string.IsNullOrWhiteSpace(logoRel))
            {
                logoRel = doc.Descendants()
                    .FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;
            }

            if (string.IsNullOrWhiteSpace(logoRel)) return null;

            string full = Path.Combine(installDir, logoRel.Replace('/', Path.DirectorySeparatorChar));
            string? candidate = ResolveScaledAsset(full);
            if (candidate == null || !File.Exists(candidate)) return null;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 20;
            bmp.UriSource = new Uri(candidate, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string? ResolveScaledAsset(string basePath)
    {
        if (File.Exists(basePath)) return basePath;
        string? dir = Path.GetDirectoryName(basePath);
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return null;

        string stem = Path.GetFileNameWithoutExtension(basePath);
        string ext = Path.GetExtension(basePath);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".png";

        try
        {
            string[] preferred =
            {
                $"{stem}.targetsize-24_altform-unplated{ext}",
                $"{stem}.targetsize-24{ext}",
                $"{stem}.scale-100{ext}",
                $"{stem}.scale-125{ext}",
                $"{stem}.scale-150{ext}",
                $"{stem}.scale-200{ext}",
            };
            foreach (var name in preferred)
            {
                string p = Path.Combine(dir, name);
                if (File.Exists(p)) return p;
            }

            return Directory.EnumerateFiles(dir, $"{stem}*{ext}", SearchOption.TopDirectoryOnly)
                .OrderBy(p => p.Length)
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? LoadIconFromFile(string path, int iconIndex)
    {
        try
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is ".png" or ".jpg" or ".jpeg" or ".bmp")
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 20;
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }

            if (iconIndex != 0 || ext == ".dll")
            {
                var small = new IntPtr[1];
                uint count = ExtractIconExW(path, iconIndex, null, small, 1);
                if (count > 0 && small[0] != IntPtr.Zero)
                {
                    try
                    {
                        var src = Imaging.CreateBitmapSourceFromHIcon(
                            small[0],
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(20, 20));
                        src.Freeze();
                        return src;
                    }
                    finally
                    {
                        DestroyIcon(small[0]);
                    }
                }
            }

            var shfi = new SHFILEINFOW();
            IntPtr res = SHGetFileInfoW(
                path,
                0,
                ref shfi,
                (uint)Marshal.SizeOf<SHFILEINFOW>(),
                SHGFI_ICON | SHGFI_SMALLICON);

            if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            {
                res = SHGetFileInfoW(
                    path,
                    0x80,
                    ref shfi,
                    (uint)Marshal.SizeOf<SHFILEINFOW>(),
                    SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
            }

            if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
            {
                try
                {
                    var src = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(20, 20));
                    src.Freeze();
                    return src;
                }
                finally
                {
                    DestroyIcon(shfi.hIcon);
                }
            }
        }
        catch
        {
            return null;
        }
        return null;
    }

    private static ImageSource BuildBadgeIcon(string bgHex, string accentHex, bool isStore)
    {
        var group = new DrawingGroup();

        var bgBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(bgHex));
        bgBrush.Freeze();
        var accentBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(accentHex));
        accentBrush.Freeze();
        var whiteBrush = Brushes.White;

        group.Children.Add(new GeometryDrawing(bgBrush, null, new RectangleGeometry(new Rect(1, 1, 18, 18), 4, 4)));

        if (isStore)
        {
            // Minimal Store bag silhouette
            var bag = new GeometryDrawing(whiteBrush, null, new RectangleGeometry(new Rect(5, 8, 10, 8), 1.5, 1.5));
            var handlePen = new Pen(whiteBrush, 1.4);
            handlePen.Freeze();
            var handle = new GeometryDrawing(null, handlePen, Geometry.Parse("M7.5,8 C7.5,5.3 12.5,5.3 12.5,8"));
            group.Children.Add(handle);
            group.Children.Add(bag);
        }
        else
        {
            // Minimal 4-square package icon
            group.Children.Add(new GeometryDrawing(whiteBrush, null, new RectangleGeometry(new Rect(5, 5, 4.2, 4.2), 1, 1)));
            group.Children.Add(new GeometryDrawing(accentBrush, null, new RectangleGeometry(new Rect(10.8, 5, 4.2, 4.2), 1, 1)));
            group.Children.Add(new GeometryDrawing(accentBrush, null, new RectangleGeometry(new Rect(5, 10.8, 4.2, 4.2), 1, 1)));
            group.Children.Add(new GeometryDrawing(whiteBrush, null, new RectangleGeometry(new Rect(10.8, 10.8, 4.2, 4.2), 1, 1)));
        }

        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }
}

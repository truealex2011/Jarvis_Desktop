// Самораспаковывающийся WPF-установщик и деинсталлятор Джарвиса (совместим с C# 5 / .NET 4.x).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using IOPath = System.IO.Path;
using Forms = System.Windows.Forms;

namespace JarvisSetup
{
    internal static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);
    }

    internal static class Theme
    {
        public static readonly Color Accent = Color.FromRgb(255, 138, 60);
        public static readonly Color AccentSoft = Color.FromRgb(255, 208, 168);
        public static readonly Color Gold = Color.FromRgb(255, 189, 74);
        public static readonly Color TextMain = Color.FromRgb(244, 244, 245);
        public static readonly Color TextMuted = Color.FromRgb(163, 164, 169);
        public static readonly Color TextDim = Color.FromRgb(118, 120, 128);
        public static readonly Color OnAccent = Color.FromRgb(29, 15, 4);
        public static readonly Color OkGreen = Color.FromRgb(98, 210, 146);
        public static readonly Color Danger = Color.FromRgb(255, 118, 102);

        public static Brush B(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public static Brush BA(byte a, byte r, byte g, byte b)
        {
            SolidColorBrush br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }
    }

    internal static class AppMeta
    {
        public const string Name = "Джарвис";
        public const string Version = "1.0.2";
        public const string Publisher = "truealex2011";
        public const string RepoUrl = "https://github.com/truealex2011/Jarvis_Desktop";
        public const string AuthorUrl = "https://github.com/truealex2011";
        public const string WebView2Url = "https://go.microsoft.com/fwlink/p/?LinkId=2124703";
        public const string UninstallRegPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Jarvis";
        public const string TrailerMagic = "JRVSINST";
        public const int TrailerSize = 64;
        public const int OrbCols = 7;
        public const int OrbRows = 5;
        public const int OrbCount = 35;
        public const int OrbCell = 168;
        public const long ApproxUnpackedBytes = 670L * 1024L * 1024L;
    }

    internal sealed class PayloadInfo
    {
        public long Offset;
        public long Length;
        public byte[] Sha256;
    }

    internal sealed class SubStream : Stream
    {
        private readonly FileStream _inner;
        private readonly long _offset;
        private readonly long _length;
        private long _pos;

        public SubStream(FileStream inner, long offset, long length)
        {
            _inner = inner;
            _offset = offset;
            _length = length;
            _pos = 0;
            _inner.Seek(offset, SeekOrigin.Begin);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return true; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { return _length; } }

        public override long Position
        {
            get { return _pos; }
            set { Seek(value, SeekOrigin.Begin); }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _length - _pos;
            if (remaining <= 0) return 0;
            if (count > remaining) count = (int)remaining;
            _inner.Seek(_offset + _pos, SeekOrigin.Begin);
            int read = _inner.Read(buffer, offset, count);
            _pos += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long target = origin == SeekOrigin.Begin ? offset
                : origin == SeekOrigin.Current ? _pos + offset
                : _length + offset;
            if (target < 0) target = 0;
            if (target > _length) target = _length;
            _pos = target;
            _inner.Seek(_offset + _pos, SeekOrigin.Begin);
            return _pos;
        }

        public override void Flush() { }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }

    internal static class Assets
    {
        public static BitmapSource LoadResourceImage(string name)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(name))
            {
                if (s == null) return null;
                MemoryStream ms = new MemoryStream();
                s.CopyTo(ms);
                ms.Position = 0;
                BitmapImage img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = ms;
                img.EndInit();
                img.Freeze();
                return img;
            }
        }

        public static BitmapSource[] SliceOrbFrames()
        {
            BitmapSource sheet = LoadResourceImage("orb_sheet.png");
            if (sheet == null) return new BitmapSource[0];
            BitmapSource[] frames = new BitmapSource[AppMeta.OrbCount];
            for (int i = 0; i < AppMeta.OrbCount; i++)
            {
                int col = i % AppMeta.OrbCols;
                int row = i / AppMeta.OrbCols;
                Int32Rect rect = new Int32Rect(
                    col * AppMeta.OrbCell, row * AppMeta.OrbCell, AppMeta.OrbCell, AppMeta.OrbCell);
                CroppedBitmap crop = new CroppedBitmap(sheet, rect);
                crop.Freeze();
                frames[i] = crop;
            }
            return frames;
        }
    }

    internal static class SystemHelper
    {
        public static string DefaultInstallDir()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return IOPath.Combine(local, "Programs", "Jarvis");
        }

        public static string DataDir()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return IOPath.Combine(local, "jarvis");
        }

        public static long GetFreeBytes(string path)
        {
            try
            {
                string root = IOPath.GetPathRoot(IOPath.GetFullPath(path));
                if (string.IsNullOrEmpty(root)) return -1;
                DriveInfo di = new DriveInfo(root);
                return di.IsReady ? di.AvailableFreeSpace : -1;
            }
            catch { return -1; }
        }

        public static bool HasWebView2()
        {
            string k64 = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            string k32 = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
            return HasPv(Registry.LocalMachine, k64) || HasPv(Registry.LocalMachine, k32)
                || HasPv(Registry.CurrentUser, k64) || HasPv(Registry.CurrentUser, k32);
        }

        private static bool HasPv(RegistryKey root, string subkey)
        {
            try
            {
                using (RegistryKey key = root.OpenSubKey(subkey))
                {
                    if (key == null) return false;
                    string pv = key.GetValue("pv") as string;
                    return !string.IsNullOrEmpty(pv) && pv != "0.0.0.0";
                }
            }
            catch { return false; }
        }

        public static bool HasDotNet472()
        {
            try
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full"))
                {
                    if (key == null) return false;
                    object val = key.GetValue("Release");
                    return val != null && Convert.ToInt32(val) >= 461808;
                }
            }
            catch { return false; }
        }

        public static PayloadInfo ReadPayloadInfo(string exePath)
        {
            using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < AppMeta.TrailerSize) return null;
                fs.Seek(-AppMeta.TrailerSize, SeekOrigin.End);
                byte[] tail = new byte[AppMeta.TrailerSize];
                if (fs.Read(tail, 0, AppMeta.TrailerSize) != AppMeta.TrailerSize) return null;
                string magic = Encoding.ASCII.GetString(tail, 56, 8);
                if (magic != AppMeta.TrailerMagic) return null;
                byte[] hash = new byte[32];
                Array.Copy(tail, 0, hash, 0, 32);
                long offset = BitConverter.ToInt64(tail, 32);
                long length = BitConverter.ToInt64(tail, 40);
                if (offset <= 0 || length <= 0 || offset + length + AppMeta.TrailerSize != fs.Length)
                    return null;
                PayloadInfo info = new PayloadInfo();
                info.Sha256 = hash;
                info.Offset = offset;
                info.Length = length;
                return info;
            }
        }

        public static void OpenUrl(string url)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }

        public static void StopJarvisInFolder(string installDir)
        {
            string fullPrefix = IOPath.GetFullPath(installDir).TrimEnd('\\') + "\\";
            string[] names = new string[] { "jarvis", "script_runner" };
            foreach (string n in names)
            {
                Process[] procs = null;
                try { procs = Process.GetProcessesByName(n); }
                catch { continue; }
                foreach (Process p in procs)
                {
                    try
                    {
                        string file = p.MainModule != null ? p.MainModule.FileName : "";
                        if (!string.IsNullOrEmpty(file) &&
                            IOPath.GetFullPath(file).StartsWith(fullPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            p.Kill();
                            p.WaitForExit(3000);
                        }
                    }
                    catch { }
                    finally { p.Dispose(); }
                }
            }
        }

        public static void CreateShortcut(string lnkPath, string targetExe, string workDir)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) return;
            object shell = Activator.CreateInstance(shellType);
            object link = shellType.InvokeMember(
                "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
            Type linkType = link.GetType();
            linkType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { targetExe });
            linkType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workDir });
            linkType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { targetExe + ",0" });
            linkType.InvokeMember("Description", BindingFlags.SetProperty, null, link,
                new object[] { "Джарвис — личный помощник для Windows" });
            linkType.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
        }

        public static string DesktopShortcutPath()
        {
            return IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Джарвис.lnk");
        }

        public static string StartMenuShortcutPath()
        {
            return IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Джарвис.lnk");
        }

        public static void WriteShortcutsMarker(string targetExe)
        {
            try
            {
                string dir = DataDir();
                Directory.CreateDirectory(dir);
                string escaped = targetExe.Replace("\\", "\\\\").Replace("\"", "\\\"");
                string json = "{\"target\": \"" + escaped + "\"}";
                File.WriteAllText(IOPath.Combine(dir, "shortcuts.json"), json, new UTF8Encoding(false));
            }
            catch { }
        }

        public static void RegisterUninstall(string installDir, long sizeBytes)
        {
            string exe = IOPath.Combine(installDir, "jarvis.exe");
            string uninst = IOPath.Combine(installDir, "uninstall.exe");
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(AppMeta.UninstallRegPath))
            {
                if (key == null) return;
                key.SetValue("DisplayName", AppMeta.Name);
                key.SetValue("DisplayVersion", AppMeta.Version);
                key.SetValue("Publisher", AppMeta.Publisher);
                key.SetValue("DisplayIcon", exe + ",0");
                key.SetValue("InstallLocation", installDir);
                key.SetValue("URLInfoAbout", AppMeta.RepoUrl);
                key.SetValue("UninstallString", "\"" + uninst + "\" --uninstall");
                key.SetValue("EstimatedSize", (int)Math.Max(1, sizeBytes / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        public static string ReadRegisteredInstallDir()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(AppMeta.UninstallRegPath))
                {
                    return key != null ? (key.GetValue("InstallLocation") as string) : null;
                }
            }
            catch { return null; }
        }

        public static void UnregisterUninstall()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(AppMeta.UninstallRegPath, false); }
            catch { }
        }

        public static bool IsSameBytes(byte[] a, byte[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }
    }

    internal static class UiFactory
    {
        public static FontFamily MainFont = new FontFamily("Segoe UI");

        public static Button MakeButton(string text, string style, int fontSize, double height, string iconKind)
        {
            Button btn = new Button();
            btn.Cursor = Cursors.Hand;
            btn.Height = height;
            btn.FontFamily = MainFont;
            btn.FontSize = fontSize;
            btn.FontWeight = (style == "primary" || style == "danger" || style == "gold")
                ? FontWeights.SemiBold : FontWeights.Normal;
            btn.BorderThickness = new Thickness(1);
            btn.Padding = new Thickness(16, 0, 16, 0);

            Brush bg, hoverBg, border, fg;
            if (style == "primary")
            {
                bg = Theme.B(Theme.Accent);
                hoverBg = Theme.B(Color.FromRgb(255, 156, 86));
                border = Theme.BA(95, 255, 224, 190);
                fg = Theme.B(Theme.OnAccent);
            }
            else if (style == "gold")
            {
                bg = Theme.BA(28, 255, 189, 74);
                hoverBg = Theme.BA(48, 255, 189, 74);
                border = Theme.BA(150, 255, 189, 74);
                fg = Theme.B(Theme.Gold);
            }
            else if (style == "danger")
            {
                bg = Theme.BA(44, 255, 100, 86);
                hoverBg = Theme.BA(74, 255, 100, 86);
                border = Theme.BA(165, 255, 118, 102);
                fg = Theme.B(Color.FromRgb(255, 164, 152));
            }
            else if (style == "muted")
            {
                bg = Theme.BA(8, 255, 255, 255);
                hoverBg = Theme.BA(16, 255, 255, 255);
                border = Theme.BA(22, 255, 255, 255);
                fg = Theme.B(Theme.TextDim);
            }
            else
            {
                bg = Theme.BA(15, 255, 255, 255);
                hoverBg = Theme.BA(26, 255, 255, 255);
                border = Theme.BA(48, 255, 255, 255);
                fg = Theme.B(Theme.TextMain);
            }

            btn.Background = bg;
            btn.BorderBrush = border;
            btn.Foreground = fg;

            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            tpl.VisualTree = bd;

            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
            tpl.Triggers.Add(hover);

            Trigger disabled = new Trigger();
            disabled.Property = UIElement.IsEnabledProperty;
            disabled.Value = false;
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45));
            tpl.Triggers.Add(disabled);

            btn.Template = tpl;

            if (string.IsNullOrEmpty(iconKind))
            {
                btn.Content = text;
            }
            else
            {
                StackPanel sp = new StackPanel();
                sp.Orientation = Orientation.Horizontal;
                sp.VerticalAlignment = VerticalAlignment.Center;
                System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
                p.Width = 14;
                p.Height = 14;
                p.Stretch = Stretch.Uniform;
                p.Margin = new Thickness(0, 0, 8, 0);
                p.VerticalAlignment = VerticalAlignment.Center;
                if (iconKind == "star")
                {
                    p.Data = Geometry.Parse("M12,2 L14.9,8.6 L22,9.3 L16.6,14 L18.2,21 L12,17.3 L5.8,21 L7.4,14 L2,9.3 L9.1,8.6 Z");
                    p.Fill = fg;
                }
                else if (iconKind == "user")
                {
                    p.Data = Geometry.Parse("M12,12 A4,4 0 1 0 12,4 A4,4 0 1 0 12,12 Z M4,20 C4,16 7.6,14 12,14 C16.4,14 20,16 20,20");
                    p.Stroke = fg;
                    p.StrokeThickness = 1.9;
                    p.StrokeStartLineCap = PenLineCap.Round;
                    p.StrokeEndLineCap = PenLineCap.Round;
                }
                sp.Children.Add(p);
                TextBlock tb = new TextBlock();
                tb.Text = text;
                tb.VerticalAlignment = VerticalAlignment.Center;
                sp.Children.Add(tb);
                btn.Content = sp;
            }

            if (style == "primary")
            {
                DropShadowEffect glow = new DropShadowEffect();
                glow.Color = Theme.Accent;
                glow.BlurRadius = 18;
                glow.ShadowDepth = 2;
                glow.Opacity = 0.32;
                btn.Effect = glow;
            }
            return btn;
        }

        public static CheckBox MakeCheckBox(string label, bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.IsChecked = isChecked;
            cb.Cursor = Cursors.Hand;
            cb.Content = label;
            cb.Foreground = Theme.B(Theme.TextMain);
            cb.FontFamily = MainFont;
            cb.FontSize = 13;
            cb.VerticalContentAlignment = VerticalAlignment.Center;

            FrameworkElementFactory root = new FrameworkElementFactory(typeof(StackPanel));
            root.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(FrameworkElement.WidthProperty, 18.0);
            box.SetValue(FrameworkElement.HeightProperty, 18.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            box.SetValue(Border.BackgroundProperty, Theme.BA(220, 9, 10, 13));
            box.SetValue(Border.BorderBrushProperty, Theme.BA(52, 255, 255, 255));
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory mark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            mark.Name = "mark";
            mark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 4,9.2 L 7.4,12.6 L 13.5,5.6"));
            mark.SetValue(Shape.StrokeProperty, Theme.B(Theme.OnAccent));
            mark.SetValue(Shape.StrokeThicknessProperty, 2.2);
            mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
            mark.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(mark);
            root.AppendChild(box);

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            root.AppendChild(cp);

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            tpl.VisualTree = root;

            Trigger chk = new Trigger();
            chk.Property = ToggleButton.IsCheckedProperty;
            chk.Value = true;
            chk.Setters.Add(new Setter(Border.BackgroundProperty, Theme.B(Theme.Accent), "box"));
            chk.Setters.Add(new Setter(Border.BorderBrushProperty, Theme.B(Theme.Accent), "box"));
            chk.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "mark"));
            tpl.Triggers.Add(chk);

            cb.Template = tpl;
            return cb;
        }

        public static Border MakeChip(string text, Color dotColor)
        {
            Border b = new Border();
            b.Background = Theme.BA(12, 255, 255, 255);
            b.BorderBrush = Theme.BA(26, 255, 255, 255);
            b.BorderThickness = new Thickness(1);
            b.CornerRadius = new CornerRadius(15);
            b.Padding = new Thickness(11, 6, 13, 6);
            b.Margin = new Thickness(0, 0, 8, 8);

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            Ellipse dot = new Ellipse();
            dot.Width = 6;
            dot.Height = 6;
            dot.Fill = Theme.B(dotColor);
            dot.Margin = new Thickness(0, 0, 7, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(dot);

            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = MainFont;
            tb.FontSize = 11.8;
            tb.Foreground = Theme.BA(240, 244, 244, 245);
            tb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(tb);
            b.Child = sp;
            return b;
        }

        public static Border MakeGlassCard(bool accentTop)
        {
            Grid host = new Grid();
            Border card = new Border();
            card.Background = Theme.BA(11, 255, 255, 255);
            card.BorderBrush = Theme.BA(26, 255, 255, 255);
            card.BorderThickness = new Thickness(1);
            card.CornerRadius = new CornerRadius(13);
            if (accentTop)
            {
                Rectangle top = new Rectangle();
                top.Height = 2;
                top.RadiusX = 1;
                top.RadiusY = 1;
                top.Fill = Theme.BA(205, 255, 138, 60);
                top.Margin = new Thickness(16, 0, 16, 0);
                top.VerticalAlignment = VerticalAlignment.Top;
                host.Children.Add(top);
            }
            card.Child = host;
            return card;
        }

        public static Button MakeWindowButton(string pathData, bool isClose)
        {
            Button btn = new Button();
            btn.Width = 34;
            btn.Height = 30;
            btn.Cursor = Cursors.Hand;
            btn.Background = Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);

            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = Geometry.Parse(pathData);
            p.Stroke = Theme.BA(215, 180, 182, 188);
            p.StrokeThickness = 1.4;
            p.Width = 10;
            p.Height = 10;
            p.Stretch = Stretch.Uniform;

            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            tpl.VisualTree = bd;
            Trigger hover = new Trigger();
            hover.Property = UIElement.IsMouseOverProperty;
            hover.Value = true;
            hover.Setters.Add(new Setter(Border.BackgroundProperty,
                isClose ? Theme.BA(200, 210, 68, 58) : Theme.BA(26, 255, 255, 255), "bd"));
            tpl.Triggers.Add(hover);
            btn.Template = tpl;
            btn.Content = p;
            return btn;
        }
    }

    internal sealed class AnimatedSidebar : Grid
    {
        private readonly Window _owner;
        private readonly Image _orbImg;
        private readonly BitmapSource[] _orbFrames;
        private readonly RotateTransform _ringOuterRot = new RotateTransform();
        private readonly RotateTransform _ringMidRot = new RotateTransform();
        private readonly TranslateTransform _orbShift = new TranslateTransform();
        private readonly TranslateTransform _robotShift = new TranslateTransform();
        private readonly RotateTransform _robotTilt = new RotateTransform();
        private readonly SkewTransform _robotSkew = new SkewTransform();
        private readonly Image _eyeGlow;
        private readonly TranslateTransform _eyeShift = new TranslateTransform();
        private readonly DispatcherTimer _timer;

        private double _orbPos;
        private double _curX;
        private double _curY;
        private double _phase;
        private double _speedMode = 1.0; // 1.0 idle, 2.1 installing, 0.75 done

        public AnimatedSidebar(Window owner)
        {
            _owner = owner;
            Width = 296;
            ClipToBounds = true;

            BitmapSource bg = Assets.LoadResourceImage("sidebar_bg.jpg");
            if (bg != null)
            {
                Image bgImg = new Image();
                bgImg.Source = bg;
                bgImg.Stretch = Stretch.UniformToFill;
                Children.Add(bgImg);
            }

            // Вращающиеся концентрические кольца HUD вокруг сферы.
            Canvas rings = new Canvas();
            rings.Width = 296;
            rings.Height = 540;
            rings.IsHitTestVisible = false;
            rings.Children.Add(MakeArcRing(148, 124, 108, 2, 200, 340, Theme.BA(78, 255, 138, 60), _ringOuterRot));
            rings.Children.Add(MakeArcRing(148, 124, 108, 2, 20, 160, Theme.BA(42, 255, 255, 255), _ringOuterRot));
            rings.Children.Add(MakeArcRing(148, 124, 90, 1.5, 110, 290, Theme.BA(95, 255, 138, 60), _ringMidRot));
            rings.Children.Add(MakeArcRing(148, 124, 90, 1.5, 310, 90, Theme.BA(52, 255, 208, 168), _ringMidRot));
            rings.RenderTransform = _orbShift;
            Children.Add(rings);

            // Настоящая вращающаяся сфера Джарвиса (35 кадров без квадратной рамки).
            _orbFrames = Assets.SliceOrbFrames();
            _orbImg = new Image();
            _orbImg.Width = 176;
            _orbImg.Height = 176;
            _orbImg.HorizontalAlignment = HorizontalAlignment.Center;
            _orbImg.VerticalAlignment = VerticalAlignment.Top;
            _orbImg.Margin = new Thickness(0, 36, 0, 0);
            _orbImg.RenderTransform = _orbShift;
            if (_orbFrames.Length > 0) _orbImg.Source = _orbFrames[0];
            Children.Add(_orbImg);

            // Название и короткая подпись.
            StackPanel titles = new StackPanel();
            titles.VerticalAlignment = VerticalAlignment.Top;
            titles.Margin = new Thickness(0, 214, 0, 0);
            titles.HorizontalAlignment = HorizontalAlignment.Center;

            TextBlock wordmark = new TextBlock();
            wordmark.Text = "ДЖАРВИС";
            wordmark.FontFamily = UiFactory.MainFont;
            wordmark.FontSize = 29;
            wordmark.FontWeight = FontWeights.Bold;
            wordmark.Foreground = Theme.B(Theme.TextMain);
            wordmark.HorizontalAlignment = HorizontalAlignment.Center;
            titles.Children.Add(wordmark);

            Border bar = new Border();
            bar.Width = 48;
            bar.Height = 3;
            bar.CornerRadius = new CornerRadius(1.5);
            bar.Background = Theme.B(Theme.Accent);
            bar.Margin = new Thickness(0, 6, 0, 8);
            bar.HorizontalAlignment = HorizontalAlignment.Center;
            titles.Children.Add(bar);

            TextBlock sub = new TextBlock();
            sub.Text = "Личный помощник для Windows";
            sub.FontFamily = UiFactory.MainFont;
            sub.FontSize = 12.5;
            sub.Foreground = Theme.BA(235, 178, 180, 188);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            titles.Children.Add(sub);
            Children.Add(titles);

            // Робот Джарвис, плавно следящий за курсором мыши.
            Grid robotHost = new Grid();
            robotHost.Width = 282;
            robotHost.Height = 247;
            robotHost.HorizontalAlignment = HorizontalAlignment.Center;
            robotHost.VerticalAlignment = VerticalAlignment.Bottom;
            robotHost.Margin = new Thickness(0, 0, 0, 26);
            robotHost.RenderTransformOrigin = new Point(0.5, 0.72);

            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_robotSkew);
            tg.Children.Add(_robotTilt);
            tg.Children.Add(_robotShift);
            robotHost.RenderTransform = tg;

            Image robotImg = new Image();
            robotImg.Source = Assets.LoadResourceImage("robot.png");
            robotImg.Stretch = Stretch.Uniform;
            robotHost.Children.Add(robotImg);

            _eyeGlow = new Image();
            _eyeGlow.Source = Assets.LoadResourceImage("eye_glow.png");
            _eyeGlow.Stretch = Stretch.Uniform;
            _eyeGlow.Opacity = 0.6;
            _eyeGlow.RenderTransform = _eyeShift;
            robotHost.Children.Add(_eyeGlow);
            Children.Add(robotHost);

            // Нижний градиент и версия программы.
            Border scrim = new Border();
            scrim.VerticalAlignment = VerticalAlignment.Bottom;
            scrim.Height = 76;
            LinearGradientBrush lgb = new LinearGradientBrush(
                Color.FromArgb(0, 12, 13, 16), Color.FromArgb(238, 12, 13, 16), 90);
            scrim.Background = lgb;
            Children.Add(scrim);

            TextBlock ver = new TextBlock();
            ver.Text = "v" + AppMeta.Version + "  •  Windows 10 / 11";
            ver.FontFamily = UiFactory.MainFont;
            ver.FontSize = 11;
            ver.Foreground = Theme.BA(220, 168, 170, 178);
            ver.HorizontalAlignment = HorizontalAlignment.Center;
            ver.VerticalAlignment = VerticalAlignment.Bottom;
            ver.Margin = new Thickness(0, 0, 0, 14);
            Children.Add(ver);

            // Тонкая оранжевая грань справа.
            Rectangle edge = new Rectangle();
            edge.Width = 1.5;
            edge.HorizontalAlignment = HorizontalAlignment.Right;
            edge.Fill = Theme.BA(100, 255, 138, 60);
            Children.Add(edge);

            _timer = new DispatcherTimer(DispatcherPriority.Render);
            _timer.Interval = TimeSpan.FromMilliseconds(33);
            _timer.Tick += OnTick;
            _timer.Start();
        }

        public void SetMode(string mode)
        {
            if (mode == "installing") _speedMode = 2.0;
            else if (mode == "done") _speedMode = 0.72;
            else _speedMode = 1.0;
        }

        public void Stop()
        {
            _timer.Stop();
        }

        private static UIElement MakeArcRing(
            double cx, double cy, double r, double strokeW, double startDeg, double endDeg,
            Brush brush, RotateTransform rot)
        {
            StreamGeometry geo = new StreamGeometry();
            using (StreamGeometryContext ctx = geo.Open())
            {
                double a1 = startDeg * Math.PI / 180.0;
                double a2 = endDeg * Math.PI / 180.0;
                Point p1 = new Point(cx + r * Math.Cos(a1), cy + r * Math.Sin(a1));
                Point p2 = new Point(cx + r * Math.Cos(a2), cy + r * Math.Sin(a2));
                bool isLarge = (endDeg - startDeg) > 180.0;
                ctx.BeginFigure(p1, false, false);
                ctx.ArcTo(p2, new Size(r, r), 0, isLarge, SweepDirection.Clockwise, true, false);
            }
            geo.Freeze();

            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path();
            p.Data = geo;
            p.Stroke = brush;
            p.StrokeThickness = strokeW;
            p.StrokeStartLineCap = PenLineCap.Round;
            p.StrokeEndLineCap = PenLineCap.Round;
            rot.CenterX = cx;
            rot.CenterY = cy;
            p.RenderTransform = rot;
            return p;
        }

        private void OnTick(object sender, EventArgs e)
        {
            _phase += 0.033 * _speedMode;
            _ringOuterRot.Angle = (_ringOuterRot.Angle + 0.35 * _speedMode) % 360.0;
            _ringMidRot.Angle = (_ringMidRot.Angle - 0.52 * _speedMode) % 360.0;

            if (_orbFrames.Length > 0)
            {
                _orbPos = (_orbPos + 0.55 * _speedMode) % _orbFrames.Length;
                _orbImg.Source = _orbFrames[(int)_orbPos];
            }

            // Глобальная позиция курсора позволяет Джарвису следить за мышью по всему экрану.
            double targetX = 0.0;
            double targetY = 0.0;
            Native.POINT pt;
            if (_owner != null && _owner.IsLoaded && Native.GetCursorPos(out pt))
            {
                try
                {
                    Point local = _owner.PointFromScreen(new Point(pt.X, pt.Y));
                    double dx = (local.X - 148.0) / 420.0;
                    double dy = (local.Y - 375.0) / 300.0;
                    targetX = Clamp(dx, -1.0, 1.0);
                    targetY = Clamp(dy, -1.0, 1.0);
                }
                catch { }
            }

            // Плавное затухание, чтобы движение головы ощущалось живым и весомым.
            _curX += (targetX - _curX) * 0.14;
            _curY += (targetY - _curY) * 0.14;

            double breath = Math.Sin(_phase * 1.4) * 2.4;
            _robotShift.X = _curX * 8.5;
            _robotShift.Y = _curY * 4.5 + breath;
            _robotTilt.Angle = _curX * 3.2;
            _robotSkew.AngleX = -_curX * 1.8;
            _eyeShift.X = _curX * 2.6;
            _eyeShift.Y = _curY * 1.4;
            _eyeGlow.Opacity = 0.38 + 0.55 * (0.5 + 0.5 * Math.Sin(_phase * 2.2));

            _orbShift.X = -_curX * 3.2;
            _orbShift.Y = -_curY * 2.2;
        }

        private static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }

    internal sealed class InstallerWindow : Window
    {
        private readonly string _exePath;
        private readonly PayloadInfo _payload;
        private readonly AnimatedSidebar _sidebar;
        private readonly Grid _pagesHost;
        private readonly StackPanel _setupPage;
        private readonly Grid _progressPage;
        private readonly Grid _donePage;

        private TextBox _dirBox;
        private TextBlock _spaceText;
        private CheckBox _desktopCb;
        private CheckBox _startMenuCb;
        private CheckBox _launchCb;
        private Button _installBtn;

        private TextBlock _progTitle;
        private TextBlock _progDetail;
        private TextBlock _progPct;
        private TextBlock _progSub;
        private Border _progFill;
        private Grid _progTrack;
        private Ellipse[] _stepDots;
        private TextBlock[] _stepLabels;
        private Button _cancelBtn;

        private TextBlock _donePath;
        private TextBlock _doneShortcuts;

        private volatile bool _cancelRequested;
        private volatile bool _isInstalling;
        private string _installedDir = "";

        public InstallerWindow(string exePath, PayloadInfo payload, int previewScreen)
        {
            _exePath = exePath;
            _payload = payload;

            Title = "Установка — " + AppMeta.Name;
            Width = 892;
            Height = 572;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Icon = Assets.LoadResourceImage("icon.png");

            Grid outer = new Grid();
            outer.Margin = new Thickness(16);

            Border shell = new Border();
            shell.Width = 860;
            shell.Height = 540;
            shell.CornerRadius = new CornerRadius(16);
            shell.Background = Theme.B(Color.FromRgb(19, 20, 24));
            shell.BorderBrush = Theme.BA(48, 255, 255, 255);
            shell.BorderThickness = new Thickness(1);
            DropShadowEffect sh = new DropShadowEffect();
            sh.Color = Colors.Black;
            sh.BlurRadius = 26;
            sh.ShadowDepth = 6;
            sh.Opacity = 0.58;
            shell.Effect = sh;

            Grid root = new Grid();
            root.Width = 858;
            root.Height = 538;
            RectangleGeometry clip = new RectangleGeometry(new Rect(0, 0, 858, 538), 15, 15);
            clip.Freeze();
            root.Clip = clip;

            root.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(296) });
            root.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });

            // Лёгкая тёплая подсветка в правом верхнем углу.
            RadialGradientBrush cornerGlow = new RadialGradientBrush();
            cornerGlow.Center = new Point(0.95, 0.02);
            cornerGlow.GradientOrigin = new Point(0.95, 0.02);
            cornerGlow.RadiusX = 0.6;
            cornerGlow.RadiusY = 0.6;
            cornerGlow.GradientStops.Add(new GradientStop(Color.FromArgb(30, 255, 138, 60), 0));
            cornerGlow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 138, 60), 1));
            Border glowBg = new Border();
            glowBg.Background = cornerGlow;
            Grid.SetColumn(glowBg, 1);
            root.Children.Add(glowBg);

            _sidebar = new AnimatedSidebar(this);
            _sidebar.MouseLeftButtonDown += OnDragWindow;
            Grid.SetColumn(_sidebar, 0);
            root.Children.Add(_sidebar);

            Grid right = new Grid();
            Grid.SetColumn(right, 1);
            right.MouseLeftButtonDown += OnRightDrag;

            // Кнопки окна (свернуть / закрыть).
            StackPanel winBtns = new StackPanel();
            winBtns.Orientation = Orientation.Horizontal;
            winBtns.HorizontalAlignment = HorizontalAlignment.Right;
            winBtns.VerticalAlignment = VerticalAlignment.Top;
            winBtns.Margin = new Thickness(0, 10, 12, 0);
            Button minBtn = UiFactory.MakeWindowButton("M 0,5 L 10,5", false);
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };
            Button closeBtn = UiFactory.MakeWindowButton("M 0,0 L 10,10 M 10,0 L 0,10", true);
            closeBtn.Click += OnCloseClick;
            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(closeBtn);
            right.Children.Add(winBtns);

            _pagesHost = new Grid();
            _pagesHost.Margin = new Thickness(38, 36, 38, 28);
            _setupPage = BuildSetupPage();
            _progressPage = BuildProgressPage();
            _donePage = BuildDonePage();
            _pagesHost.Children.Add(_setupPage);
            _pagesHost.Children.Add(_progressPage);
            _pagesHost.Children.Add(_donePage);
            right.Children.Add(_pagesHost);

            root.Children.Add(right);
            shell.Child = root;
            outer.Children.Add(shell);
            Content = outer;

            Closed += delegate { _sidebar.Stop(); };

            if (previewScreen == 2) ShowProgressPagePreview();
            else if (previewScreen == 3) ShowDonePagePreview();
            else ShowPage(_setupPage, "idle");
        }

        private void OnDragWindow(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }

        private void OnRightDrag(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is Grid || e.OriginalSource is Border)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            }
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            if (_isInstalling)
            {
                _cancelRequested = true;
                _cancelBtn.IsEnabled = false;
                return;
            }
            Close();
        }

        private void ShowPage(UIElement active, string mode)
        {
            _setupPage.Visibility = active == _setupPage ? Visibility.Visible : Visibility.Collapsed;
            _progressPage.Visibility = active == _progressPage ? Visibility.Visible : Visibility.Collapsed;
            _donePage.Visibility = active == _donePage ? Visibility.Visible : Visibility.Collapsed;
            _sidebar.SetMode(mode);
        }

        private StackPanel BuildSetupPage()
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(MakeEyebrow("УСТАНОВКА"));
            sp.Children.Add(MakeHeading("Настройка Джарвиса", new Thickness(0, 4, 0, 6)));

            TextBlock sub = new TextBlock();
            sub.Text = "Можно подключить любой ИИ по API-ключу — Python не нужен.";
            sub.FontFamily = UiFactory.MainFont;
            sub.FontSize = 13;
            sub.Foreground = Theme.B(Theme.TextMuted);
            sub.Margin = new Thickness(0, 0, 0, 22);
            sp.Children.Add(sub);

            sp.Children.Add(MakeSectionLabel("ЧТО ВНУТРИ"));
            WrapPanel chips = new WrapPanel();
            chips.Margin = new Thickness(0, 8, 0, 20);
            chips.Children.Add(UiFactory.MakeChip("Любой ИИ по API-ключу", Theme.Accent));
            chips.Children.Add(UiFactory.MakeChip("Встроенный GigaChat", Theme.Gold));
            chips.Children.Add(UiFactory.MakeChip("8 3D-игр", Theme.AccentSoft));
            chips.Children.Add(UiFactory.MakeChip("Живой и офлайн-голос", Theme.Gold));
            chips.Children.Add(UiFactory.MakeChip("Документы и видео", Theme.Accent));
            chips.Children.Add(UiFactory.MakeChip("Без блокировки DLL", Theme.OkGreen));
            sp.Children.Add(chips);

            sp.Children.Add(MakeSectionLabel("ПАПКА УСТАНОВКИ"));
            Grid dirRow = new Grid();
            dirRow.Margin = new Thickness(0, 8, 0, 8);
            dirRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(10) });
            dirRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(96) });

            Border boxBorder = new Border();
            boxBorder.Background = Theme.BA(225, 9, 10, 13);
            boxBorder.BorderBrush = Theme.BA(48, 255, 255, 255);
            boxBorder.BorderThickness = new Thickness(1);
            boxBorder.CornerRadius = new CornerRadius(10);
            boxBorder.Height = 42;
            boxBorder.Padding = new Thickness(12, 0, 12, 0);

            _dirBox = new TextBox();
            _dirBox.Text = SystemHelper.DefaultInstallDir();
            _dirBox.Background = Brushes.Transparent;
            _dirBox.BorderThickness = new Thickness(0);
            _dirBox.Foreground = Theme.B(Theme.TextMain);
            _dirBox.CaretBrush = Theme.B(Theme.Accent);
            _dirBox.FontFamily = UiFactory.MainFont;
            _dirBox.FontSize = 12.6;
            _dirBox.VerticalContentAlignment = VerticalAlignment.Center;
            _dirBox.TextChanged += delegate { UpdateDiskSpace(); };
            boxBorder.Child = _dirBox;
            Grid.SetColumn(boxBorder, 0);
            dirRow.Children.Add(boxBorder);

            Button browseBtn = UiFactory.MakeButton("Обзор…", "glass", 13, 42, "");
            browseBtn.Click += OnBrowse;
            Grid.SetColumn(browseBtn, 2);
            dirRow.Children.Add(browseBtn);
            sp.Children.Add(dirRow);

            _spaceText = new TextBlock();
            _spaceText.FontFamily = UiFactory.MainFont;
            _spaceText.FontSize = 11.8;
            _spaceText.Foreground = Theme.B(Theme.TextMuted);
            _spaceText.Margin = new Thickness(0, 0, 0, 22);
            sp.Children.Add(_spaceText);

            sp.Children.Add(MakeSectionLabel("ЯРЛЫКИ"));
            StackPanel cbRow = new StackPanel();
            cbRow.Orientation = Orientation.Horizontal;
            cbRow.Margin = new Thickness(0, 10, 0, 0);
            _desktopCb = UiFactory.MakeCheckBox("На рабочем столе", true);
            _desktopCb.Margin = new Thickness(0, 0, 28, 0);
            _startMenuCb = UiFactory.MakeCheckBox("В меню «Пуск»", true);
            cbRow.Children.Add(_desktopCb);
            cbRow.Children.Add(_startMenuCb);
            sp.Children.Add(cbRow);

            Rectangle div = new Rectangle();
            div.Height = 1;
            div.Fill = Theme.BA(26, 255, 255, 255);
            div.Margin = new Thickness(0, 34, 0, 16);
            sp.Children.Add(div);

            Grid footer = new Grid();
            TextBlock hint = new TextBlock();
            hint.Text = "Без прав администратора • можно любой диск";
            hint.FontFamily = UiFactory.MainFont;
            hint.FontSize = 11;
            hint.Foreground = Theme.B(Theme.TextDim);
            hint.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(hint);

            _installBtn = UiFactory.MakeButton("Установить", "primary", 14, 44, "");
            _installBtn.Width = 164;
            _installBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _installBtn.Click += OnStartInstall;
            footer.Children.Add(_installBtn);
            sp.Children.Add(footer);

            UpdateDiskSpace();
            return sp;
        }

        private Grid BuildProgressPage()
        {
            Grid g = new Grid();
            StackPanel top = new StackPanel();
            top.Children.Add(MakeEyebrow("ИДЁТ УСТАНОВКА"));
            _progTitle = MakeHeading("Устанавливаем Джарвиса…", new Thickness(0, 4, 0, 6));
            top.Children.Add(_progTitle);

            _progDetail = new TextBlock();
            _progDetail.Text = "Подготовка…";
            _progDetail.FontFamily = UiFactory.MainFont;
            _progDetail.FontSize = 12;
            _progDetail.Foreground = Theme.B(Theme.TextMuted);
            _progDetail.TextTrimming = TextTrimming.CharacterEllipsis;
            _progDetail.Margin = new Thickness(0, 0, 0, 22);
            top.Children.Add(_progDetail);

            Grid barRow = new Grid();
            barRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
            barRow.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(60) });

            _progTrack = new Grid();
            _progTrack.Height = 12;
            _progTrack.VerticalAlignment = VerticalAlignment.Center;
            Border trackBg = new Border();
            trackBg.Background = Theme.BA(24, 255, 255, 255);
            trackBg.CornerRadius = new CornerRadius(6);
            _progTrack.Children.Add(trackBg);

            _progFill = new Border();
            _progFill.HorizontalAlignment = HorizontalAlignment.Left;
            _progFill.Width = 0;
            _progFill.CornerRadius = new CornerRadius(6);
            LinearGradientBrush fillBrush = new LinearGradientBrush(Theme.Accent, Theme.AccentSoft, 0);
            _progFill.Background = fillBrush;
            DropShadowEffect pGlow = new DropShadowEffect();
            pGlow.Color = Theme.Accent;
            pGlow.BlurRadius = 12;
            pGlow.ShadowDepth = 0;
            pGlow.Opacity = 0.55;
            _progFill.Effect = pGlow;
            _progTrack.Children.Add(_progFill);
            Grid.SetColumn(_progTrack, 0);
            barRow.Children.Add(_progTrack);

            _progPct = new TextBlock();
            _progPct.Text = "0%";
            _progPct.FontFamily = UiFactory.MainFont;
            _progPct.FontSize = 19;
            _progPct.FontWeight = FontWeights.Bold;
            _progPct.Foreground = Theme.B(Theme.TextMain);
            _progPct.HorizontalAlignment = HorizontalAlignment.Right;
            _progPct.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(_progPct, 1);
            barRow.Children.Add(_progPct);
            top.Children.Add(barRow);

            _progSub = new TextBlock();
            _progSub.Text = "Проверяем целостность архива…";
            _progSub.FontFamily = UiFactory.MainFont;
            _progSub.FontSize = 11.8;
            _progSub.Foreground = Theme.B(Theme.TextDim);
            _progSub.Margin = new Thickness(0, 8, 0, 24);
            top.Children.Add(_progSub);

            string[] labels = new string[]
            {
                "Проверка системы (WebView2 и .NET Framework)",
                "Распаковка программы и исходного кода",
                "Создание ярлыков и регистрация в Windows",
            };
            _stepDots = new Ellipse[labels.Length];
            _stepLabels = new TextBlock[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                StackPanel row = new StackPanel();
                row.Orientation = Orientation.Horizontal;
                row.Margin = new Thickness(0, 0, 0, 12);
                Ellipse dot = new Ellipse();
                dot.Width = 14;
                dot.Height = 14;
                dot.StrokeThickness = 1.5;
                dot.Margin = new Thickness(0, 0, 11, 0);
                dot.VerticalAlignment = VerticalAlignment.Center;
                TextBlock lbl = new TextBlock();
                lbl.Text = labels[i];
                lbl.FontFamily = UiFactory.MainFont;
                lbl.FontSize = 12.6;
                lbl.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(dot);
                row.Children.Add(lbl);
                top.Children.Add(row);
                _stepDots[i] = dot;
                _stepLabels[i] = lbl;
            }
            SetStepState(0, "active");
            SetStepState(1, "wait");
            SetStepState(2, "wait");

            Border supportCard = UiFactory.MakeGlassCard(true);
            supportCard.Margin = new Thickness(0, 14, 0, 0);
            Grid sh = (Grid)supportCard.Child;
            StackPanel sc = new StackPanel();
            sc.Margin = new Thickness(18, 16, 18, 16);
            TextBlock st = new TextBlock();
            st.Text = "Пока Джарвис ставится — поддержи проект";
            st.FontFamily = UiFactory.MainFont;
            st.FontSize = 13.5;
            st.FontWeight = FontWeights.SemiBold;
            st.Foreground = Theme.B(Theme.TextMain);
            sc.Children.Add(st);
            TextBlock sd = new TextBlock();
            sd.Text = "Звезда и подписка помогают развитию. Это необязательно.";
            sd.FontFamily = UiFactory.MainFont;
            sd.FontSize = 11.8;
            sd.Foreground = Theme.B(Theme.TextMuted);
            sd.Margin = new Thickness(0, 3, 0, 12);
            sc.Children.Add(sd);

            Grid btns = new Grid();
            btns.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
            btns.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(10) });
            btns.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
            Button starBtn = UiFactory.MakeButton("Поставить звезду", "gold", 12, 36, "star");
            starBtn.Click += delegate { SystemHelper.OpenUrl(AppMeta.RepoUrl); };
            Button followBtn = UiFactory.MakeButton("Подписаться на автора", "glass", 12, 36, "user");
            followBtn.Click += delegate { SystemHelper.OpenUrl(AppMeta.AuthorUrl); };
            Grid.SetColumn(starBtn, 0);
            Grid.SetColumn(followBtn, 2);
            btns.Children.Add(starBtn);
            btns.Children.Add(followBtn);
            sc.Children.Add(btns);
            sh.Children.Add(sc);
            top.Children.Add(supportCard);

            g.Children.Add(top);

            StackPanel bottom = new StackPanel();
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            Rectangle div = new Rectangle();
            div.Height = 1;
            div.Fill = Theme.BA(26, 255, 255, 255);
            div.Margin = new Thickness(0, 0, 0, 14);
            bottom.Children.Add(div);

            Grid footer = new Grid();
            TextBlock hint = new TextBlock();
            hint.Text = "Не закрывайте окно до конца распаковки";
            hint.FontFamily = UiFactory.MainFont;
            hint.FontSize = 11;
            hint.Foreground = Theme.B(Theme.TextDim);
            hint.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(hint);

            _cancelBtn = UiFactory.MakeButton("Отмена", "muted", 13, 42, "");
            _cancelBtn.Width = 128;
            _cancelBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _cancelBtn.Click += OnCloseClick;
            footer.Children.Add(_cancelBtn);
            bottom.Children.Add(footer);
            g.Children.Add(bottom);
            return g;
        }

        private Grid BuildDonePage()
        {
            Grid g = new Grid();
            StackPanel top = new StackPanel();

            Border badge = new Border();
            badge.Width = 54;
            badge.Height = 54;
            badge.CornerRadius = new CornerRadius(27);
            badge.Background = Theme.BA(36, 98, 210, 146);
            badge.BorderBrush = Theme.BA(215, 98, 210, 146);
            badge.BorderThickness = new Thickness(2);
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            badge.Margin = new Thickness(0, 8, 0, 16);
            DropShadowEffect glow = new DropShadowEffect();
            glow.Color = Theme.OkGreen;
            glow.BlurRadius = 18;
            glow.ShadowDepth = 0;
            glow.Opacity = 0.42;
            badge.Effect = glow;
            System.Windows.Shapes.Path tick = new System.Windows.Shapes.Path();
            tick.Data = Geometry.Parse("M 0,10 L 8,18 L 24,0");
            tick.Stroke = Theme.B(Theme.OkGreen);
            tick.StrokeThickness = 3.2;
            tick.StrokeStartLineCap = PenLineCap.Round;
            tick.StrokeEndLineCap = PenLineCap.Round;
            tick.StrokeLineJoin = PenLineJoin.Round;
            tick.HorizontalAlignment = HorizontalAlignment.Center;
            tick.VerticalAlignment = VerticalAlignment.Center;
            badge.Child = tick;
            top.Children.Add(badge);

            top.Children.Add(MakeHeading("Джарвис готов к работе", new Thickness(0, 0, 0, 6)));
            _donePath = new TextBlock();
            _donePath.FontFamily = UiFactory.MainFont;
            _donePath.FontSize = 12;
            _donePath.Foreground = Theme.B(Theme.TextMuted);
            _donePath.TextTrimming = TextTrimming.CharacterEllipsis;
            _donePath.Margin = new Thickness(0, 0, 0, 18);
            top.Children.Add(_donePath);

            Border infoCard = UiFactory.MakeGlassCard(false);
            StackPanel ic = new StackPanel();
            ic.Margin = new Thickness(18, 14, 18, 14);
            ic.Children.Add(MakeDoneLine("Файлы распакованы чисто — без блокировки Windows"));
            _doneShortcuts = MakeDoneText("Ярлыки созданы на рабочем столе и в меню «Пуск»");
            ic.Children.Add(WrapDoneRow(_doneShortcuts));
            ic.Children.Add(MakeDoneLine("Свой API-ключ ИИ можно указать в «Настройки» → «ИИ»"));
            ((Grid)infoCard.Child).Children.Add(ic);
            top.Children.Add(infoCard);

            _launchCb = UiFactory.MakeCheckBox("Запустить Джарвиса сразу после закрытия", true);
            _launchCb.Margin = new Thickness(0, 20, 0, 18);
            top.Children.Add(_launchCb);

            Border supportCard = UiFactory.MakeGlassCard(true);
            Grid sh = (Grid)supportCard.Child;
            Grid sr = new Grid();
            sr.Margin = new Thickness(18, 14, 16, 14);
            sr.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(1, GridUnitType.Star) });
            sr.ColumnDefinitions.Add(new ColumnDefinition() { Width = GridLength.Auto });
            sr.ColumnDefinitions.Add(new ColumnDefinition() { Width = new GridLength(8) });
            sr.ColumnDefinitions.Add(new ColumnDefinition() { Width = GridLength.Auto });
            TextBlock st = new TextBlock();
            st.Text = "Понравился проект?";
            st.FontFamily = UiFactory.MainFont;
            st.FontSize = 13;
            st.FontWeight = FontWeights.SemiBold;
            st.Foreground = Theme.B(Theme.TextMain);
            st.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(st, 0);
            sr.Children.Add(st);
            Button starBtn = UiFactory.MakeButton("Звезда", "gold", 12, 36, "star");
            starBtn.Click += delegate { SystemHelper.OpenUrl(AppMeta.RepoUrl); };
            Grid.SetColumn(starBtn, 1);
            sr.Children.Add(starBtn);
            Button followBtn = UiFactory.MakeButton("Подписаться", "glass", 12, 36, "user");
            followBtn.Click += delegate { SystemHelper.OpenUrl(AppMeta.AuthorUrl); };
            Grid.SetColumn(followBtn, 3);
            sr.Children.Add(followBtn);
            sh.Children.Add(sr);
            top.Children.Add(supportCard);

            g.Children.Add(top);

            StackPanel bottom = new StackPanel();
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            Rectangle div = new Rectangle();
            div.Height = 1;
            div.Fill = Theme.BA(26, 255, 255, 255);
            div.Margin = new Thickness(0, 0, 0, 14);
            bottom.Children.Add(div);

            Grid footer = new Grid();
            TextBlock hint = new TextBlock();
            hint.Text = "Удалить программу можно в «Приложениях» Windows";
            hint.FontFamily = UiFactory.MainFont;
            hint.FontSize = 11;
            hint.Foreground = Theme.B(Theme.TextDim);
            hint.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(hint);

            Button finishBtn = UiFactory.MakeButton("Готово", "primary", 14, 44, "");
            finishBtn.Width = 164;
            finishBtn.HorizontalAlignment = HorizontalAlignment.Right;
            finishBtn.Click += OnFinish;
            footer.Children.Add(finishBtn);
            bottom.Children.Add(footer);
            g.Children.Add(bottom);
            return g;
        }

        private void ShowProgressPagePreview()
        {
            ShowPage(_progressPage, "installing");
            _progDetail.Text = @"Распаковка файлов  ·  _internal\voice_models\vosk_ru";
            _progPct.Text = "64%";
            _progSub.Text = "422 из 660 МБ   •   осталось примерно 7 сек";
            _progFill.Width = 428 * 0.64;
            SetStepState(0, "done");
            SetStepState(1, "active");
            SetStepState(2, "wait");
        }

        private void ShowDonePagePreview()
        {
            ShowPage(_donePage, "done");
            _donePath.Text = "Установлен в " + SystemHelper.DefaultInstallDir();
        }

        private void SetStepState(int index, string state)
        {
            Ellipse dot = _stepDots[index];
            TextBlock lbl = _stepLabels[index];
            if (state == "done")
            {
                dot.Fill = Theme.BA(55, 98, 210, 146);
                dot.Stroke = Theme.B(Theme.OkGreen);
                lbl.Foreground = Theme.BA(230, 163, 164, 169);
            }
            else if (state == "active")
            {
                dot.Fill = Theme.B(Theme.Accent);
                dot.Stroke = Theme.BA(200, 255, 208, 168);
                lbl.Foreground = Theme.B(Theme.TextMain);
            }
            else
            {
                dot.Fill = Theme.BA(10, 255, 255, 255);
                dot.Stroke = Theme.BA(48, 255, 255, 255);
                lbl.Foreground = Theme.B(Theme.TextDim);
            }
        }

        private void UpdateDiskSpace()
        {
            string dir = (_dirBox.Text ?? "").Trim();
            long free = SystemHelper.GetFreeBytes(dir);
            double needMb = AppMeta.ApproxUnpackedBytes / (1024.0 * 1024.0);
            if (free < 0)
            {
                _spaceText.Text = string.Format("Нужно ~{0:F0} МБ  •  выберите доступный диск", needMb);
                _spaceText.Foreground = Theme.B(Theme.Danger);
                _installBtn.IsEnabled = false;
                return;
            }
            string root = IOPath.GetPathRoot(IOPath.GetFullPath(dir)).TrimEnd('\\', ':');
            double freeGb = free / (1024.0 * 1024.0 * 1024.0);
            _spaceText.Inlines.Clear();
            if (free < AppMeta.ApproxUnpackedBytes + 120L * 1024L * 1024L)
            {
                _spaceText.Text = string.Format("Не хватает места: нужно ~{0:F0} МБ, свободно {1:F1} ГБ на {2}:",
                    needMb, freeGb, root);
                _spaceText.Foreground = Theme.B(Theme.Danger);
                _installBtn.IsEnabled = false;
                return;
            }
            System.Windows.Documents.Run dot = new System.Windows.Documents.Run("●  ");
            dot.Foreground = Theme.B(Theme.OkGreen);
            _spaceText.Inlines.Add(dot);
            _spaceText.Inlines.Add(new System.Windows.Documents.Run(string.Format(
                "Нужно ~{0:F0} МБ   •   Свободно на диске {1}:  {2:F1} ГБ", needMb, root, freeGb)));
            _spaceText.Foreground = Theme.B(Theme.TextMuted);
            _installBtn.IsEnabled = dir.Length >= 3;
        }

        private void OnBrowse(object sender, RoutedEventArgs e)
        {
            using (Forms.FolderBrowserDialog dlg = new Forms.FolderBrowserDialog())
            {
                dlg.Description = "Выберите папку для установки Джарвиса";
                dlg.ShowNewFolderButton = true;
                if (Directory.Exists(_dirBox.Text)) dlg.SelectedPath = _dirBox.Text;
                if (dlg.ShowDialog() == Forms.DialogResult.OK && !string.IsNullOrEmpty(dlg.SelectedPath))
                {
                    string chosen = dlg.SelectedPath.Trim();
                    // Если выбран корень диска (например D:\), добавляем папку Jarvis.
                    string root = IOPath.GetPathRoot(chosen);
                    if (string.Equals(chosen.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        chosen = IOPath.Combine(chosen, "Jarvis");
                    _dirBox.Text = chosen;
                }
            }
        }

        private void OnStartInstall(object sender, RoutedEventArgs e)
        {
            if (_payload == null)
            {
                MessageBox.Show("В этом файле нет архива с программой.", AppMeta.Name,
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            string dir = (_dirBox.Text ?? "").Trim();
            if (dir.Length < 3)
            {
                MessageBox.Show("Укажите папку для установки.", AppMeta.Name,
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!SystemHelper.HasWebView2())
            {
                MessageBoxResult r = MessageBox.Show(
                    "Не найден Microsoft Edge WebView2 (нужен для окна Джарвиса).\nОткрыть страницу загрузки Microsoft?",
                    AppMeta.Name, MessageBoxButton.YesNo, MessageBoxImage.Information);
                if (r == MessageBoxResult.Yes) SystemHelper.OpenUrl(AppMeta.WebView2Url);
            }
            if (!SystemHelper.HasDotNet472())
            {
                MessageBox.Show(
                    "Обнаружена старая версия .NET Framework. Для окна Джарвиса нужен .NET Framework 4.7.2 или новее.",
                    AppMeta.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            }

            bool makeDesktop = _desktopCb.IsChecked == true;
            bool makeStart = _startMenuCb.IsChecked == true;
            _installedDir = IOPath.GetFullPath(dir);
            _isInstalling = true;
            _cancelRequested = false;
            ShowPage(_progressPage, "installing");

            Thread worker = new Thread(delegate ()
            {
                string err = InstallEngine.Run(
                    _exePath, _payload, _installedDir, makeDesktop, makeStart,
                    delegate () { return _cancelRequested; },
                    delegate (int step, double pct, string detail, string sub)
                    {
                        Dispatcher.BeginInvoke(new Action(delegate ()
                        {
                            double trackW = _progTrack.ActualWidth > 0 ? _progTrack.ActualWidth : 428;
                            _progFill.Width = trackW * Math.Max(0, Math.Min(1, pct));
                            _progPct.Text = ((int)Math.Round(pct * 100)) + "%";
                            _progDetail.Text = detail;
                            _progSub.Text = sub;
                            for (int i = 0; i < 3; i++)
                                SetStepState(i, i < step ? "done" : (i == step ? "active" : "wait"));
                        }));
                    });

                Dispatcher.BeginInvoke(new Action(delegate ()
                {
                    _isInstalling = false;
                    if (_cancelRequested)
                    {
                        ShowPage(_setupPage, "idle");
                        _cancelBtn.IsEnabled = true;
                        return;
                    }
                    if (!string.IsNullOrEmpty(err))
                    {
                        MessageBox.Show("Установка не завершилась:\n" + err, AppMeta.Name,
                            MessageBoxButton.OK, MessageBoxImage.Error);
                        ShowPage(_setupPage, "idle");
                        _cancelBtn.IsEnabled = true;
                        return;
                    }
                    _donePath.Text = "Установлен в " + _installedDir;
                    _doneShortcuts.Text = (makeDesktop && makeStart)
                        ? "Ярлыки созданы на рабочем столе и в меню «Пуск»"
                        : makeDesktop ? "Ярлык создан на рабочем столе"
                        : makeStart ? "Ярлык создан в меню «Пуск»"
                        : "Ярлыки не создавались по вашему выбору";
                    ShowPage(_donePage, "done");
                }));
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void OnFinish(object sender, RoutedEventArgs e)
        {
            if (_launchCb.IsChecked == true && !string.IsNullOrEmpty(_installedDir))
            {
                string exe = IOPath.Combine(_installedDir, "jarvis.exe");
                if (File.Exists(exe))
                {
                    try
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(exe);
                        psi.WorkingDirectory = _installedDir;
                        Process.Start(psi);
                    }
                    catch { }
                }
            }
            Close();
        }

        private static TextBlock MakeEyebrow(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = UiFactory.MainFont;
            tb.FontSize = 11;
            tb.FontWeight = FontWeights.Bold;
            tb.Foreground = Theme.B(Theme.Accent);
            return tb;
        }

        private static TextBlock MakeHeading(string text, Thickness margin)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = UiFactory.MainFont;
            tb.FontSize = 25;
            tb.FontWeight = FontWeights.Bold;
            tb.Foreground = Theme.B(Theme.TextMain);
            tb.Margin = margin;
            return tb;
        }

        private static TextBlock MakeSectionLabel(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = UiFactory.MainFont;
            tb.FontSize = 10.2;
            tb.FontWeight = FontWeights.Bold;
            tb.Foreground = Theme.B(Theme.TextDim);
            return tb;
        }

        private static TextBlock MakeDoneText(string text)
        {
            TextBlock tb = new TextBlock();
            tb.Text = text;
            tb.FontFamily = UiFactory.MainFont;
            tb.FontSize = 12.6;
            tb.Foreground = Theme.BA(240, 244, 244, 245);
            return tb;
        }

        private static FrameworkElement WrapDoneRow(TextBlock tb)
        {
            StackPanel row = new StackPanel();
            row.Orientation = Orientation.Horizontal;
            row.Margin = new Thickness(0, 4, 0, 4);
            Ellipse dot = new Ellipse();
            dot.Width = 6;
            dot.Height = 6;
            dot.Fill = Theme.B(Theme.OkGreen);
            dot.Margin = new Thickness(0, 0, 10, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(dot);
            row.Children.Add(tb);
            return row;
        }

        private static FrameworkElement MakeDoneLine(string text)
        {
            return WrapDoneRow(MakeDoneText(text));
        }
    }

    internal static class InstallEngine
    {
        public delegate bool CancelCheck();
        public delegate void ProgressCallback(int step, double pct, string detail, string sub);

        public static string Run(
            string exePath, PayloadInfo payload, string installDir, bool makeDesktop, bool makeStart,
            CancelCheck isCancelled, ProgressCallback onProgress)
        {
            try
            {
                if (onProgress != null) onProgress(0, 0.02, "Проверка целостности архива…", "SHA-256");
                SystemHelper.StopJarvisInFolder(installDir);
                Directory.CreateDirectory(installDir);

                using (FileStream fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    using (SHA256 sha = SHA256.Create())
                    {
                        byte[] buf = new byte[1024 * 1024];
                        long checkedBytes = 0;
                        fs.Seek(payload.Offset, SeekOrigin.Begin);
                        while (checkedBytes < payload.Length)
                        {
                            if (isCancelled != null && isCancelled()) return "";
                            int want = (int)Math.Min(buf.Length, payload.Length - checkedBytes);
                            int got = fs.Read(buf, 0, want);
                            if (got <= 0) break;
                            sha.TransformBlock(buf, 0, got, null, 0);
                            checkedBytes += got;
                            if (onProgress != null && checkedBytes % (16 * 1024 * 1024) == 0)
                            {
                                double p = 0.02 + 0.06 * ((double)checkedBytes / payload.Length);
                                onProgress(0, p, "Проверка целостности архива…",
                                    string.Format("{0:F0} / {1:F0} МБ", checkedBytes / 1048576.0, payload.Length / 1048576.0));
                            }
                        }
                        sha.TransformFinalBlock(new byte[0], 0, 0);
                        if (!SystemHelper.IsSameBytes(sha.Hash, payload.Sha256))
                            return "Файл установщика повреждён (не совпала контрольная сумма). Скачайте его заново.";
                    }

                    string fullRoot = IOPath.GetFullPath(installDir).TrimEnd('\\') + "\\";
                    long totalUnpacked = 0;
                    long doneUnpacked = 0;
                    Stopwatch sw = Stopwatch.StartNew();
                    byte[] copyBuf = new byte[256 * 1024];

                    using (SubStream sub = new SubStream(fs, payload.Offset, payload.Length))
                    using (ZipArchive zip = new ZipArchive(sub, ZipArchiveMode.Read, true))
                    {
                        foreach (ZipArchiveEntry e in zip.Entries) totalUnpacked += e.Length;
                        if (totalUnpacked <= 0) totalUnpacked = 1;

                        int lastUpdateTick = 0;
                        foreach (ZipArchiveEntry entry in zip.Entries)
                        {
                            if (isCancelled != null && isCancelled()) return "";
                            string rel = entry.FullName.Replace('/', '\\');
                            string dest = IOPath.GetFullPath(IOPath.Combine(installDir, rel));
                            if (!dest.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                                return "В архиве найден небезопасный путь: " + entry.FullName;

                            if (string.IsNullOrEmpty(entry.Name))
                            {
                                Directory.CreateDirectory(dest);
                                continue;
                            }
                            string parent = IOPath.GetDirectoryName(dest);
                            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                            using (Stream src = entry.Open())
                            using (FileStream dst = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                int read;
                                while ((read = src.Read(copyBuf, 0, copyBuf.Length)) > 0)
                                {
                                    dst.Write(copyBuf, 0, read);
                                    doneUnpacked += read;
                                    int nowTick = Environment.TickCount;
                                    if (onProgress != null && Math.Abs(nowTick - lastUpdateTick) >= 75)
                                    {
                                        lastUpdateTick = nowTick;
                                        double frac = (double)doneUnpacked / totalUnpacked;
                                        double pct = 0.08 + 0.87 * frac;
                                        double sec = Math.Max(0.2, sw.Elapsed.TotalSeconds);
                                        double speed = doneUnpacked / sec;
                                        double eta = speed > 1 ? Math.Max(0, (totalUnpacked - doneUnpacked) / speed) : 0;
                                        string subText = string.Format("{0:F0} из {1:F0} МБ   •   осталось примерно {2:F0} сек",
                                            doneUnpacked / 1048576.0, totalUnpacked / 1048576.0, eta);
                                        onProgress(1, pct, "Распаковка файлов  ·  " + rel, subText);
                                    }
                                }
                            }
                        }
                    }

                    // Копируем только лёгкую оболочку установщика (без архива) как uninstall.exe.
                    if (onProgress != null) onProgress(2, 0.96, "Создание ярлыков и деинсталлятора…", "Завершение…");
                    string uninstPath = IOPath.Combine(installDir, "uninstall.exe");
                    fs.Seek(0, SeekOrigin.Begin);
                    using (FileStream unOut = new FileStream(uninstPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] stubBuf = new byte[128 * 1024];
                        long left = payload.Offset;
                        while (left > 0)
                        {
                            int n = fs.Read(stubBuf, 0, (int)Math.Min(stubBuf.Length, left));
                            if (n <= 0) break;
                            unOut.Write(stubBuf, 0, n);
                            left -= n;
                        }
                    }

                    string jarvisExe = IOPath.Combine(installDir, "jarvis.exe");
                    if (makeDesktop) SystemHelper.CreateShortcut(SystemHelper.DesktopShortcutPath(), jarvisExe, installDir);
                    if (makeStart) SystemHelper.CreateShortcut(SystemHelper.StartMenuShortcutPath(), jarvisExe, installDir);
                    SystemHelper.WriteShortcutsMarker(jarvisExe);
                    SystemHelper.RegisterUninstall(installDir, totalUnpacked);
                }

                if (onProgress != null) onProgress(3, 1.0, "Готово", "");
                return "";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }
    }

    internal sealed class UninstallWindow : Window
    {
        private readonly string _installDir;

        public UninstallWindow(string installDir)
        {
            _installDir = installDir;
            Title = "Удаление — " + AppMeta.Name;
            Width = 592;
            Height = 372;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Icon = Assets.LoadResourceImage("icon.png");

            Grid outer = new Grid();
            outer.Margin = new Thickness(16);

            Border shell = new Border();
            shell.Width = 560;
            shell.Height = 340;
            shell.CornerRadius = new CornerRadius(16);
            shell.Background = Theme.B(Color.FromRgb(19, 20, 24));
            shell.BorderBrush = Theme.BA(48, 255, 255, 255);
            shell.BorderThickness = new Thickness(1);
            DropShadowEffect sh = new DropShadowEffect();
            sh.Color = Colors.Black;
            sh.BlurRadius = 24;
            sh.ShadowDepth = 6;
            sh.Opacity = 0.56;
            shell.Effect = sh;
            shell.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };

            Grid root = new Grid();
            root.Margin = new Thickness(34, 26, 34, 24);

            StackPanel winBtns = new StackPanel();
            winBtns.Orientation = Orientation.Horizontal;
            winBtns.HorizontalAlignment = HorizontalAlignment.Right;
            winBtns.VerticalAlignment = VerticalAlignment.Top;
            winBtns.Margin = new Thickness(0, -12, -16, 0);
            Button minBtn = UiFactory.MakeWindowButton("M 0,5 L 10,5", false);
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };
            Button closeBtn = UiFactory.MakeWindowButton("M 0,0 L 10,10 M 10,0 L 0,10", true);
            closeBtn.Click += delegate { Close(); };
            winBtns.Children.Add(minBtn);
            winBtns.Children.Add(closeBtn);
            root.Children.Add(winBtns);

            StackPanel sp = new StackPanel();
            StackPanel hdr = new StackPanel();
            hdr.Orientation = Orientation.Horizontal;
            hdr.Margin = new Thickness(0, 0, 0, 20);
            Image icon = new Image();
            icon.Source = Assets.LoadResourceImage("icon.png");
            icon.Width = 36;
            icon.Height = 36;
            icon.Margin = new Thickness(0, 0, 12, 0);
            hdr.Children.Add(icon);
            StackPanel htxt = new StackPanel();
            htxt.VerticalAlignment = VerticalAlignment.Center;
            TextBlock ey = new TextBlock();
            ey.Text = "УДАЛЕНИЕ ПРОГРАММЫ";
            ey.FontFamily = UiFactory.MainFont;
            ey.FontSize = 10;
            ey.FontWeight = FontWeights.Bold;
            ey.Foreground = Theme.B(Theme.Danger);
            TextBlock nm = new TextBlock();
            nm.Text = AppMeta.Name + "  v" + AppMeta.Version;
            nm.FontFamily = UiFactory.MainFont;
            nm.FontSize = 14;
            nm.FontWeight = FontWeights.Bold;
            nm.Foreground = Theme.B(Theme.TextMain);
            htxt.Children.Add(ey);
            htxt.Children.Add(nm);
            hdr.Children.Add(htxt);
            sp.Children.Add(hdr);

            TextBlock q = new TextBlock();
            q.Text = "Удалить Джарвиса с компьютера?";
            q.FontFamily = UiFactory.MainFont;
            q.FontSize = 22;
            q.FontWeight = FontWeights.Bold;
            q.Foreground = Theme.B(Theme.TextMain);
            q.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(q);

            TextBlock desc = new TextBlock();
            desc.Text = "Будут удалены программа и ярлыки из папки:";
            desc.FontFamily = UiFactory.MainFont;
            desc.FontSize = 13;
            desc.Foreground = Theme.B(Theme.TextMuted);
            desc.Margin = new Thickness(0, 0, 0, 8);
            sp.Children.Add(desc);

            Border pathBox = new Border();
            pathBox.Background = Theme.BA(225, 9, 10, 13);
            pathBox.BorderBrush = Theme.BA(32, 255, 255, 255);
            pathBox.BorderThickness = new Thickness(1);
            pathBox.CornerRadius = new CornerRadius(9);
            pathBox.Padding = new Thickness(12, 8, 12, 8);
            pathBox.Margin = new Thickness(0, 0, 0, 12);
            TextBlock pb = new TextBlock();
            pb.Text = _installDir;
            pb.FontFamily = UiFactory.MainFont;
            pb.FontSize = 12;
            pb.Foreground = Theme.BA(235, 244, 244, 245);
            pb.TextTrimming = TextTrimming.CharacterEllipsis;
            pathBox.Child = pb;
            sp.Children.Add(pathBox);

            Border safe = UiFactory.MakeGlassCard(false);
            StackPanel sc = new StackPanel();
            sc.Orientation = Orientation.Horizontal;
            sc.Margin = new Thickness(14, 11, 14, 11);
            Ellipse dot = new Ellipse();
            dot.Width = 7;
            dot.Height = 7;
            dot.Fill = Theme.B(Theme.OkGreen);
            dot.Margin = new Thickness(0, 0, 9, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            TextBlock st = new TextBlock();
            st.Text = "Ваши чаты, память, настройки и файлы в «Документах» останутся.";
            st.FontFamily = UiFactory.MainFont;
            st.FontSize = 11.8;
            st.Foreground = Theme.BA(235, 244, 244, 245);
            sc.Children.Add(dot);
            sc.Children.Add(st);
            ((Grid)safe.Child).Children.Add(sc);
            sp.Children.Add(safe);
            root.Children.Add(sp);

            StackPanel bottom = new StackPanel();
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            Rectangle div = new Rectangle();
            div.Height = 1;
            div.Fill = Theme.BA(26, 255, 255, 255);
            div.Margin = new Thickness(0, 0, 0, 14);
            bottom.Children.Add(div);

            StackPanel btns = new StackPanel();
            btns.Orientation = Orientation.Horizontal;
            btns.HorizontalAlignment = HorizontalAlignment.Right;
            Button cancelBtn = UiFactory.MakeButton("Отмена", "glass", 13, 40, "");
            cancelBtn.Width = 120;
            cancelBtn.Margin = new Thickness(0, 0, 12, 0);
            cancelBtn.Click += delegate { Close(); };
            Button delBtn = UiFactory.MakeButton("Удалить", "danger", 13, 40, "");
            delBtn.Width = 132;
            delBtn.Click += delegate
            {
                UninstallEngine.Run(_installDir);
                Close();
            };
            btns.Children.Add(cancelBtn);
            btns.Children.Add(delBtn);
            bottom.Children.Add(btns);
            root.Children.Add(bottom);

            shell.Child = root;
            outer.Children.Add(shell);
            Content = outer;
        }
    }

    internal static class UninstallEngine
    {
        public static void Run(string installDir)
        {
            if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir))
            {
                SystemHelper.UnregisterUninstall();
                return;
            }
            SystemHelper.StopJarvisInFolder(installDir);
            string full = IOPath.GetFullPath(installDir);
            string root = IOPath.GetPathRoot(full);
            if (string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return;

            TryDeleteShortcut(SystemHelper.DesktopShortcutPath(), full);
            TryDeleteShortcut(SystemHelper.StartMenuShortcutPath(), full);
            SystemHelper.UnregisterUninstall();

            // Удаляем папку через отдельный cmd, чтобы освободить сам uninstall.exe.
            string args = string.Format("/c ping 127.0.0.1 -n 2 >nul & rmdir /s /q \"{0}\"", full);
            ProcessStartInfo psi = new ProcessStartInfo("cmd.exe", args);
            psi.CreateNoWindow = true;
            psi.UseShellExecute = false;
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            try { Process.Start(psi); }
            catch { }
        }

        private static void TryDeleteShortcut(string lnkPath, string installDir)
        {
            try
            {
                if (!File.Exists(lnkPath)) return;
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object link = shellType.InvokeMember(
                    "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                string target = link.GetType().InvokeMember(
                    "TargetPath", BindingFlags.GetProperty, null, link, null) as string;
                if (!string.IsNullOrEmpty(target) &&
                    target.StartsWith(installDir, StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(lnkPath);
                }
            }
            catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string exePath = Assembly.GetExecutingAssembly().Location;
            bool uninstall = false;
            bool silent = false;
            bool noDesktop = false;
            bool noStart = false;
            bool noLaunch = false;
            int previewScreen = 0;
            string customDir = "";

            foreach (string arg in args)
            {
                string low = arg.ToLowerInvariant();
                if (low == "--uninstall") uninstall = true;
                else if (low == "--silent") silent = true;
                else if (low == "--no-desktop") noDesktop = true;
                else if (low == "--no-startmenu") noStart = true;
                else if (low == "--no-launch") noLaunch = true;
                else if (low.StartsWith("--dir=")) customDir = arg.Substring(6).Trim('"');
                else if (low.StartsWith("--preview-screen=")) int.TryParse(arg.Substring(17), out previewScreen);
            }

            if (uninstall)
            {
                string targetDir = !string.IsNullOrEmpty(customDir) ? customDir
                    : (SystemHelper.ReadRegisteredInstallDir() ?? IOPath.GetDirectoryName(exePath));
                if (silent)
                {
                    UninstallEngine.Run(targetDir);
                    return 0;
                }
                Application appU = new Application();
                appU.Run(new UninstallWindow(targetDir));
                return 0;
            }

            if (previewScreen == 4)
            {
                Application appP4 = new Application();
                appP4.Run(new UninstallWindow(SystemHelper.DefaultInstallDir()));
                return 0;
            }

            PayloadInfo payload = SystemHelper.ReadPayloadInfo(exePath);
            if (silent)
            {
                if (payload == null) return 2;
                string dir = !string.IsNullOrEmpty(customDir) ? customDir : SystemHelper.DefaultInstallDir();
                string err = InstallEngine.Run(exePath, payload, dir, !noDesktop, !noStart, null, null);
                if (!string.IsNullOrEmpty(err)) return 3;
                if (!noLaunch)
                {
                    string jExe = IOPath.Combine(dir, "jarvis.exe");
                    if (File.Exists(jExe))
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(jExe);
                        psi.WorkingDirectory = dir;
                        Process.Start(psi);
                    }
                }
                return 0;
            }

            Application app = new Application();
            app.Run(new InstallerWindow(exePath, payload, previewScreen));
            return 0;
        }
    }
}

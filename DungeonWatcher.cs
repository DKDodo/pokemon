using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace SahaRehberi;

internal sealed record DungeonWatchUpdate(string Status, DungeonNotice? Notice = null);

internal static class DungeonWatcher
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    public static async Task Run(string gameFolder, string appData, IProgress<DungeonWatchUpdate> progress, CancellationToken token)
    {
        var executable = Path.Combine(Path.GetDirectoryName(Audit.Launcher(gameFolder))!, "game", "PokemonMMO-Game.exe");
        DungeonOcr? ocr = null;
        var tracker = new DungeonAnnouncements();
        uint watchedProcess = 0;
        int frameNumber = 0;
        string? previousStatus = null;

        try
        {
            while (!token.IsCancellationRequested)
            {
                string status = "PokémonMMO penceresi ve sohbet görünür olduğunda izleme başlar.";
                DungeonNotice? notice = null;
                if (GameWindow.IsForeground(executable, out nint window, out uint process))
                {
                    if (watchedProcess != process)
                    {
                        watchedProcess = process;
                        frameNumber = 0;
                        tracker = new DungeonAnnouncements();
                    }

                    // Read the usual chat position most often and scan the whole game periodically for moved chat.
                    using var frame = GameWindow.Capture(window, frameNumber % 4 == 0);
                    if (frame is not null)
                    {
                        status = "Oyun sohbeti izleniyor · yeni Dungeon duyurusu bekleniyor.";
                        ocr ??= new DungeonOcr(appData);
                        var openings = DungeonAnnouncement.Read(ocr.ReadText(frame));
                        token.ThrowIfCancellationRequested();
                        notice = tracker.Observe(openings, DateTimeOffset.Now);
                        frameNumber++;
                    }
                }

                if (status != previousStatus || notice is not null) progress.Report(new DungeonWatchUpdate(status, notice));
                previousStatus = status;
                await Task.Delay(Interval, token).ConfigureAwait(false);
            }
        }
        finally { ocr?.Dispose(); }
    }

    private static class GameWindow
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
        [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out NativeRect size);
        [DllImport("user32.dll")] private static extern bool ClientToScreen(nint window, ref Point origin);
        [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
        [DllImport("user32.dll")] private static extern nint WindowFromPoint(Point point);
        [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
        [DllImport("user32.dll")] private static extern nint SetThreadDpiAwarenessContext(nint context);

        public static bool IsForeground(string executable, out nint window, out uint process)
        {
            window = GetForegroundWindow();
            process = 0;
            if (window == 0 || IsIconic(window) || GetWindowThreadProcessId(window, out process) == 0) return false;
            try
            {
                using var foreground = Process.GetProcessById((int)process);
                return string.Equals(foreground.ProcessName, "PokemonMMO-Game", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(foreground.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
        }

        public static Bitmap? Capture(nint window, bool full)
        {
            // Capture and Win32 coordinates must use the same physical-pixel scale on each monitor.
            nint dpi = SetThreadDpiAwarenessContext(-4);
            try
            {
                Point origin = Point.Empty;
                if (!GetClientRect(window, out var size) || !ClientToScreen(window, ref origin)) return null;

                var client = new Rectangle(origin.X, origin.Y, size.Right - size.Left, size.Bottom - size.Top);
                if (client.Width < 160 || client.Height < 120 || (long)client.Width * client.Height > 20_000_000) return null;
                var area = full ? client : Rectangle.FromLTRB(client.Left + client.Width * 2 / 5,
                    client.Top + client.Height / 2, client.Right, client.Bottom);
                if (!Forms.SystemInformation.VirtualScreen.Contains(area) || !Visible(window, area)) return null;

                var frame = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
                try
                {
                    using var graphics = Graphics.FromImage(frame);
                    graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
                    if (GetForegroundWindow() == window) return frame;
                    frame.Dispose();
                    return null;
                }
                catch (Win32Exception)
                {
                    frame.Dispose();
                    return null;
                }
            }
            finally { if (dpi != 0) SetThreadDpiAwarenessContext(dpi); }
        }

        private static bool Visible(nint window, Rectangle area)
        {
            if (GetForegroundWindow() != window) return false;
            for (int y = 0; y <= 2; y++)
                for (int x = 0; x <= 4; x++)
                {
                    var point = new Point(area.Left + 3 + x * (area.Width - 7) / 4,
                        area.Top + 3 + y * (area.Height - 7) / 2);
                    if (GetAncestor(WindowFromPoint(point), 2) != window) return false;
                }
            return true;
        }
    }
}

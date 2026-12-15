using System;
using System.Drawing;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RHI.DropHelper;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);

        IntPtr parentHwnd = IntPtr.Zero;
        string? watchFolder = null;
        var hwndFile = Path.Combine(Path.GetTempPath(), "rhi_drop_hwnd.txt");
        if (File.Exists(hwndFile))
        {
            try
            {
                var lines = File.ReadAllLines(hwndFile);
                if (lines.Length > 0 && long.TryParse(lines[0].Trim(), out var v))
                    parentHwnd = new IntPtr(v);
                if (lines.Length > 1 && !string.IsNullOrWhiteSpace(lines[1]))
                    watchFolder = lines[1].Trim();
            }
            catch (Exception ex)
            {
                // RHI rewrites the file each time it starts the helper; without it the overlay still works, unparented.
                System.Diagnostics.Debug.WriteLine($"[DropHelper] Couldn't read {hwndFile} — {ex.Message}");
            }
        }

        Application.Run(new DropOverlayForm(parentHwnd, watchFolder));
    }
}

class DropOverlayForm : Form
{
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    protected override CreateParams CreateParams
    {
        get
        {
            var createParams = base.CreateParams;
            createParams.ExStyle |= WS_EX_TOOLWINDOW;
            return createParams;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string title);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private IntPtr _parentHwnd;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly HttpClient _http = new();
    private readonly string _downloadDir;

    public DropOverlayForm(IntPtr parentHwnd, string? watchFolder)
    {
        _parentHwnd = parentHwnd;
        _downloadDir = watchFolder
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(_downloadDir);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = false;
        BackColor = Color.Black;
        Opacity = 0.01;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(200, 50);
        Text = "RHI.DropHelper";
        AllowDrop = true;

        DragEnter += OnDragEnter;
        DragDrop += OnDragDrop;

        _timer = new System.Windows.Forms.Timer { Interval = 500 };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_parentHwnd == IntPtr.Zero) _parentHwnd = FindWindow(null, "RHI");
        SyncPosition();
    }

    private void Tick()
    {
        if (_parentHwnd == IntPtr.Zero) { _parentHwnd = FindWindow(null, "RHI"); return; }
        if (!IsWindow(_parentHwnd)) { Application.Exit(); return; }
        SyncPosition();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private void SyncPosition()
    {
        if (_parentHwnd == IntPtr.Zero) return;
        if (IsIconic(_parentHwnd)) { if (Visible) Hide(); return; }

        if (!Visible) Show();
        if (!GetWindowRect(_parentHwnd, out var r)) return;
        int x = r.Left + 12, y = r.Top + 38;
        if (Left != x || Top != y) Location = new Point(x, y);

        // Bring to front only when RHI has just become the foreground window. Re-raising on every
        // tick made Windows re-check the cursor over RHI twice a second, which dropped RHI's hand
        // cursor back to the arrow while hovering links.
        var fg = GetForegroundWindow();
        bool rhiInFront = fg == _parentHwnd || fg == this.Handle;
        if (rhiInFront && !_rhiWasInFront)
        {
            SetWindowPos(this.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetWindowPos(this.Handle, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        _rhiWasInFront = rhiInFront;
    }

    private bool _rhiWasInFront;

    /// <summary>
    /// Notes a file this helper is about to save in the watch folder (time | path, in %TEMP%\rhi_drop_saved.txt),
    /// so RHI's folder watcher acts on it even when its name doesn't say RenoDX or Luma (HSF builds from Discord).
    /// Written before the file, because the watcher sees the file as soon as it's created. Last 10 kept.
    /// </summary>
    private static void NoteSaved(string path)
    {
        try
        {
            var log = Path.Combine(Path.GetTempPath(), "rhi_drop_saved.txt");
            var lines = File.Exists(log) ? new System.Collections.Generic.List<string>(File.ReadAllLines(log)) : new();
            lines.Add($"{DateTime.UtcNow.Ticks}|{path}");
            if (lines.Count > 10) lines.RemoveRange(0, lines.Count - 10);
            File.WriteAllLines(log, lines);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void OnDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data == null) { e.Effect = DragDropEffects.None; return; }
        if (e.Data.GetDataPresent(DataFormats.FileDrop) ||
            e.Data.GetDataPresent(DataFormats.UnicodeText) ||
            e.Data.GetDataPresent(DataFormats.Text))
            e.Effect = DragDropEffects.Copy;
        else
            e.Effect = DragDropEffects.None;
    }

    private async void OnDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data == null) return;

        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null)
                foreach (var f in files)
                {
                    try
                    {
                        var dest = Path.Combine(_downloadDir, Path.GetFileName(f));
                        if (File.Exists(dest)) File.Delete(dest);
                        NoteSaved(dest);
                        File.Copy(f, dest);
                    }
                    catch (Exception ex)
                    {
                        // One file failing mustn't stop the rest of the drop.
                        System.Diagnostics.Debug.WriteLine($"[DropHelper] Couldn't copy {f} — {ex.Message}");
                    }
                }
            return;
        }

        var text = e.Data.GetData(DataFormats.UnicodeText) as string
                ?? e.Data.GetData(DataFormats.Text) as string;
        if (string.IsNullOrWhiteSpace(text)) return;

        foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var url = line.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) continue;
            if (uri.Scheme != "https" && uri.Scheme != "http") continue;
            try
            {
                var fileName = Path.GetFileName(uri.AbsolutePath);
                if (string.IsNullOrEmpty(fileName)) fileName = "download";
                foreach (var c in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(c, '_');
                var dest = Path.Combine(_downloadDir, fileName);
                if (File.Exists(dest)) File.Delete(dest);
                using var resp = await _http.GetAsync(uri);
                resp.EnsureSuccessStatusCode();
                var bytes = await resp.Content.ReadAsByteArrayAsync();
                NoteSaved(dest);
                await File.WriteAllBytesAsync(dest, bytes);
            }
            catch (Exception ex)
            {
                // async void drop handler: anything escaping would crash the helper. Next URL still runs.
                System.Diagnostics.Debug.WriteLine($"[DropHelper] Couldn't download {url} — {ex.Message}");
            }
        }
    }
}

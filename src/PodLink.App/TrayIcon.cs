using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PodLink.App.Theming;
using PodLink.Core.Engine;
using Forms = System.Windows.Forms;

namespace PodLink.App;

/// <summary>通知区域图标：单色耳机图形，随任务栏深浅色与连接状态变化。</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon = new();
    private IntPtr _hIcon;
    private string _iconKey = "";

    public event Action? Clicked;
    public event Action? ConnectClicked;
    public event Action? DisconnectClicked;
    public event Action? ExitClicked;

    public TrayIcon()
    {
        var menu = new Forms.ContextMenuStrip { ShowImageMargin = false, Font = new Font("Microsoft YaHei UI", 9f) };
        menu.Items.Add("打开面板", null, (_, _) => Clicked?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("连接耳机", null, (_, _) => ConnectClicked?.Invoke());
        menu.Items.Add("断开耳机", null, (_, _) => DisconnectClicked?.Invoke());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("退出 PodLink", null, (_, _) => ExitClicked?.Invoke());
        _icon.ContextMenuStrip = menu;
        _icon.MouseUp += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Clicked?.Invoke(); };
        _icon.Text = "PodLink";
        SetIcon(PcLinkState.NoDevice);
        _icon.Visible = true;
        ThemeManager.Changed += () => { _iconKey = ""; SetIcon(_lastLink); };
    }

    private PcLinkState _lastLink = PcLinkState.NoDevice;

    public void Update(EngineView v)
    {
        _lastLink = v.Link;
        SetIcon(v.Link);
        var (status, _) = ViewText.Status(v);
        string battery = v.Pods is { } p
            ? $"\n左 {Pct(p.LeftBattery)}  右 {Pct(p.RightBattery)}  盒 {Pct(p.CaseBattery)}"
            : "";
        string text = $"{v.DisplayName}\n{status}{battery}";
        _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    private static string Pct(int? v) => v is null ? "—" : $"{v}%";

    private void SetIcon(PcLinkState link)
    {
        int alpha = link switch
        {
            PcLinkState.Connected => 255,
            PcLinkState.Connecting or PcLinkState.Disconnecting => 200,
            PcLinkState.NoDevice => 90,
            _ => 130,
        };
        var color = ThemeManager.TaskbarDark ? Color.FromArgb(alpha, 255, 255, 255) : Color.FromArgb(alpha, 20, 20, 22);
        string key = $"{color.ToArgb()}";
        if (key == _iconKey) return;
        _iconKey = key;

        int size = Forms.SystemInformation.SmallIconSize.Width;
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            DrawBud(g, size, 0.29f, 0.36f, false, brush);
            DrawBud(g, size, 0.71f, 0.36f, true, brush);
        }
        var old = _hIcon;
        _hIcon = bmp.GetHicon();
        _icon.Icon = Icon.FromHandle(_hIcon);
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    /// <summary>与应用图标同款耳机造型（原点为耳机头中心）。</summary>
    private static void DrawBud(Graphics g, int s, float cx, float cy, bool mirror, Brush b)
    {
        var state = g.Save();
        g.TranslateTransform(cx * s, cy * s);
        if (mirror) g.ScaleTransform(-1, 1);
        g.RotateTransform(-8);
        float k = s / 100f * 1.15f;
        using var stem = new GraphicsPath();
        float r = 6.5f * k;
        var rc = new RectangleF(1 * k, 2 * k, 13 * k, 40 * k);
        stem.AddArc(rc.X, rc.Y, r * 2, r * 2, 180, 180);
        stem.AddArc(rc.X, rc.Bottom - r * 2, r * 2, r * 2, 0, 180);
        stem.CloseFigure();
        g.FillPath(b, stem);
        g.FillEllipse(b, -16 * k, -14 * k, 32 * k, 28 * k);
        g.FillEllipse(b, -24 * k, -5 * k, 12 * k, 13 * k);
        g.Restore(state);
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        if (_hIcon != IntPtr.Zero) DestroyIcon(_hIcon);
    }
}

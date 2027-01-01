using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenCvSharp.Extensions;
using Cv2 = OpenCvSharp.Cv2;
using Mat = OpenCvSharp.Mat;
using VideoCapture = OpenCvSharp.VideoCapture;
using VideoCaptureAPIs = OpenCvSharp.VideoCaptureAPIs;
using FlipMode = OpenCvSharp.FlipMode;

namespace AquaRise.Windows;

// ════════════════════════════════════════════════════════════════════
//  Data / settings
// ════════════════════════════════════════════════════════════════════
internal enum HealthState { Idle, Busy, Healthy, Issue, Unclear, Error }

internal sealed class AppSettings
{
    public const string DefaultApi = "https://aquarise-plant-api.vercel.app/api/analyze";
    public string ApiUrl { get; set; } = DefaultApi;
    public int CameraIndex { get; set; } = 0;
    public bool FlipCamera { get; set; } = true;   // fixes mirrored (lateral-inverted) live camera

    public int IntroChoice { get; set; } = 0;     // 0 = 13 sec intro, 1 = second intro, 2 = off

    public static string Folder
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AquaRise");
            Directory.CreateDirectory(d);
            return d;
        }
    }
    private static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new(); }
        catch { }
        return new();
    }
    public void Save() { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this)); } catch { } }
}

internal sealed class HistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Time { get; set; } = DateTime.Now;
    public HealthState State { get; set; }
    public string Title { get; set; } = "";
    public string Plant { get; set; } = "";
    public string Report { get; set; } = "";
}

internal static class Native
{
    [DllImport("user32.dll")] public static extern bool ReleaseCapture();
    [DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);
    public static void DragWindow(Form f) { ReleaseCapture(); SendMessage(f.Handle, 0xA1, 2, 0); }
}

// ════════════════════════════════════════════════════════════════════
//  Theme + drawing helpers
// ════════════════════════════════════════════════════════════════════
internal static class Theme
{
    public static readonly Color Bg1 = Color.FromArgb(226,238,222);
    public static readonly Color Bg2 = Color.FromArgb(198,220,200);
    public static readonly Color Edge = Color.FromArgb(80,135,100);
    public static readonly Color Green = Color.FromArgb(22,140,72);
    public static readonly Color Lime = Color.FromArgb(170, 240, 56);
    public static readonly Color Mint = Color.FromArgb(14,110,74);
    public static readonly Color Cyan = Color.FromArgb(46, 190, 230);
    public static readonly Color Text = Color.FromArgb(18,44,30);
    public static readonly Color Muted = Color.FromArgb(74,100,84);
    public static readonly Color Warn = Color.FromArgb(180,112,0);
    public static readonly Color Bad = Color.FromArgb(196,48,48);

    private static float scale;
    public static float Scale
    {
        get
        {
            if (scale == 0) { using var g = Graphics.FromHwnd(IntPtr.Zero); scale = g.DpiX / 96f; }
            return scale;
        }
    }
    public static int S(double v) => (int)Math.Round(v * Scale);
    public static float Sf(double v) => (float)(v * Scale);

    private static readonly Dictionary<(float, FontStyle, bool), Font> fonts = new();
    public static Font F(float pt, FontStyle st = FontStyle.Regular)
    {
        var key = (pt, st, false);
        if (!fonts.TryGetValue(key, out var f)) fonts[key] = f = new Font("Segoe UI", pt, st, GraphicsUnit.Point);
        return f;
    }
    public static Font Icon(float pt)
    {
        var key = (pt, FontStyle.Regular, true);
        if (!fonts.TryGetValue(key, out var f)) fonts[key] = f = new Font("Segoe MDL2 Assets", pt, FontStyle.Regular, GraphicsUnit.Point);
        return f;
    }

    public static Color StateColor(HealthState s) => s switch
    {
        HealthState.Healthy => Green,
        HealthState.Issue => Warn,
        HealthState.Unclear => Cyan,
        HealthState.Error => Bad,
        HealthState.Busy => Cyan,
        _ => Mint
    };

    public static void Quality(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
    }

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        if (r.Width < 2 || r.Height < 2) { p.AddRectangle(r); return p; }
        float d = Math.Max(1, Math.Min(rad * 2, Math.Min(r.Width, r.Height)));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static float W(Graphics g, string s, Font f) => g.MeasureString(s, f, PointF.Empty, StringFormat.GenericTypographic).Width;
    public static void Str(Graphics g, string s, Font f, Color c, float x, float y)
    {
        using var b = new SolidBrush(c);
        g.DrawString(s, f, b, x, y, StringFormat.GenericTypographic);
    }
    public static void DrawText(Graphics g, string s, Font f, Color c, RectangleF r,
        StringAlignment h = StringAlignment.Near, StringAlignment v = StringAlignment.Center, bool wrap = false)
    {
        using var sf = new StringFormat { Alignment = h, LineAlignment = v, Trimming = StringTrimming.EllipsisCharacter };
        if (!wrap) sf.FormatFlags = StringFormatFlags.NoWrap;
        using var b = new SolidBrush(c);
        g.DrawString(s, f, b, r, sf);
    }

    // Leaf pointing along +X, base at (0,0)
    public static GraphicsPath LeafX(float len, float wid)
    {
        var p = new GraphicsPath();
        p.AddBezier(0, 0, len * .25f, -wid, len * .75f, -wid, len, 0);
        p.AddBezier(len, 0, len * .75f, wid, len * .25f, wid, 0, 0);
        p.CloseFigure();
        return p;
    }

    public static void DrawLeafAt(Graphics g, float x, float y, float angle, float len, Color c1, Color c2, int alpha = 255)
    {
        var st = g.Save();
        g.TranslateTransform(x, y);
        g.RotateTransform(angle);
        using var path = LeafX(len, len * .34f);
        var rb = path.GetBounds();
        if (rb.Width > 1 && rb.Height > 1)
        {
            using var br = new LinearGradientBrush(rb, Color.FromArgb(alpha, c1), Color.FromArgb(alpha, c2), 0f);
            g.FillPath(br, path);
        }
        using var vein = new Pen(Color.FromArgb(alpha / 2, 235, 255, 200), Math.Max(1f, len / 40f));
        g.DrawLine(vein, 0, 0, len * .92f, 0);
        g.Restore(st);
    }

    public static void DrawLeafIcon(Graphics g, float cx, float cy, float size, Color c)
    {
        var st = g.Save();
        g.TranslateTransform(cx, cy);
        g.RotateTransform(-45);
        g.TranslateTransform(-size * .5f, 0);
        using var path = LeafX(size, size * .42f);
        using var br = new SolidBrush(c);
        g.FillPath(br, path);
        using var vein = new Pen(Color.FromArgb(150, 5, 25, 15), Math.Max(1f, size / 14f));
        g.DrawLine(vein, 0, 0, size * .85f, 0);
        g.Restore(st);
    }

    public static void DrawImageIcon(Graphics g, float cx, float cy, float size, Color c)
    {
        var r = new RectangleF(cx - size / 2, cy - size * .4f, size, size * .8f);
        using var pen = new Pen(c, Math.Max(1.5f, size / 12f)) { LineJoin = LineJoin.Round };
        using var path = Round(r, size * .14f);
        g.DrawPath(pen, path);
        using var br = new SolidBrush(c);
        g.FillEllipse(br, r.X + r.Width * .66f, r.Y + r.Height * .2f, r.Width * .16f, r.Width * .16f);
        g.FillPolygon(br, new[]
        {
            new PointF(r.X + r.Width * .12f, r.Bottom - r.Height * .12f),
            new PointF(r.X + r.Width * .42f, r.Y + r.Height * .45f),
            new PointF(r.X + r.Width * .62f, r.Y + r.Height * .75f),
            new PointF(r.X + r.Width * .72f, r.Y + r.Height * .6f),
            new PointF(r.Right - r.Width * .1f, r.Bottom - r.Height * .12f)
        });
    }

    // Leafy branch: curved stem with alternating leaves, used as background greenery
    public static void DrawBranch(Graphics g, PointF o, float angle, float len, int alpha = 160)
    {
        double rad = angle * Math.PI / 180.0;
        float cx = (float)Math.Cos(rad), cy = (float)Math.Sin(rad);
        var end = new PointF(o.X + cx * len, o.Y + cy * len);
        var c1 = new PointF(o.X + (float)Math.Cos(rad + .35) * len * .35f, o.Y + (float)Math.Sin(rad + .35) * len * .35f);
        var c2 = new PointF(o.X + (float)Math.Cos(rad - .30) * len * .72f, o.Y + (float)Math.Sin(rad - .30) * len * .72f);
        using (var pen = new Pen(Color.FromArgb(alpha, 70, 150, 80), Math.Max(1.5f, len / 90f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            g.DrawBezier(pen, o, c1, c2, end);
        var light = new[] { Color.FromArgb(150, 235, 80), Color.FromArgb(90, 210, 110), Color.FromArgb(190, 240, 90), Color.FromArgb(70, 190, 120) };
        for (int i = 0; i < 9; i++)
        {
            float t = (i + 1) / 10f;
            float x = o.X + (end.X - o.X) * t, y = o.Y + (end.Y - o.Y) * t;
            float side = i % 2 == 0 ? -1f : 1f;
            float ll = len * .21f * (1.15f - t * .55f);
            DrawLeafAt(g, x, y, angle + side * 52, ll, light[i % light.Length], Color.FromArgb(20, 110, 60), alpha);
        }
        DrawLeafAt(g, end.X, end.Y, angle, len * .17f, light[0], Color.FromArgb(20, 120, 60), alpha);
    }

    public static GraphicsPath Shield(RectangleF r)
    {
        var p = new GraphicsPath();
        float l = r.Left, t = r.Top, w = r.Width, h = r.Height, cx = l + w / 2;
        p.AddLine(cx, t, l + w, t + h * .16f);
        p.AddLine(l + w, t + h * .16f, l + w, t + h * .52f);
        p.AddBezier(l + w, t + h * .52f, l + w, t + h * .78f, cx + w * .22f, t + h * .92f, cx, t + h);
        p.AddBezier(cx, t + h, cx - w * .22f, t + h * .92f, l, t + h * .78f, l, t + h * .52f);
        p.AddLine(l, t + h * .52f, l, t + h * .16f);
        p.CloseFigure();
        return p;
    }

    // Water drop + leaves logo
    public static void DrawLogo(Graphics g, float cx, float top, float h)
    {
        float w = h * .78f;
        using var drop = new GraphicsPath();
        drop.AddBezier(cx, top, cx + w * .1f, top + h * .25f, cx + w * .5f, top + h * .45f, cx + w * .5f, top + h * .65f);
        drop.AddBezier(cx + w * .5f, top + h * .65f, cx + w * .5f, top + h * .98f, cx - w * .5f, top + h * .98f, cx - w * .5f, top + h * .65f);
        drop.AddBezier(cx - w * .5f, top + h * .65f, cx - w * .5f, top + h * .45f, cx - w * .1f, top + h * .25f, cx, top);
        drop.CloseFigure();
        var rb = new RectangleF(cx - w / 2, top, w, h);
        using (var glow = new Pen(Color.FromArgb(50, Cyan), Sf(9))) g.DrawPath(glow, drop);
        using (var fill = new LinearGradientBrush(rb, Color.FromArgb(90, 30, 170, 235), Color.FromArgb(60, 40, 220, 120), 90f)) g.FillPath(fill, drop);
        using (var edge = new LinearGradientBrush(rb, Cyan, Green, 90f))
        using (var pen = new Pen(edge, Sf(3.2))) g.DrawPath(pen, drop);
        float by = top + h * .86f;
        DrawLeafAt(g, cx - w * .02f, by, -42, w * .74f, Lime, Green);
        DrawLeafAt(g, cx - w * .02f, by, -132, w * .6f, Color.FromArgb(120, 235, 70), Color.FromArgb(30, 170, 90));
        DrawLeafAt(g, cx - w * .02f, by, -88, w * .5f, Color.FromArgb(200, 255, 90), Color.FromArgb(70, 210, 90));
    }
}

// ════════════════════════════════════════════════════════════════════
//  Base controls
// ════════════════════════════════════════════════════════════════════
internal class Painted : Control
{
    public Painted()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Selectable, false);
        BackColor = Color.Transparent;
    }

    // Plain Control ignores Padding when docking children; honour it so layouts don't overlap.
    public override Rectangle DisplayRectangle
    {
        get
        {
            var r = ClientRectangle;
            return new Rectangle(r.X + Padding.Left, r.Y + Padding.Top,
                Math.Max(0, r.Width - Padding.Horizontal), Math.Max(0, r.Height - Padding.Vertical));
        }
    }
}

internal sealed class FlatTable : TableLayoutPanel
{
    public FlatTable() { DoubleBuffered = true; BackColor = Color.Transparent; Margin = Padding.Empty; }
}

internal sealed class CardPanel : Painted
{
    public int Radius { get; set; } = 26;
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 20 || Height < 20) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, Theme.Sf(Radius));
        using (var fill = new LinearGradientBrush(ClientRectangle, Color.FromArgb(235, 238, 247, 234), Color.FromArgb(235, 214, 232, 214), 80f)) g.FillPath(fill, path);
        using (var glow = new Pen(Color.FromArgb(40, Theme.Green), 5f)) g.DrawPath(glow, path);
        using (var pen = new Pen(Color.FromArgb(170, Theme.Edge), 1.5f)) g.DrawPath(pen, path);
        // corner leaf accent
        PlantAssets.Prep(g);
        PlantAssets.DrawLeaf(g, PlantAssets.Leaves[0], Width - Theme.Sf(20), Theme.Sf(8), -140, Theme.Sf(86), .62f);
        PlantAssets.DrawLeaf(g, PlantAssets.Leaves[1], Width - Theme.Sf(16), Theme.Sf(6), -166, Theme.Sf(62), .55f);
        PlantAssets.DrawLeaf(g, PlantAssets.Leaves[2], Theme.Sf(10), Height - Theme.Sf(6), 42, Theme.Sf(70), .50f);
    }
}

internal sealed class CardTitle : Painted
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string? Glyph { get; set; }          // null -> leaf icon
    public bool Compact { get; set; }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; Theme.Quality(g);
        float iconS = Compact ? Theme.Sf(22) : Theme.Sf(34);
        float cy = Height / 2f;
        if (Glyph == null) Theme.DrawLeafIcon(g, iconS / 2 + Theme.Sf(2), cy, iconS * .95f, Theme.Green);
        else
        {
            var f = Theme.Icon(Compact ? 14 : 20);
            Theme.Str(g, Glyph, f, Theme.Green, Theme.Sf(2), cy - f.GetHeight(g) / 2);
        }
        float tx = iconS + Theme.Sf(16);
        if (Compact)
            Theme.DrawText(g, Title, Theme.F(11.5f, FontStyle.Bold), Theme.Text, new RectangleF(tx, 0, Width - tx, Height));
        else if (string.IsNullOrEmpty(Subtitle))
            Theme.DrawText(g, Title, Theme.F(17, FontStyle.Bold), Theme.Text, new RectangleF(tx, 0, Width - tx, Height));
        else
        {
            Theme.DrawText(g, Title, Theme.F(17, FontStyle.Bold), Theme.Text, new RectangleF(tx, 0, Width - tx, Height * .58f), v: StringAlignment.Far);
            Theme.DrawText(g, Subtitle, Theme.F(10), Theme.Muted, new RectangleF(tx, Height * .58f, Width - tx, Height * .42f), v: StringAlignment.Near);
        }
    }
}

internal sealed class OrDivider : Painted
{
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; Theme.Quality(g);
        var f = Theme.F(10.5f);
        float tw = Theme.W(g, "OR", f), cy = Height / 2f, gap = Theme.Sf(12), len = Theme.Sf(46);
        float cx = Width / 2f;
        using var pen = new Pen(Color.FromArgb(120, Theme.Muted), 1.2f);
        g.DrawLine(pen, cx - tw / 2 - gap - len, cy, cx - tw / 2 - gap, cy);
        g.DrawLine(pen, cx + tw / 2 + gap, cy, cx + tw / 2 + gap + len, cy);
        Theme.Str(g, "OR", f, Theme.Text, cx - tw / 2, cy - f.GetHeight(g) / 2);
    }
}

internal sealed class GlowButton : Painted
{
    public string Glyph { get; set; } = "";
    public Action<Graphics, float, float, float, Color>? IconPainter { get; set; }
    public bool Primary { get; set; }
    public bool Arrow { get; set; }
    public float FontSize { get; set; } = 10.5f;
    private bool hover, down;

    public GlowButton() { Cursor = Cursors.Hand; Height = Theme.S(48); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 20 || Height < 12) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(3, 3, Width - 7, Height - 7);
        using var path = Theme.Round(r, r.Height / 2);
        if (Primary)
        {
            using var br = new LinearGradientBrush(r, Color.FromArgb(14, 150, 84), Color.FromArgb(112, 196, 36), 0f);
            using var glow = new Pen(Color.FromArgb(hover ? 120 : 70, Theme.Lime), 5f);
            g.DrawPath(glow, path);
            g.FillPath(br, path);
            using var edge = new Pen(Color.FromArgb(210, 190, 255, 150), 1.5f);
            g.DrawPath(edge, path);
        }
        else
        {
            using var br = new SolidBrush(hover ? Color.FromArgb(202, 228, 204) : Color.FromArgb(240, 248, 238));
            g.FillPath(br, path);
            using var edge = new Pen(Color.FromArgb(hover ? 255 : 190, Theme.Green), 1.6f);
            g.DrawPath(edge, path);
        }
        if (down) { using var dim = new SolidBrush(Color.FromArgb(50, 0, 0, 0)); g.FillPath(dim, path); }

        var f = Theme.F(FontSize, FontStyle.Bold);
        var icf = Theme.Icon(FontSize + 3);
        var col = Primary ? Color.White : Theme.Text;
        var icol = Primary ? Color.White : Theme.Mint;
        bool hasIcon = Glyph.Length > 0 || IconPainter != null;
        float iconW = hasIcon ? Theme.Sf(30) : 0;
        float tw = Theme.W(g, Text, f);
        float x = (Width - (iconW + tw)) / 2f;
        if (Glyph.Length > 0) Theme.Str(g, Glyph, icf, icol, x, (Height - icf.GetHeight(g)) / 2f);
        else IconPainter?.Invoke(g, x + Theme.Sf(10), Height / 2f, Theme.Sf(20), icol);
        Theme.Str(g, Text, f, col, x + iconW, (Height - f.GetHeight(g)) / 2f);
        if (Arrow)
        {
            var af = Theme.Icon(FontSize + 1);
            Theme.Str(g, "\uE76C", af, col, Width - Theme.Sf(52), (Height - af.GetHeight(g)) / 2f);
        }
        if (!Enabled) { using var dim = new SolidBrush(Color.FromArgb(130, 226, 238, 222)); g.FillPath(dim, path); }
    }
}

internal sealed class NavButton : Painted
{
    public string Glyph { get; set; } = "";
    public bool Selected { get => selected; set { selected = value; Invalidate(); } }
    private bool selected, hover;
    public NavButton() { Cursor = Cursors.Hand; }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 20 || Height < 12) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, r.Height / 2.6f);
        if (selected)
        {
            using var glow = new Pen(Color.FromArgb(90, Theme.Green), 5f); g.DrawPath(glow, path);
            using var br = new LinearGradientBrush(r, Color.FromArgb(14, 150, 70), Color.FromArgb(100, 190, 40), 0f); g.FillPath(br, path);
            using var edge = new Pen(Color.FromArgb(190, 180, 255, 140), 1.4f); g.DrawPath(edge, path);
        }
        else if (hover)
        {
            using var br = new SolidBrush(Color.FromArgb(22, 255, 255, 255)); g.FillPath(br, path);
        }
        var icf = Theme.Icon(15);
        var f = Theme.F(12, selected ? FontStyle.Bold : FontStyle.Regular);
        Theme.Str(g, Glyph, icf, selected ? Color.White : Color.Honeydew, Theme.Sf(20), (Height - icf.GetHeight(g)) / 2f);
        Theme.Str(g, Text, f, selected ? Color.White : Color.Honeydew, Theme.Sf(62), (Height - f.GetHeight(g)) / 2f);
    }
}

internal sealed class SidebarPanel : Painted
{
    public double Time { get; set; }
    public bool Compact { get; set; }
    public Rectangle AnimRect => new(0, Math.Max(0, Height - Theme.S(175)), Width, Theme.S(175));
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; Theme.Quality(g);
        using (var deep = new SolidBrush(Color.FromArgb(10, 52, 34))) g.FillRectangle(deep, ClientRectangle);
        float cx = Width / 2f;
        Theme.DrawLogo(g, cx, Theme.Sf(26), Theme.Sf(112));
        var f = Theme.F(25, FontStyle.Bold);
        float w1 = Theme.W(g, "Aqua", f), w2 = Theme.W(g, "Rise", f);
        float x = cx - (w1 + w2) / 2f, y = Theme.Sf(146);
        Theme.Str(g, "Aqua", f, Color.White, x, y);
        Theme.Str(g, "Rise", f, Theme.Lime, x + w1, y);
        Theme.DrawText(g, "Smart Plant Health\nDetection", Theme.F(11), Color.Honeydew,
            new RectangleF(0, Theme.Sf(188), Width, Theme.Sf(44)), StringAlignment.Center, StringAlignment.Near, true);
        // bottom greenery (realistic + animated)
        PlantAssets.Prep(g);
        float by = Height + Theme.Sf(8);
        PlantAssets.DrawBranch(g, new PointF(Theme.Sf(34), by), 14, Theme.Sf(128), Time, 0.0, 0);
        PlantAssets.DrawBranch(g, new PointF(Theme.Sf(34), by), 46, Theme.Sf(108), Time, 1.7, 1);
        PlantAssets.DrawBranch(g, new PointF(Theme.Sf(34), by), -18, Theme.Sf(98), Time, 3.1, 2);
        PlantAssets.DrawBranch(g, new PointF(Width - Theme.Sf(30), by), -30, Theme.Sf(110), Time, 4.4, 1);
        PlantAssets.DrawBranch(g, new PointF(Width - Theme.Sf(30), by), 8, Theme.Sf(84), Time, 5.2, 0);
        using var pen = new Pen(Color.FromArgb(120, Theme.Green), 1.4f);
        g.DrawLine(pen, Width - 1, Theme.Sf(10), Width - 1, Height - Theme.Sf(10));
    }
}

internal sealed class HeaderArt : Painted
{
    private RectangleF rMin, rMax, rClose;
    private int hover = -1;
    public double Time { get; set; }
    public bool Compact { get; set; }
    public Rectangle AnimRect => new((int)(Width * .64f - Theme.Sf(190)), 0, (int)Theme.Sf(380), Height);
    public HeaderArt() { Height = Theme.S(170); }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        float w = Theme.Sf(46), h = Theme.Sf(34);
        rClose = new RectangleF(Width - w, 0, w, h);
        rMax = new RectangleF(Width - 2 * w, 0, w, h);
        rMin = new RectangleF(Width - 3 * w, 0, w, h);
    }
    private int Hit(Point p) => rClose.Contains(p) ? 3 : rMax.Contains(p) ? 2 : rMin.Contains(p) ? 1 : 0;
    protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.Location); if (h != hover) { hover = h; Invalidate(); } base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = -1; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var f = FindForm(); if (f == null) return;
        switch (Hit(e.Location))
        {
            case 3: f.Close(); break;
            case 2: (f as MainForm)?.ToggleMaximize(); break;
            case 1: f.WindowState = FormWindowState.Minimized; break;
            default: if (f.WindowState != FormWindowState.Maximized) Native.DragWindow(f); break;
        }
    }
    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (Hit(e.Location) == 0) (FindForm() as MainForm)?.ToggleMaximize();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics; Theme.Quality(g);
        float x = Theme.Sf(30), y = Theme.Sf(14);
        if (Compact)
        {
            var ic = Theme.Icon(10);
            Theme.DrawText(g, "\uE921", ic, Theme.Text, rMin, StringAlignment.Center);
            Theme.DrawText(g, "\uE922", ic, Theme.Text, rMax, StringAlignment.Center);
            Theme.DrawText(g, "\uE8BB", ic, Theme.Text, rClose, StringAlignment.Center);
            return;
        }
        var tf = Theme.F(40, FontStyle.Bold);
        float wA = Theme.W(g, "Aqua", tf);
        Theme.Str(g, "Aqua", tf, Theme.Text, x, y);
        Theme.Str(g, "Rise", tf, Theme.Green, x + wA, y);
        Theme.DrawLeafIcon(g, x + wA + Theme.W(g, "Rise", tf) + Theme.Sf(8), y + Theme.Sf(10), Theme.Sf(26), Theme.Green);
        Theme.Str(g, "Plant Health Monitoring System", Theme.F(17), Theme.Text, x, y + Theme.Sf(72));
        float ly = y + Theme.Sf(112);
        var lr = new RectangleF(x, ly, Width * .5f, 3);
        if (lr.Width > 10)
        {
            using var lb = new LinearGradientBrush(lr, Theme.Green, Color.FromArgb(0, Theme.Green), 0f);
            using var lp = new Pen(lb, 2f); g.DrawLine(lp, lr.Left, ly, lr.Right, ly);
        }
        PlantAssets.Prep(g);
        PlantAssets.DrawSapling(g, Width * .64f, Height - Theme.Sf(16), Theme.Sf(1), Time);

        // tagline pill
        var pill = new RectangleF(Width - Theme.Sf(272), Theme.Sf(58), Theme.Sf(244), Theme.Sf(44));
        using (var pp = Theme.Round(pill, pill.Height / 2))
        {
            using var fb = new SolidBrush(Color.FromArgb(190, 240, 248, 238)); g.FillPath(fb, pp);
            using var pen = new Pen(Color.FromArgb(200, Theme.Green), 1.6f); g.DrawPath(pen, pp);
        }
        Theme.DrawLeafIcon(g, pill.X + Theme.Sf(26), pill.Y + pill.Height / 2, Theme.Sf(20), Theme.Green);
        Theme.DrawText(g, "Detect  •  Protect  •  Grow", Theme.F(10.5f), Theme.Text,
            new RectangleF(pill.X + Theme.Sf(44), pill.Y, pill.Width - Theme.Sf(50), pill.Height));

        // window buttons
        var icf = Theme.Icon(10);
        var maxed = FindForm()?.WindowState == FormWindowState.Maximized;
        void Btn(RectangleF r, string glyph, int idx)
        {
            if (hover == idx)
            {
                using var hb = new SolidBrush(idx == 3 ? Color.FromArgb(220, 196, 43, 28) : Color.FromArgb(40, 255, 255, 255));
                g.FillRectangle(hb, r);
            }
            Theme.DrawText(g, glyph, icf, Color.White, r, StringAlignment.Center);
        }
        Btn(rMin, "\uE921", 1); Btn(rMax, maxed ? "\uE923" : "\uE922", 2); Btn(rClose, "\uE8BB", 3);
    }

}

internal sealed class DropZone : Painted
{
    public readonly GlowButton Choose = new() { Text = "Choose Image", IconPainter = Theme.DrawImageIcon, FontSize = 11.5f };
    private Image? img;
    private string caption = "Drag & Drop Image Here";
    private bool hi;
    public Image? Image
    {
        get => img;
        set { var old = img; img = value; old?.Dispose(); Choose.Text = img == null ? "Choose Image" : "Change Image"; PerformLayout(); Invalidate(); }
    }
    public string Caption { get => caption; set { caption = value; Invalidate(); } }
    public bool Highlight { get => hi; set { hi = value; Invalidate(); } }

    public DropZone() { Controls.Add(Choose); }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        int w = Math.Min(Theme.S(270), Math.Max(Theme.S(150), Width - Theme.S(40)));
        Choose.Size = new Size(w, Theme.S(54));
        int y = img == null ? (int)(Height * .66f) - Choose.Height / 2 : Height - Choose.Height - Theme.S(18);
        Choose.Location = new Point((Width - w) / 2, y);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 40 || Height < 40) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(3, 3, Width - 7, Height - 7);
        using var path = Theme.Round(r, Theme.Sf(26));
        using (var fb = new SolidBrush(Color.FromArgb(hi ? 60 : 24, 40, 200, 90))) g.FillPath(fb, path);
        float cx = Width / 2f;
        if (img != null)
        {
            var st = g.Save(); g.SetClip(path);
            float s = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float dw = img.Width * s, dh = img.Height * s;
            g.DrawImage(img, r.X + (r.Width - dw) / 2, r.Y + (r.Height - dh) / 2, dw, dh);
            float bh = Height * .38f;
            using (var shade = new LinearGradientBrush(new RectangleF(r.X, r.Bottom - bh, r.Width, bh + 1), Color.FromArgb(0, 3, 14, 12), Color.FromArgb(215, 3, 14, 12), 90f))
                g.FillRectangle(shade, r.X, r.Bottom - bh, r.Width, bh + 1);
            var cf = Theme.F(10);
            float pw = Math.Min(Theme.W(g, caption, cf) + Theme.Sf(28), r.Width - Theme.Sf(24));
            var pill = new RectangleF(r.X + Theme.Sf(12), r.Y + Theme.Sf(12), pw, Theme.Sf(30));
            using (var pp = Theme.Round(pill, pill.Height / 2))
            using (var pb = new SolidBrush(Color.FromArgb(170, 3, 18, 14))) g.FillPath(pb, pp);
            Theme.DrawText(g, caption, cf, Color.White, new RectangleF(pill.X + Theme.Sf(14), pill.Y, pill.Width - Theme.Sf(20), pill.Height));
            g.Restore(st);
        }
        else
        {
            Theme.DrawImageIcon(g, cx, Height * .2f, Theme.Sf(58), Theme.Cyan);
            Theme.DrawText(g, caption, Theme.F(12.5f), Theme.Text, new RectangleF(Theme.Sf(10), Height * .33f, Width - Theme.Sf(20), Theme.Sf(26)), StringAlignment.Center);
            Theme.DrawText(g, "or", Theme.F(10.5f), Theme.Muted, new RectangleF(0, Height * .33f + Theme.Sf(26), Width, Theme.Sf(22)), StringAlignment.Center);
        }
        using var pen = new Pen(Color.FromArgb(hi ? 255 : 210, Theme.Green), 1.8f) { DashStyle = DashStyle.Dash, DashPattern = new[] { 5f, 4f } };
        g.DrawPath(pen, path);
    }
}

internal sealed class FramedPicture : Painted
{
    private Image? img;
    public Image? Image { get => img; set { var old = img; img = value; old?.Dispose(); Invalidate(); } }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 40 || Height < 40) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(Theme.Sf(6), Theme.Sf(6), Width - Theme.Sf(13), Height - Theme.Sf(13));
        using var path = Theme.Round(r, Theme.Sf(22));
        using (var fb = new SolidBrush(Color.FromArgb(240, 248, 238))) g.FillPath(fb, path);
        var st = g.Save();
        g.SetClip(path);
        if (img != null)
        {
            float s = Math.Max(r.Width / img.Width, r.Height / img.Height);
            float dw = img.Width * s, dh = img.Height * s;
            g.DrawImage(img, r.X + (r.Width - dw) / 2, r.Y + (r.Height - dh) / 2, dw, dh);
        }
        else
        {
            Theme.DrawLeafIcon(g, Width / 2f, Height * .42f, Theme.Sf(70), Color.FromArgb(70, 57, 232, 92));
            Theme.DrawText(g, "Your plant photo will\nappear here after the check", Theme.F(10.5f), Theme.Muted, new RectangleF(Theme.Sf(16), Height * .55f, Width - Theme.Sf(32), Theme.Sf(60)), StringAlignment.Center, StringAlignment.Near, true);
        }
        g.Restore(st);
        using (var glow = new Pen(Color.FromArgb(70, Theme.Green), 5f)) g.DrawPath(glow, path);
        using (var edge = new Pen(Color.FromArgb(200, Theme.Green), 1.5f)) g.DrawPath(edge, path);
        // corner brackets
        float m = Theme.Sf(16), L = Theme.Sf(34);
        using var bp = new Pen(Color.FromArgb(235, 190, 255, 190), Theme.Sf(3.2)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        float x1 = r.Left + m, y1 = r.Top + m, x2 = r.Right - m, y2 = r.Bottom - m;
        g.DrawLines(bp, new[] { new PointF(x1, y1 + L), new PointF(x1, y1), new PointF(x1 + L, y1) });
        g.DrawLines(bp, new[] { new PointF(x2 - L, y1), new PointF(x2, y1), new PointF(x2, y1 + L) });
        g.DrawLines(bp, new[] { new PointF(x1, y2 - L), new PointF(x1, y2), new PointF(x1 + L, y2) });
        g.DrawLines(bp, new[] { new PointF(x2 - L, y2), new PointF(x2, y2), new PointF(x2, y2 - L) });
    }
}

internal sealed class StatusBadge : Painted
{
    private HealthState state = HealthState.Idle;
    private string title = "Ready", message = "Choose a leaf photo to begin.";
    public void SetState(HealthState s, string t, string m) { state = s; title = t; message = m; Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 40 || Height < 60) return;
        var g = e.Graphics; Theme.Quality(g);
        var accent = Theme.StateColor(state);
        float sh = Math.Max(Theme.Sf(54), Math.Min(Height * .46f, Theme.Sf(104)));
        float sw = sh * .88f, cx = Width / 2f, sy = Theme.Sf(2), sx = cx - sw / 2;
        for (int k = 3; k >= 1; k--)
        {
            using var gb = new SolidBrush(Color.FromArgb(14, accent));
            float ew = sw * (1f + .35f * k), eh = sh * (1f + .28f * k);
            g.FillEllipse(gb, cx - ew / 2, sy + sh / 2 - eh / 2, ew, eh);
        }
        var rect = new RectangleF(sx, sy, sw, sh);
        using (var sp = Theme.Shield(rect))
        {
            using var fill = new LinearGradientBrush(rect, ControlPaint.Light(accent, .25f), ControlPaint.Dark(accent, .15f), 90f);
            g.FillPath(fill, sp);
            using var edge = new Pen(Color.FromArgb(220, 230, 255, 230), Theme.Sf(2.4)) { LineJoin = LineJoin.Round };
            g.DrawPath(edge, sp);
        }
        float cy = sy + sh * .46f;
        using var wp = new Pen(Color.White, Math.Max(3f, sh * .07f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        var sf = Theme.F(Math.Max(14, sh / 3.6f), FontStyle.Bold);
        switch (state)
        {
            case HealthState.Healthy:
                g.DrawLines(wp, new[] { new PointF(cx - sw * .2f, cy), new PointF(cx - sw * .04f, cy + sh * .13f), new PointF(cx + sw * .22f, cy - sh * .14f) });
                break;
            case HealthState.Issue: Theme.DrawText(g, "!", sf, Color.White, new RectangleF(sx, sy, sw, sh * .92f), StringAlignment.Center); break;
            case HealthState.Unclear: Theme.DrawText(g, "?", sf, Color.White, new RectangleF(sx, sy, sw, sh * .92f), StringAlignment.Center); break;
            case HealthState.Busy: Theme.DrawText(g, "···", sf, Color.White, new RectangleF(sx, sy, sw, sh * .92f), StringAlignment.Center); break;
            case HealthState.Error:
                g.DrawLine(wp, cx - sw * .16f, cy - sh * .14f, cx + sw * .16f, cy + sh * .14f);
                g.DrawLine(wp, cx + sw * .16f, cy - sh * .14f, cx - sw * .16f, cy + sh * .14f);
                break;
            default: Theme.DrawLeafIcon(g, cx, cy + sh * .04f, sw * .5f, Color.White); break;
        }
        float ty = sy + sh + Theme.Sf(6);
        Theme.DrawText(g, title, Theme.F(24, FontStyle.Bold), state == HealthState.Idle ? Theme.Text : ControlPaint.Light(accent, .1f),
            new RectangleF(0, ty, Width, Theme.Sf(44)), StringAlignment.Center);
        Theme.DrawText(g, message, Theme.F(10.5f), Theme.Text,
            new RectangleF(Theme.Sf(6), ty + Theme.Sf(44), Width - Theme.Sf(12), Math.Max(Theme.Sf(20), Height - ty - Theme.Sf(44))),
            StringAlignment.Center, StringAlignment.Near, true);
    }
}

internal sealed class DetailTiles : Painted
{
    private readonly (string cap, string val, Color col)[] items = new (string, string, Color)[3];
    public DetailTiles() { Reset(); }
    public void Reset() { Set("—", "—", "—", Theme.Muted); }
    public void Set(string plant, string checkedAt, string status, Color statusColor)
    {
        items[0] = ("Plant", plant, Theme.Text);
        items[1] = ("Checked", checkedAt, Theme.Text);
        items[2] = ("Status", status, statusColor);
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 60 || Height < 40) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, Theme.Sf(18));
        using (var fb = new SolidBrush(Color.FromArgb(240, 248, 238))) g.FillPath(fb, path);
        using (var pen = new Pen(Color.FromArgb(150, Theme.Edge), 1.3f)) g.DrawPath(pen, path);
        float cw = r.Width / 3f;
        for (int i = 0; i < 3; i++)
        {
            float x0 = r.X + i * cw, cx = x0 + cw / 2;
            if (i > 0) { using var dv = new Pen(Color.FromArgb(70, Theme.Muted), 1f); g.DrawLine(dv, x0, r.Y + Theme.Sf(14), x0, r.Bottom - Theme.Sf(14)); }
            float iy = r.Y + r.Height * .24f;
            if (i == 0) Theme.DrawLeafIcon(g, cx, iy + Theme.Sf(2), Theme.Sf(20), Theme.Green);
            else
            {
                var icf = Theme.Icon(14);
                var glyph = i == 1 ? "\uE823" : "\uE006";
                float gw = Theme.W(g, glyph, icf);
                Theme.Str(g, glyph, icf, i == 2 ? items[2].col == Theme.Muted ? Theme.Green : items[2].col : Theme.Green, cx - gw / 2, iy - icf.GetHeight(g) / 2 + Theme.Sf(2));
            }
            Theme.DrawText(g, items[i].cap, Theme.F(9.5f), Theme.Text, new RectangleF(x0, r.Y + r.Height * .42f, cw, r.Height * .22f), StringAlignment.Center);
            Theme.DrawText(g, items[i].val, Theme.F(11.5f, FontStyle.Bold), items[i].col, new RectangleF(x0 + Theme.Sf(4), r.Y + r.Height * .64f, cw - Theme.Sf(8), r.Height * .26f), StringAlignment.Center);
        }
    }
}

internal sealed class HistoryRow : Painted
{
    public HistoryItem Item { get; }
    public Bitmap? Thumb { get; }
    private bool hover;
    public HistoryRow(HistoryItem item, Bitmap? thumb)
    {
        Item = item; Thumb = thumb; Cursor = Cursors.Hand; Height = Theme.S(92);
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width < 60) return;
        var g = e.Graphics; Theme.Quality(g);
        var r = new RectangleF(2, 2, Width - 5, Height - 5);
        using var path = Theme.Round(r, Theme.Sf(18));
        using (var fb = new SolidBrush(hover ? Color.FromArgb(202, 228, 204) : Color.FromArgb(240, 248, 238))) g.FillPath(fb, path);
        using (var pen = new Pen(Color.FromArgb(hover ? 230 : 130, hover ? Theme.Green : Theme.Edge), 1.3f)) g.DrawPath(pen, path);
        var tr = new RectangleF(Theme.Sf(14), Theme.Sf(12), Height - Theme.Sf(28), Height - Theme.Sf(28));
        using (var tp = Theme.Round(tr, Theme.Sf(12)))
        {
            var st = g.Save(); g.SetClip(tp);
            if (Thumb != null) g.DrawImage(Thumb, tr);
            else { using var b = new SolidBrush(Color.FromArgb(240, 248, 238)); g.FillRectangle(b, tr); Theme.DrawLeafIcon(g, tr.X + tr.Width / 2, tr.Y + tr.Height / 2, tr.Width * .5f, Theme.Green); }
            g.Restore(st);
        }
        float tx = tr.Right + Theme.Sf(18);
        Theme.DrawText(g, string.IsNullOrWhiteSpace(Item.Plant) || Item.Plant == "—" ? "Plant scan" : Item.Plant, Theme.F(13, FontStyle.Bold), Theme.Text,
            new RectangleF(tx, Theme.Sf(10), Width - tx - Theme.Sf(180), Theme.Sf(34)));
        Theme.DrawText(g, Item.Time.ToString("dd MMM yyyy,  h:mm tt"), Theme.F(10), Theme.Muted,
            new RectangleF(tx, Theme.Sf(44), Width - tx - Theme.Sf(180), Theme.Sf(28)));
        Theme.DrawText(g, Item.Title, Theme.F(13, FontStyle.Bold), Theme.StateColor(Item.State),
            new RectangleF(Width - Theme.Sf(190), 0, Theme.Sf(170), Height), StringAlignment.Far);
    }
}

// ════════════════════════════════════════════════════════════════════
//  Full-report dialog
// ════════════════════════════════════════════════════════════════════
internal sealed class ReportDialog : Form
{
    public ReportDialog(string title, string report)
    {
        Text = "AquaRise – " + title;
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(Theme.S(780), Theme.S(660));
        BackColor = Theme.Bg1; ForeColor = Theme.Text; Font = Theme.F(10);
        var rtb = new RichTextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, DetectUrls = false,
            BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, Font = Theme.F(12)
        };
        foreach (var line in report.Replace("\r", "").Split('\n'))
        {
            var tl = line.Trim();
            bool head = tl.Length > 0 && tl.Length < 70 && (tl.EndsWith(":") || Regex.IsMatch(tl, @"^\d+[\.\)]\s"));
            rtb.SelectionStart = rtb.TextLength; rtb.SelectionLength = 0;
            rtb.SelectionFont = head ? Theme.F(12.5f, FontStyle.Bold) : Theme.F(12);
            rtb.SelectionColor = head ? Theme.Green : Theme.Text;
            rtb.AppendText(line + "\n");
        }
        rtb.Select(0, 0);
        var host = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(18)), BackColor = Theme.Bg1 };
        host.Controls.Add(rtb);
        var close = new GlowButton { Text = "Close", Primary = true, Dock = DockStyle.Fill, FontSize = 11 };
        close.Click += (_, _) => Close();
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(72), Padding = new Padding(Theme.S(200), Theme.S(6), Theme.S(200), Theme.S(12)), BackColor = Theme.Bg1 };
        bottom.Controls.Add(close);
        Controls.Add(host);
        Controls.Add(bottom);
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int val, int size);
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int on = 1; DwmSetWindowAttribute(Handle, 20, ref on, 4);   // dark title bar
    }
}

// ════════════════════════════════════════════════════════════════════
//  Main window
// ════════════════════════════════════════════════════════════════════
public sealed class MainForm : Form
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly AppSettings settings = AppSettings.Load();
    private readonly List<HistoryItem> history;

    // pages
    private readonly Painted pagesHost = new();
    private Painted homePage = null!, historyPage = null!, aboutPage = null!, settingsPage = null!;
    private NavButton navHome = null!, navAbout = null!, navHistory = null!, navSettings = null!, navExit = null!;

    // home widgets
    private DropZone dropZone = null!;
    private GlowButton cameraBtn = null!, checkBtn = null!, reportBtn = null!;
    private FramedPicture framed = null!;
    private StatusBadge badge = null!;
    private DetailTiles tiles = null!;

    // history / settings widgets
    private FlowLayoutPanel historyFlow = null!;
    private readonly List<Bitmap> thumbs = new();
    private TextBox txtApi = null!;
    private NumericUpDown numCam = null!;
    private CheckBox chkFlip = null!;
    private ComboBox cmbIntro = null!;
    private IntroOverlay? intro;
    private Painted livePage = null!, botPage = null!;
    private NavButton navLive = null!, navBot = null!, navDash = null!;
    private DashPage dashPage = null!;

    // state
    private readonly System.Windows.Forms.Timer cameraTimer = new() { Interval = 33 };
    private readonly System.Windows.Forms.Timer animTimer = new() { Interval = 40 };
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    private SidebarPanel sidebarPanel = null!;
    private VideoCapture? camera;
    private Mat? currentFrame;
    private byte[]? selectedBytes;
    private string selectedMime = "image/jpeg";
    private string? lastReport, lastTitle;

    public MainForm()
    {
        Text = "AquaRise Plant Monitoring";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1600, 900);
        MinimumSize = new Size(Math.Min(Theme.S(1120), wa.Width), Math.Min(Theme.S(720), wa.Height));
        Size = new Size(Math.Min(Theme.S(1420), wa.Width - Theme.S(40)), Math.Min(Theme.S(840), wa.Height - Theme.S(40)));
        Padding = new Padding(Theme.S(5));
        BackColor = Theme.Bg1; ForeColor = Theme.Text; Font = Theme.F(10);
        DoubleBuffered = true;

        history = LoadHistory();
        BuildUi();
        ShowPage(dashPage, navDash);
        EnableDrop(homePage);
        cameraTimer.Tick += CameraTimer_Tick;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath); } catch { }
        animTimer.Tick += (_, _) => Animate();
        animTimer.Start();
        Resize += (_, _) => header?.Invalidate();
    }

    private HeaderArt header = null!;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.Style |= 0x20000; /* WS_MINIMIZEBOX: taskbar minimise */ return cp; }
    }

    protected override void WndProc(ref Message m)
    {
        // resize handles for the borderless window
        if (m.Msg == 0x84 && WindowState == FormWindowState.Normal)
        {
            long lp = m.LParam.ToInt64();
            var p = PointToClient(new Point((short)(lp & 0xFFFF), (short)((lp >> 16) & 0xFFFF)));
            int g = Theme.S(8);
            bool l = p.X < g, r = p.X >= Width - g, t = p.Y < g, b = p.Y >= Height - g;
            int hit = t && l ? 13 : t && r ? 14 : b && l ? 16 : b && r ? 17 : l ? 10 : r ? 11 : t ? 12 : b ? 15 : 0;
            if (hit != 0) { m.Result = (IntPtr)hit; return; }
        }
        base.WndProc(ref m);
    }

    public void ToggleMaximize()
    {
        if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
        else { MaximizedBounds = Screen.FromControl(this).WorkingArea; WindowState = FormWindowState.Maximized; }
        header?.Invalidate();
    }

    private Bitmap? bgCache;
    protected override void OnSizeChanged(EventArgs e) { bgCache?.Dispose(); bgCache = null; base.OnSizeChanged(e); }

    private void BuildBackground()
    {
        bgCache?.Dispose(); bgCache = null;
        if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        var bmp = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            var rc = new Rectangle(Point.Empty, bmp.Size);
            using (var bg = new LinearGradientBrush(rc, Theme.Bg1, Theme.Bg2, 45f)) g.FillRectangle(bg, rc);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = new GraphicsPath())
            {
                path.AddEllipse(bmp.Width * .42f, -bmp.Height * .25f, bmp.Width * .75f, bmp.Height * .95f);
                using var pg = new PathGradientBrush(path) { CenterColor = Color.FromArgb(80, 30, 150, 60), SurroundColors = new[] { Color.FromArgb(0, 0, 0, 0) } };
                g.FillPath(pg, path);
            }
            PlantAssets.Prep(g);
            float bx = bmp.Width - Theme.Sf(26), byy = bmp.Height + Theme.Sf(6);
            PlantAssets.DrawBranch(g, new PointF(bx, byy), -26, Theme.Sf(340), 0.8, 0.0, 0, .95f, 0f);
            PlantAssets.DrawBranch(g, new PointF(bx, byy), -52, Theme.Sf(270), 0.8, 1.3, 1, .95f, 0f);
            PlantAssets.DrawBranch(g, new PointF(bx, byy), -6, Theme.Sf(230), 0.8, 2.6, 2, .95f, 0f);
            PlantAssets.DrawBranch(g, new PointF(bmp.Width * .30f, byy), 14, Theme.Sf(150), 0.8, 3.4, 1, .9f, 0f);
            PlantAssets.DrawBranch(g, new PointF(bmp.Width * .30f, byy), -16, Theme.Sf(130), 0.8, 4.2, 0, .9f, 0f);
            using var pen = new Pen(Color.FromArgb(120, Theme.Green), 2f);
            g.DrawRectangle(pen, 0, 0, bmp.Width - 1, bmp.Height - 1);
        }
        bgCache = bmp;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        if (bgCache == null) BuildBackground();
        if (bgCache == null) return;
        var r = Rectangle.Intersect(e.ClipRectangle, new Rectangle(Point.Empty, bgCache.Size));
        if (r.IsEmpty) return;
        var g = e.Graphics;
        g.InterpolationMode = InterpolationMode.NearestNeighbor;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        g.DrawImage(bgCache, r, r.X, r.Y, r.Width, r.Height, GraphicsUnit.Pixel);
    }

    // ───────────────────────── UI construction ─────────────────────────
    private void BuildUi()
    {
        var content = new Painted { Dock = DockStyle.Fill };
        pagesHost.Dock = DockStyle.Fill;
        pagesHost.Padding = new Padding(Theme.S(26), 0, Theme.S(26), Theme.S(22));
        header = new HeaderArt { Dock = DockStyle.Top };
        content.Controls.Add(pagesHost);
        content.Controls.Add(header);

        var sidebar = new SidebarPanel { Dock = DockStyle.Left, Width = Theme.S(252), Padding = new Padding(0, Theme.S(244), 0, Theme.S(130)) };
        sidebarPanel = sidebar;
        var nav = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 9 };
        for (int i = 0; i < 8; i++) nav.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(42)));
        nav.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        NavButton Nav(string text, string glyph, int row)
        {
            var b = new NavButton { Text = text, Glyph = glyph, Dock = DockStyle.Fill, Margin = new Padding(Theme.S(16), Theme.S(5), Theme.S(16), Theme.S(5)) };
            nav.Controls.Add(b, 0, row); return b;
        }
        navDash = Nav("Home", "\uE80F", 0);
        navHome = Nav("Leaf Scanner", "\uE721", 2);
        navLive = Nav("Live Monitoring", "\uE722", 1);
        navBot = Nav("AquaBot", "\uE8BD", 3);
        navAbout = Nav("About", "\uE946", 4);
        navHistory = Nav("History", "\uE81C", 5);
        navSettings = Nav("Settings", "\uE713", 6);
        navExit = Nav("Exit", "\uE7E8", 7);
        sidebar.Controls.Add(nav);

        navHome.Click += (_, _) => ShowPage(homePage, navHome);
        navDash.Click += (_, _) => { dashPage.Reload(); ShowPage(dashPage, navDash); };
        navLive.Click += (_, _) => ShowPage(livePage, navLive);
        navBot.Click += (_, _) => ShowPage(botPage, navBot);
        navAbout.Click += (_, _) => ShowPage(aboutPage, navAbout);
        navHistory.Click += (_, _) => { RebuildHistory(); ShowPage(historyPage, navHistory); };
        navSettings.Click += (_, _) => { txtApi.Text = settings.ApiUrl; numCam.Value = Math.Clamp(settings.CameraIndex, 0, 9); chkFlip.Checked = settings.FlipCamera; cmbIntro.SelectedIndex = Math.Clamp(settings.IntroChoice, 0, 2); ShowPage(settingsPage, navSettings); };
        navExit.Click += (_, _) => Close();

        homePage = BuildHomePage();
        historyPage = BuildHistoryPage();
        aboutPage = BuildAboutPage();
        settingsPage = BuildSettingsPage();
        livePage = new LivePage(settings);
        botPage = new BotPage(settings);
        dashPage = new DashPage(() => ((LivePage)livePage).Running, () => ShowPage(botPage, navBot));
        foreach (var p in new[] { dashPage, homePage, livePage, botPage, historyPage, aboutPage, settingsPage }) { p.Dock = DockStyle.Fill; pagesHost.Controls.Add(p); }

        Controls.Add(content);
        Controls.Add(sidebar);
    }

    private Painted BuildHomePage()
    {
        var page = new Painted();
        var grid = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        page.Controls.Add(grid);

        // ---- Upload card ----
        var up = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(6), Theme.S(10), Theme.S(6)), Padding = new Padding(Theme.S(24), Theme.S(18), Theme.S(24), Theme.S(20)) };
        var t = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6 };
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(62)));
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(34)));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(56)));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(14)));
        t.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(68)));
        t.Controls.Add(new CardTitle { Title = "Upload Plant Image", Subtitle = "Select or drag & drop a leaf image", Dock = DockStyle.Fill }, 0, 0);
        dropZone = new DropZone { Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(4), 0, Theme.S(2)) };
        dropZone.Choose.Click += (_, _) => ChoosePhoto("Gallery");
        t.Controls.Add(dropZone, 0, 1);
        t.Controls.Add(new OrDivider { Dock = DockStyle.Fill }, 0, 2);

        cameraBtn = new GlowButton { Text = "From Camera", Glyph = "\uE722", Dock = DockStyle.Fill, Margin = new Padding(0, Theme.S(2), 0, Theme.S(2)) };
        cameraBtn.Click += (_, _) => ToggleCameraOrCapture();
        t.Controls.Add(cameraBtn, 0, 3);

        checkBtn = new GlowButton { Text = "Check Plant Health", Glyph = "\uE721", Primary = true, Arrow = true, FontSize = 13.5f, Dock = DockStyle.Fill };
        checkBtn.Click += async (_, _) => await AnalyseAsync();
        t.Controls.Add(checkBtn, 0, 5);
        up.Controls.Add(t);
        grid.Controls.Add(up, 0, 0);

        // ---- Result card ----
        var res = new CardPanel { Dock = DockStyle.Fill, Margin = new Padding(Theme.S(10), Theme.S(6), 0, Theme.S(6)), Padding = new Padding(Theme.S(24), Theme.S(18), Theme.S(24), Theme.S(20)) };
        var rt = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        rt.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(62)));
        rt.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        rt.Controls.Add(new CardTitle { Title = "Detection Result", Subtitle = "", Dock = DockStyle.Fill, Compact = false }, 0, 0);

        var body = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        framed = new FramedPicture { Dock = DockStyle.Fill, Margin = new Padding(0, 0, Theme.S(10), 0) };
        body.Controls.Add(framed, 0, 0);

        var right = new FlatTable { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(30)));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(100)));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, Theme.S(56)));
        badge = new StatusBadge { Dock = DockStyle.Fill };
        right.Controls.Add(badge, 0, 0);
        right.Controls.Add(new CardTitle { Title = "Plant Details", Compact = true, Dock = DockStyle.Fill }, 0, 1);
        tiles = new DetailTiles { Dock = DockStyle.Fill };
        right.Controls.Add(tiles, 0, 2);
        reportBtn = new GlowButton { Text = "View Full Report", Glyph = "\uE8A5", Dock = DockStyle.Fill, Enabled = false, Margin = new Padding(0, Theme.S(8), 0, 0) };
        reportBtn.Click += (_, _) => { if (lastReport != null) { using var d = new ReportDialog(lastTitle ?? "Report", lastReport) { Icon = Icon }; d.ShowDialog(this); } };
        right.Controls.Add(reportBtn, 0, 3);
        body.Controls.Add(right, 1, 0);
        rt.Controls.Add(body, 0, 1);
        res.Controls.Add(rt);
        grid.Controls.Add(res, 1, 0);
        return page;
    }

    private Painted BuildHistoryPage()
    {
        var page = new Painted();
        var card = new CardPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(Theme.S(24), Theme.S(18), Theme.S(24), Theme.S(20)) };
        historyFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Color.Transparent };
        historyFlow.SizeChanged += (_, _) => FitHistoryRows();
        var top = new Painted { Dock = DockStyle.Top, Height = Theme.S(66) };
        var clear = new GlowButton { Text = "Clear History", Glyph = "\uE74D", Dock = DockStyle.Right, Width = Theme.S(190), Margin = Padding.Empty };
        clear.Click += (_, _) => ClearHistory();
        top.Controls.Add(new CardTitle { Title = "Scan History", Subtitle = "Your previous plant checks (saved on this PC)", Dock = DockStyle.Fill });
        top.Controls.Add(clear);
        card.Controls.Add(historyFlow);
        card.Controls.Add(top);
        page.Controls.Add(card);
        return page;
    }

    private Painted BuildAboutPage()
    {
        var page = new Painted();
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(28), Theme.S(18), Theme.S(28), Theme.S(20)) };
        var lbl = new Label
        {
            Dock = DockStyle.Fill, BackColor = Color.Transparent, ForeColor = Theme.Text, Font = Theme.F(12), UseMnemonic = false,
            Padding = new Padding(0, Theme.S(14), 0, 0),
            Text = "AquaRise is a plant health monitoring system. Take a photo with your laptop camera or choose a leaf image, " +
                   "and the AI gives you visual guidance: overall condition, visible symptoms, possible causes and safe care steps.\n\n" +
                   "How to use\n" +
                   "1.  Drag & drop a leaf photo, or use Choose Image / From Camera / From Gallery.\n" +
                   "2.  Press Check Plant Health.\n" +
                   "3.  Read the result and tap View Full Report for detailed care tips.\n\n" +
                   "Important\n" +
                   "This app gives visual guidance only. One photo cannot reliably confirm every disease or diagnose soil, watering or nutrient problems. " +
                   "For serious or persistent plant problems please consult a local agriculture expert.\n\n" +
                   "Version 1.0.0   •   Detect • Protect • Grow"
        };
        card.Controls.Add(lbl);
        card.Controls.Add(new CardTitle { Title = "About AquaRise", Subtitle = "Smart Plant Health Detection", Glyph = "\uE946", Dock = DockStyle.Top, Height = Theme.S(66) });
        page.Controls.Add(card);
        return page;
    }

    private Painted BuildSettingsPage()
    {
        var page = new Painted();
        var card = new CardPanel { Dock = DockStyle.Fill, Padding = new Padding(Theme.S(28), Theme.S(18), Theme.S(28), Theme.S(20)) };
        var flow = new FlowLayoutPanel { AutoScroll = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent, Padding = new Padding(0, Theme.S(12), 0, 0) };
        Label L(string s) => new() { Text = s, AutoSize = true, ForeColor = Theme.Muted, BackColor = Color.Transparent, Font = Theme.F(10.5f), Margin = new Padding(0, Theme.S(12), 0, Theme.S(6)) };
        txtApi = new TextBox { Width = Theme.S(640), BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11.5f), Text = settings.ApiUrl };
        numCam = new NumericUpDown { Width = Theme.S(100), Minimum = 0, Maximum = 9, BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Font = Theme.F(11.5f), Value = Math.Clamp(settings.CameraIndex, 0, 9) };
        chkFlip = new CheckBox
        {
            Text = "Flip camera image  (turn this on if the live camera looks mirrored)", AutoSize = true, Checked = settings.FlipCamera,
            ForeColor = Theme.Text, BackColor = Color.Transparent, Font = Theme.F(11), Cursor = Cursors.Hand,
            Margin = new Padding(0, Theme.S(22), 0, 0), UseVisualStyleBackColor = false
        };
        cmbIntro = new ComboBox { Width = Theme.S(320), DropDownStyle = ComboBoxStyle.DropDownList, BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, FlatStyle = FlatStyle.Flat, Font = Theme.F(11.5f) };
        cmbIntro.Items.AddRange(new object[] { "Intro 1 (13 sec) - Default", "Intro 2 (15 sec)", "Intro off" });
        cmbIntro.SelectedIndex = Math.Clamp(settings.IntroChoice, 0, 2);
        var preview = new GlowButton { Text = "Preview Intro", Width = Theme.S(180), Height = Theme.S(44), Margin = new Padding(Theme.S(12), 0, 0, 0) };
        preview.Click += (_, _) => PlayIntro(cmbIntro.SelectedIndex);
        var introRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
        introRow.Controls.Add(cmbIntro); introRow.Controls.Add(preview);
        var save = new GlowButton { Text = "Save Settings", Primary = true, Width = Theme.S(220), Height = Theme.S(52), Margin = new Padding(0, Theme.S(22), Theme.S(12), 0) };
        var reset = new GlowButton { Text = "Reset to Default", Width = Theme.S(220), Height = Theme.S(52), Margin = new Padding(0, Theme.S(22), 0, 0) };
        save.Click += (_, _) =>
        {
            var url = txtApi.Text.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
            { MessageBox.Show(this, "Please enter a valid http(s) URL.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
            settings.ApiUrl = url; settings.CameraIndex = (int)numCam.Value; settings.FlipCamera = chkFlip.Checked; settings.IntroChoice = cmbIntro.SelectedIndex; settings.Save();
            MessageBox.Show(this, "Settings saved.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        reset.Click += (_, _) => { txtApi.Text = AppSettings.DefaultApi; numCam.Value = 0; chkFlip.Checked = true; cmbIntro.SelectedIndex = 0; };
        var btnRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, BackColor = Color.Transparent, WrapContents = false };
        btnRow.Controls.Add(save); btnRow.Controls.Add(reset);
        flow.Controls.Add(L("Analysis server URL"));
        flow.Controls.Add(txtApi);
        flow.Controls.Add(L("Camera number (0 = default laptop camera, try 1 for an external webcam)"));
        flow.Controls.Add(numCam);
        flow.Controls.Add(chkFlip);
        flow.Controls.Add(L("Intro video (choose, then press Save Settings)"));
        flow.Controls.Add(introRow);
        flow.Controls.Add(btnRow);
        card.Controls.Add(flow);
        card.Controls.Add(new CardTitle { Title = "Settings", Subtitle = "Server and camera options", Glyph = "\uE713", Dock = DockStyle.Top, Height = Theme.S(66) });
        page.Controls.Add(card);
        return page;
    }

    // ───────────────────────── Intro ─────────────────────────
    private void PlayIntro(int choice)
    {
        if (intro is { IsDisposed: false }) return;
        intro = IntroOverlay.Create(choice);
        if (intro == null) return;
        intro.Bounds = ClientRectangle;
        intro.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(intro);
        Controls.SetChildIndex(intro, 0);
        intro.Focus();
        intro.Start();
    }

    protected override void OnLoad(EventArgs e) { base.OnLoad(e); PlayIntro(settings.IntroChoice); }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (intro is { IsDisposed: false }) { if (keyData is Keys.Escape or Keys.Space) intro.Skip(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void ShowPage(Painted page, NavButton active)
    {
        foreach (var p in new[] { dashPage, homePage, livePage, botPage, historyPage, aboutPage, settingsPage }) p.Visible = p == page;
        foreach (var n in new[] { navDash, navHome, navLive, navBot, navAbout, navHistory, navSettings, navExit }) n.Selected = n == active;
        if (page != homePage) StopCamera();
        bool full = page == livePage;
        header.Compact = full;
        header.Height = Theme.S(full ? 34 : 170);
        page.Parent!.Padding = full ? new Padding(0) : new Padding(Theme.S(26), 0, Theme.S(26), Theme.S(22));
        header.Invalidate();
    }

    // ───────────────────────── Drag & drop ─────────────────────────
    private void EnableDrop(Control c)
    {
        c.AllowDrop = true;
        c.DragEnter += (_, e) =>
        {
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true) { e.Effect = DragDropEffects.Copy; dropZone.Highlight = true; }
        };
        c.DragLeave += (_, _) => dropZone.Highlight = false;
        c.DragDrop += (_, e) =>
        {
            dropZone.Highlight = false;
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
            {
                var f = files.FirstOrDefault(x => Regex.IsMatch(x, @"\.(jpe?g|png|webp|bmp)$", RegexOptions.IgnoreCase));
                if (f != null) LoadImageFile(f, "Drag & Drop");
                else Info("Please drop a JPG, PNG or WEBP image.");
            }
        };
        foreach (Control child in c.Controls) EnableDrop(child);
    }

    // ───────────────────────── Photo selection ─────────────────────────
    private void ChoosePhoto(string source)
    {
        StopCamera();
        using var dialog = new OpenFileDialog { Title = "Choose a plant photo", Filter = "Plant images|*.jpg;*.jpeg;*.png;*.webp;*.bmp", CheckFileExists = true };
        if (dialog.ShowDialog(this) == DialogResult.OK) LoadImageFile(dialog.FileName, source);
    }

    private void LoadImageFile(string path, string source)
    {
        try
        {
            StopCamera();
            var bytes = File.ReadAllBytes(path);
            var mime = Path.GetExtension(path).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);
            if (bytes.Length > 4_000_000 || Math.Max(img.Width, img.Height) > 3000)
            { bytes = EncodeJpeg(img, 1600); mime = "image/jpeg"; }
            SetSelected(bytes, mime, Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open this image. Please choose a JPG, PNG or WEBP photo.\n\n" + ex.Message, "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SetSelected(byte[] bytes, string mime, string caption)
    {
        selectedBytes = bytes; selectedMime = mime;
        using var ms = new MemoryStream(bytes);
        using var img = Image.FromStream(ms);
        dropZone.Image = new Bitmap(img);   // photo lives inside the upload box
        framed.Image = null;
        dropZone.Caption = caption.Length > 34 ? caption[..31] + "…" : caption;
        badge.SetState(HealthState.Idle, "Photo ready", "Tap “Check Plant Health” to analyse this leaf.");
        tiles.Reset(); lastReport = null; reportBtn.Enabled = false;
    }

    private static Bitmap BitmapFromBytes(byte[] b)
    {
        using var ms = new MemoryStream(b);
        using var im = Image.FromStream(ms);
        return new Bitmap(im);
    }

    private static byte[] EncodeJpeg(Image img, int maxSide)
    {
        double s = Math.Min(1.0, (double)maxSide / Math.Max(img.Width, img.Height));
        int w = Math.Max(1, (int)(img.Width * s)), h = Math.Max(1, (int)(img.Height * s));
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.Clear(Color.White); g.DrawImage(img, 0, 0, w, h); }
        var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
        using var ps = new EncoderParameters(1);
        ps.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
        using var outMs = new MemoryStream();
        bmp.Save(outMs, enc, ps);
        return outMs.ToArray();
    }

    // ───────────────────────── Camera ─────────────────────────
    private void Animate()
    {
        if (WindowState == FormWindowState.Minimized || !Visible) return;
        double t = clock.Elapsed.TotalSeconds;
        header.Time = t; header.Invalidate(header.AnimRect);
        sidebarPanel.Time = t; sidebarPanel.Invalidate(sidebarPanel.AnimRect);
    }

    private void ToggleCameraOrCapture()
    {
        if (camera is null) { StartCamera(); return; }
        if (currentFrame is null || currentFrame.Empty()) { Info("The camera has not provided an image yet. Please wait a moment and try again."); return; }
        if (!Cv2.ImEncode(".jpg", currentFrame, out var bytes)) { Info("Could not capture the camera image. Please try again."); return; }
        StopCamera();
        SetSelected(bytes, "image/jpeg", "Camera photo");
    }

    private void StartCamera()
    {
        try
        {
            camera = new VideoCapture(settings.CameraIndex, VideoCaptureAPIs.DSHOW);
            if (!camera.IsOpened()) throw new InvalidOperationException("No camera was found. Check Windows camera privacy settings (or the camera number in Settings) and try again.");
            currentFrame = new Mat();
            cameraBtn.Text = "Capture Photo";
            dropZone.Caption = "Camera is on…";
            badge.SetState(HealthState.Idle, "Camera on", "Point the camera at a leaf, then press “Capture Photo”.");
            cameraTimer.Start();
        }
        catch (Exception ex) { StopCamera(); MessageBox.Show(this, ex.Message, "Camera unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void CameraTimer_Tick(object? sender, EventArgs e)
    {
        if (camera is null || currentFrame is null) return;
        try
        {
            if (camera.Read(currentFrame) && !currentFrame.Empty())
            {
                if (settings.FlipCamera) Cv2.Flip(currentFrame, currentFrame, FlipMode.Y);   // un-mirror
                dropZone.Image = BitmapConverter.ToBitmap(currentFrame);
            }
        }
        catch { StopCamera(); }
    }

    private void StopCamera()
    {
        cameraTimer.Stop();
        camera?.Release(); camera?.Dispose(); camera = null;
        currentFrame?.Dispose(); currentFrame = null;
        if (cameraBtn != null) cameraBtn.Text = "From Camera";
    }

    // ───────────────────────── Analysis ─────────────────────────
    private async Task AnalyseAsync()
    {
        if (selectedBytes is null || selectedBytes.Length == 0) { Info("Please choose a plant photo or take one with the camera first."); return; }
        StopCamera();
        checkBtn.Enabled = false; checkBtn.Text = "Analysing…";
        badge.SetState(HealthState.Busy, "Analysing…", "Looking closely at your leaf. This can take a few seconds.");
        tiles.Reset(); reportBtn.Enabled = false; lastReport = null;
        try
        {
            var payload = new { imageBase64 = Convert.ToBase64String(selectedBytes), mimeType = selectedMime };
            using var response = await Client.PostAsJsonAsync(settings.ApiUrl, payload);
            var body = await response.Content.ReadAsStringAsync();
            string? text = null, err = null;
            try
            {
                using var json = JsonDocument.Parse(body);
                if (json.RootElement.TryGetProperty("text", out var t)) text = t.GetString();
                if (json.RootElement.TryGetProperty("error", out var er)) err = er.GetString();
            }
            catch (JsonException) { }
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException(err ?? $"Analysis failed (HTTP {(int)response.StatusCode}). Please try again.");
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException(err ?? "The AI returned an empty result. Please try another photo.");

            var (state, title, msg) = Interpret(text);
            var plant = ExtractPlant(text);
            lastReport = CleanMarkdown(text); lastTitle = title;
            badge.SetState(state, title, msg);
            tiles.Set(plant, DateTime.Now.ToString("h:mm tt"), title, Theme.StateColor(state));
            reportBtn.Enabled = true;
            framed.Image = BitmapFromBytes(selectedBytes);
            AddHistory(new HistoryItem { State = state, Title = title, Plant = plant, Report = lastReport }, selectedBytes);
        }
        catch (TaskCanceledException) { Fail("Timed out", "The request took too long. Check your internet connection and try again."); }
        catch (HttpRequestException) { Fail("No connection", "Could not reach the AquaRise server. Please check your internet connection."); }
        catch (Exception ex) { Fail("Couldn’t analyse", ex.Message); }
        finally { checkBtn.Enabled = true; checkBtn.Text = "Check Plant Health"; }
    }

    private void Fail(string title, string msg)
    {
        badge.SetState(HealthState.Error, title, msg);
        tiles.Reset(); lastReport = null; reportBtn.Enabled = false;
    }

    private static (HealthState, string, string) Interpret(string raw)
    {
        var t = raw.ToLowerInvariant();
        if (t.Length > 500) t = t[..500];
        int Find(string pattern) { var m = Regex.Match(t, pattern); return m.Success ? m.Index : int.MaxValue; }
        int iIssue = Find(@"possible issue|unhealthy|issue|disease|infect|deficien|stress|damage|pest|fung");
        int iHealthy = Find(@"\bhealthy\b|good condition");
        int iUnclear = Find(@"unclear|not a plant|cannot determine|too blurry");
        int min = Math.Min(iIssue, Math.Min(iHealthy, iUnclear));
        if (min == int.MaxValue || min == iUnclear) return (HealthState.Unclear, "Unclear", "The photo isn’t clear enough. Try a closer, well-lit photo of a single leaf.");
        if (min == iHealthy) return (HealthState.Healthy, "Healthy!", "Your plant is in good condition.");
        return (HealthState.Issue, "Possible Issue", "Some visible signs need attention. Open the full report for care steps.");
    }

    private static string ExtractPlant(string raw)
    {
        var clean = raw.Replace("*", "");
        var h = Regex.Match(clean, @"(?i)identif\w*");
        if (!h.Success) return "Not sure";
        var lines = clean[(h.Index + h.Length)..].Split('\n')
            .Select(l => l.Trim(' ', ':', '-', '–', '\t', '\r')).Where(l => l.Length > 2 && !l.StartsWith("(")).ToList();
        if (lines.Count == 0) return "Not sure";
        var sentence = lines[0];
        var m = Regex.Match(sentence, @"(?i)\b(?:likely|probably|possibly)\s+(?:an?\s+)?([^,\.;\(]{2,40})");
        if (!m.Success) m = Regex.Match(sentence, @"(?i)\bknown as\s+([^,\.;\(]{2,40})");
        if (!m.Success) m = Regex.Match(sentence, @"(?i)\b(?:appears to be|looks like|is)\s+(?:an?\s+)?([^,\.;\(]{2,40})");
        if (!m.Success) m = Regex.Match(sentence, @"^([^,\.;\(:]{2,40})");
        if (!m.Success) return "Not sure";
        var s = m.Groups[1].Value.Trim();
        if (s.Length < 2 || Regex.IsMatch(s, @"^(not|unable|cannot|can’t|can't|unknown|unclear)", RegexOptions.IgnoreCase)) return "Not sure";
        return s.Length > 22 ? s[..21] + "…" : s;
    }

    private static string CleanMarkdown(string s)
    {
        s = s.Replace("\r", "");
        s = Regex.Replace(s, @"^\s{0,3}#{1,6}\s*", "", RegexOptions.Multiline);
        s = Regex.Replace(s, @"^\s*[\*\-]\s+", "• ", RegexOptions.Multiline);
        return s.Replace("**", "").Replace("__", "").Replace("*", "").Trim();
    }

    // ───────────────────────── History ─────────────────────────
    private static string HistDir { get { var d = Path.Combine(AppSettings.Folder, "history"); Directory.CreateDirectory(d); return d; } }
    private static string HistFile => Path.Combine(AppSettings.Folder, "history.json");

    private static List<HistoryItem> LoadHistory()
    {
        try { if (File.Exists(HistFile)) return JsonSerializer.Deserialize<List<HistoryItem>>(File.ReadAllText(HistFile)) ?? new(); }
        catch { }
        return new();
    }
    private void SaveHistory() { try { File.WriteAllText(HistFile, JsonSerializer.Serialize(history)); } catch { } }

    private void AddHistory(HistoryItem item, byte[] image)
    {
        try { File.WriteAllBytes(Path.Combine(HistDir, item.Id + ".img"), image); } catch { }
        history.Insert(0, item);
        while (history.Count > 40)
        {
            var old = history[^1]; history.RemoveAt(history.Count - 1);
            try { File.Delete(Path.Combine(HistDir, old.Id + ".img")); } catch { }
        }
        SaveHistory();
    }

    private void ClearHistory()
    {
        if (history.Count == 0) return;
        if (MessageBox.Show(this, "Delete all saved scans from this PC?", "AquaRise", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        foreach (var h in history) { try { File.Delete(Path.Combine(HistDir, h.Id + ".img")); } catch { } }
        history.Clear(); SaveHistory(); RebuildHistory();
    }

    private Bitmap? LoadThumb(string id)
    {
        try
        {
            var p = Path.Combine(HistDir, id + ".img");
            if (!File.Exists(p)) return null;
            using var ms = new MemoryStream(File.ReadAllBytes(p));
            using var img = Image.FromStream(ms);
            int size = Theme.S(72);
            var bmp = new Bitmap(size, size);
            using var g = Graphics.FromImage(bmp);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            float s = Math.Max((float)size / img.Width, (float)size / img.Height);
            float dw = img.Width * s, dh = img.Height * s;
            g.DrawImage(img, (size - dw) / 2, (size - dh) / 2, dw, dh);
            return bmp;
        }
        catch { return null; }
    }

    private void RebuildHistory()
    {
        historyFlow.SuspendLayout();
        foreach (Control c in historyFlow.Controls.Cast<Control>().ToList()) { historyFlow.Controls.Remove(c); c.Dispose(); }
        foreach (var b in thumbs) b.Dispose();
        thumbs.Clear();
        if (history.Count == 0)
        {
            historyFlow.Controls.Add(new Label { Text = "No scans yet. Check a plant and it will appear here.", AutoSize = true, ForeColor = Theme.Muted, BackColor = Color.Transparent, Font = Theme.F(12), Margin = new Padding(4, Theme.S(20), 0, 0) });
        }
        foreach (var item in history)
        {
            var thumb = LoadThumb(item.Id); if (thumb != null) thumbs.Add(thumb);
            var row = new HistoryRow(item, thumb) { Margin = new Padding(0, 0, 0, Theme.S(10)) };
            row.Click += (_, _) => { using var d = new ReportDialog(item.Title, item.Report) { Icon = Icon }; d.ShowDialog(this); };
            historyFlow.Controls.Add(row);
        }
        historyFlow.ResumeLayout();
        FitHistoryRows();
    }

    private void FitHistoryRows()
    {
        int w = historyFlow.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - Theme.S(6);
        foreach (Control c in historyFlow.Controls) if (c is HistoryRow r && w > 100) r.Width = w;
    }

    // ───────────────────────── Misc ─────────────────────────
    private void Info(string msg) => MessageBox.Show(this, msg, "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Information);

    protected override void OnFormClosing(FormClosingEventArgs e) { StopCamera(); base.OnFormClosing(e); }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { StopCamera(); cameraTimer.Dispose(); animTimer.Dispose(); bgCache?.Dispose(); framed?.Image?.Dispose(); foreach (var b in thumbs) b.Dispose(); }
        base.Dispose(disposing);
    }
}

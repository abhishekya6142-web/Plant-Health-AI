using System.Drawing.Drawing2D;
using System.Text.Json;

namespace AquaRise.Windows;

// Painted on a 1400x941 design canvas over the user's own background art.
internal sealed class LivePage : Painted
{
    private readonly AppSettings settings;
    private readonly TextBox name = new() { PlaceholderText = "Plant name", BorderStyle = BorderStyle.FixedSingle };
    private readonly NumericUpDown minutes = new() { Minimum = 1, Maximum = 1440, Value = 1 };
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private OpenCvSharp.VideoCapture? cam;
    private Bitmap? frame, art, back;
    private DateTime next;
    private bool busy;
    private int range = 7;
    private string message = "";
    private List<Reading> all = Smart.Load();
    private readonly Dictionary<string, Bitmap?> thumbs = new();
    public bool Running => cam != null;

    static readonly RectangleF CamPill = new(20, 128, 456, 74), TimePill = new(504, 119, 405, 86), Video = new(22, 218, 722, 393),
        Trend = new(762, 220, 621, 397), Hist = new(21, 627, 540, 280), Status = new(576, 627, 807, 306), Live = new(1076, 34, 264, 50),
        Pause = new(818, 131, 66, 62), Range = new(1196, 238, 166, 46), ViewAll = new(408, 638, 134, 40), Shot = new(1232, 640, 136, 40),
        BigShot = new(925, 134, 220, 58), Clear = new(1160, 134, 210, 58);
    private const int MinPoints = 4; // graph itni images ke baad banega
    static readonly Color Ink = Color.FromArgb(10, 32, 18), Green = Color.FromArgb(24, 160, 40), Orange = Color.FromArgb(232, 112, 20), Red = Color.FromArgb(205, 45, 45);

    public LivePage(AppSettings s)
    {
        settings = s;
        SetStyle(ControlStyles.Opaque | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        try { art = new Bitmap(Path.Combine(AppContext.BaseDirectory, "live_bg.jpg")); } catch { }
        Controls.Add(name); Controls.Add(minutes);
        name.TextChanged += (_, _) => Invalidate();
        timer.Tick += async (_, _) => await Tick();
    }

    private float Sx => Width / 1400f;
    private float Sy => Height / 941f;

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width < 50 || Height < 50) return;
        name.Font = minutes.Font = new Font("Segoe UI", Math.Max(9f, 20 * Sy), GraphicsUnit.Pixel);
        name.SetBounds((int)(300 * Sx), (int)(147 * Sy), (int)(160 * Sx), (int)(36 * Sy));
        minutes.SetBounds((int)(737 * Sx), (int)(146 * Sy), (int)(72 * Sx), (int)(36 * Sy));
        back?.Dispose(); back = new Bitmap(Width, Height);
        using var g = Graphics.FromImage(back);
        g.Clear(Color.FromArgb(30, 110, 40));
        if (art != null) g.DrawImage(art, 0, 0, Width, Height);
        Invalidate();
    }

    private void Toggle()
    {
        if (cam != null) { Stop(); return; }
        cam = new OpenCvSharp.VideoCapture(settings.CameraIndex, OpenCvSharp.VideoCaptureAPIs.DSHOW);
        if (!cam.IsOpened()) { Stop(); message = "Camera not found."; }
        else { next = DateTime.Now.AddMinutes((double)minutes.Value); message = ""; timer.Start(); }
        Invalidate();
    }

    private void Stop() { timer.Stop(); cam?.Dispose(); cam = null; Invalidate(); }

    private async Task Tick()
    {
        using var m = new OpenCvSharp.Mat();
        if (cam == null || !cam.Read(m) || m.Empty()) return;
        if (settings.FlipCamera) OpenCvSharp.Cv2.Flip(m, m, OpenCvSharp.FlipMode.Y);
        frame?.Dispose(); frame = OpenCvSharp.Extensions.BitmapConverter.ToBitmap(m);
        if (Visible) { Invalidate(Px(Video)); Invalidate(Px(TimePill)); }
        if (DateTime.Now >= next) { next = DateTime.Now.AddMinutes((double)minutes.Value); await Capture(); }
    }

    private Rectangle Px(RectangleF r) => Rectangle.Ceiling(new RectangleF(r.X * Sx, r.Y * Sy, r.Width * Sx, r.Height * Sy));

    private async Task Capture()
    {
        if (busy) return;
        if (frame == null) { message = "Press the play button first."; Invalidate(); return; }
        busy = true; message = ""; Invalidate();
        try
        {
            var dir = Path.Combine(AppSettings.Folder, "monitor"); Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
            var plant = name.Text.Trim();
            frame.Save(file, System.Drawing.Imaging.ImageFormat.Jpeg);
            var r = await Analyse(Convert.ToBase64String(File.ReadAllBytes(file)));
            r.Time = DateTime.Now; r.Image = file; if (plant.Length > 0) r.Plant = plant;
            all = Smart.Load(); all.Add(r);
            File.WriteAllText(Smart.LogFile, JsonSerializer.Serialize(all));
            if (Level(r) < 2) Speak(r.Status == "Diseased" ? "Possible disease detected" : "Possible issue, please check your plant");
        }
        catch (Exception ex) { message = "Error: " + ex.Message; }
        finally { busy = false; Invalidate(); }
    }

    private void ClearData()
    {
        if (busy) { message = "Wait: analysis is running."; Invalidate(); return; }
        if (MessageBox.Show("Delete all Live Monitoring photos, history and graph?", "Clear Data", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        if (busy) return; // auto capture may have started while the box was open
        try
        {
            if (File.Exists(Smart.LogFile)) File.Delete(Smart.LogFile);
            var dir = Path.Combine(AppSettings.Folder, "monitor");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            all = new();
            foreach (var t in thumbs.Values) t?.Dispose();
            thumbs.Clear();
            next = DateTime.Now.AddMinutes((double)minutes.Value);
            message = "Data cleared.";
        }
        catch (Exception ex) { message = "Error: " + ex.Message; }
        Invalidate();
    }

    // Bad or empty replies get one more try before an error is shown.
    private async Task<Reading> Analyse(string image)
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString };
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                var text = await Smart.Ask(settings.ApiUrl, new { imageBase64 = image });
                int a = text.IndexOf('{'), b = text.LastIndexOf('}');
                if (a < 0 || b <= a) throw new Exception("AI reply unreadable. Try again.");
                var r = JsonSerializer.Deserialize<Reading>(text[a..(b + 1)], options);
                if (r == null || string.IsNullOrEmpty(r.Status)) throw new Exception("AI reply incomplete. Try again.");
                return r;
            }
            catch (JsonException) when (attempt >= 2) { throw new Exception("AI reply unreadable. Try again."); }
            catch (Exception) when (attempt < 2) { await Task.Delay(2000); }
        }
    }

    private static void Speak(string text)
    {
        try
        {
            var type = Type.GetTypeFromProgID("SAPI.SpVoice")!;
            type.InvokeMember("Speak", System.Reflection.BindingFlags.InvokeMethod, null, Activator.CreateInstance(type), new object[] { text, 1 });
        }
        catch { System.Media.SystemSounds.Exclamation.Play(); }
    }

    // 0 = disease, 1 = possible issue, 2 = healthy
    private static int Level(Reading r) => r.Status == "Diseased" ? 0 : r.Status == "Healthy" ? 2 : 1;
    private static Color Tint(Reading r) => Level(r) == 2 ? Green : Level(r) == 1 ? Orange : Red;
    private static string Word(Reading r) => Level(r) == 2 ? "Healthy" : Level(r) == 1 ? "Possible Issue" : "Disease";
    private List<Reading> Mine() => name.Text.Trim().Length == 0 ? all : all.Where(r => r.Plant.Equals(name.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var p = new PointF(e.X / Sx, e.Y / Sy);
        if (Pause.Contains(p)) Toggle();
        else if (Shot.Contains(p) || BigShot.Contains(p)) _ = Capture();
        else if (Clear.Contains(p)) ClearData();
        else if (Range.Contains(p)) { range = range == 7 ? 30 : range == 30 ? 0 : 7; Invalidate(); }
        else if (ViewAll.Contains(p)) MessageBox.Show(string.Join("\n", Mine().AsEnumerable().Reverse().Take(30).Select(r => $"{r.Time:dd MMM hh:mm tt}  {r.Plant}  {Word(r)}  {r.Disease}")), "Live History");
        else if (Status.Contains(p) && Mine().LastOrDefault() is { } info) MessageBox.Show($"{info.Plant}\nStatus: {Word(info)}\nHealth (AI estimate): {info.Health}%\nLeaves (estimate): {info.Leaves}\nIssue: {info.Disease}\n\n{info.Advice}\n\nFallen leaves: {(info.Fallen ? "Yes" : "No")}\nTime: {info.Time:dd-MM-yyyy hh:mm tt}", "Plant information");
    }

    private static GraphicsPath Round(RectangleF r, float d)
    {
        var p = new GraphicsPath(); d *= 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        return p;
    }

    private static void Card(Graphics g, RectangleF r, float radius)
    {
        using var p = Round(r, radius);
        using var b = new LinearGradientBrush(r, Color.FromArgb(248, 253, 246), Color.FromArgb(200, 238, 190), 45f);
        using var glow = new Pen(Color.FromArgb(90, 120, 255, 80), 9);
        using var edge = new Pen(Color.FromArgb(90, 210, 60), 2);
        g.DrawPath(glow, p); g.FillPath(b, p); g.DrawPath(edge, p);
    }

    private static void Say(Graphics g, string s, float size, Color c, float x, float y, float w = 600, float h = 0, bool bold = false)
    {
        using var f = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var b = new SolidBrush(c);
        using var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(s, f, b, new RectangleF(x, y, w, h > 0 ? h : size * 1.4f), fmt);
    }

    private static void Dot(Graphics g, Color c, float x, float y, float d) { using var b = new SolidBrush(c); g.FillEllipse(b, x, y, d, d); }

    protected override void OnPaintBackground(PaintEventArgs e) { }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (back != null) g.DrawImageUnscaled(back, 0, 0);
        g.ScaleTransform(Sx, Sy);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        Card(g, Live, 25); Dot(g, Green, 1096, 48, 22);
        Say(g, "Connected • " + (Running ? "Live Mode" : "Standby"), 21, Ink, 1126, 45, 214, 0, true);

        Card(g, CamPill, 36);
        using (var icon = new Font("Segoe MDL2 Assets", 30, GraphicsUnit.Pixel)) using (var ib = new SolidBrush(Ink)) g.DrawString("\uE722", icon, ib, 48, 150);
        Say(g, "Status:", 20, Ink, 108, 151, 80, 0, true);
        Say(g, busy ? "Analysing" : Running ? "Live" : "Ready", 20, Green, 184, 151, 112, 0, true);

        Card(g, TimePill, 42);
        var left = Running ? next - DateTime.Now : TimeSpan.Zero;
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        Say(g, "⏱", 44, Ink, 524, 132, 70, 64);
        Say(g, "Next Capture:", 19, Ink, 598, 129, 140, 0, true);
        Say(g, left.ToString(@"hh\:mm\:ss"), 31, Ink, 596, 154, 142, 0, true);
        Say(g, "min", 15, Ink, 756, 180, 50);
        Dot(g, Green, Pause.X + 2, Pause.Y, 62);
        if (Running) { g.FillRectangle(Brushes.White, 839, 147, 9, 30); g.FillRectangle(Brushes.White, 855, 147, 9, 30); }
        else g.FillPolygon(Brushes.White, new[] { new PointF(842, 145), new PointF(842, 179), new PointF(870, 162) });

        using (var pill = Round(BigShot, 29)) using (var gb = new SolidBrush(Green)) g.FillPath(gb, pill);
        Say(g, busy ? "Analysing..." : "Capture", 24, Color.White, 980, 147, 160, 0, true);
        using (var pill = Round(Clear, 29)) using (var rb = new SolidBrush(Red)) g.FillPath(rb, pill);
        Say(g, "Clear Data", 24, Color.White, 1200, 147, 165, 0, true);

        using (var vp = Round(Video, 26))
        {
            var state = g.Save(); g.SetClip(vp);
            g.FillRectangle(Brushes.Black, Video);
            if (frame != null)
            {
                float k = Math.Max(Video.Width / frame.Width, Video.Height / frame.Height);
                g.DrawImage(frame, Video.X + (Video.Width - frame.Width * k) / 2, Video.Y + (Video.Height - frame.Height * k) / 2, frame.Width * k, frame.Height * k);
            }
            else Say(g, "Press ▶ to start the camera", 24, Color.White, 240, 400, 400);
            g.Restore(state);
            using var edge = new Pen(Color.FromArgb(120, 230, 90), 3); g.DrawPath(edge, vp);
        }
        if (Running) { using var tag = Round(new RectangleF(32, 228, 112, 42), 18); using var dark = new SolidBrush(Color.FromArgb(190, 10, 20, 10)); g.FillPath(dark, tag); Dot(g, Color.Red, 44, 238, 22); Say(g, "LIVE", 24, Color.White, 72, 233, 80, 0, true); }

        var mine = Mine();
        Card(g, Trend, 30);
        Say(g, "Health Trend", 30, Ink, 786, 240, 380, 44, true);
        Card(g, Range, 22); Say(g, (range == 0 ? "All Time" : $"Last {range} Days") + "  ⌄", 19, Ink, 1210, 247, 152, 0, true);
        using (var grid = new Pen(Color.FromArgb(70, 40, 140, 40), 1.5f))
            for (int i = 0; i <= 4; i++)
            {
                float y = 567 - i * 65;
                g.DrawLine(grid, 844, y, 1362, y);
                if (i > 0) Say(g, i * 25 + "%", 18, Ink, 780, y - 12, 62, 0, true);
            }
        // Trend score: healthy goes up, possible issue a little down, disease well down.
        int score = 50;
        var points = new List<(int Value, Reading R)>();
        foreach (var r in mine) { score = Math.Clamp(score + (Level(r) == 2 ? 10 : Level(r) == 1 ? -7 : -20), 10, 100); points.Add((score, r)); }
        var shown = points.Where(x => range == 0 || x.R.Time > DateTime.Now.AddDays(-range)).TakeLast(7).ToList();
        if (shown.Count < MinPoints)
            Say(g, $"Graph {MinPoints} images ke baad banega ({shown.Count}/{MinPoints})", 20, Ink, 880, 420, 470, 0, true);
        else
        {
            var line = shown.Select((x, i) => new PointF(850 + i * 506f / Math.Max(1, shown.Count - 1), 567 - x.Value * 2.6f)).ToArray();
            if (line.Length > 1)
            {
                var area = line.Append(new PointF(line[^1].X, 567)).Append(new PointF(line[0].X, 567)).ToArray();
                using var fill = new LinearGradientBrush(new RectangleF(844, 300, 520, 268), Color.FromArgb(150, 40, 210, 40), Color.FromArgb(20, 40, 210, 40), 90f);
                using var pen = new Pen(Green, 5);
                g.FillPolygon(fill, area); g.DrawLines(pen, line);
            }
            for (int i = 0; i < line.Length; i++)
            {
                Dot(g, Tint(shown[i].R), line[i].X - 10, line[i].Y - 10, 20); Dot(g, Color.White, line[i].X - 5, line[i].Y - 5, 10);
                Say(g, shown[i].R.Time.ToString(range == 7 ? "ddd HH:mm" : "dd MMM"), 14, Ink, line[i].X - 36, 578, 86);
            }
        }

        Card(g, Hist, 26);
        Say(g, "Live History", 28, Ink, 44, 638, 360, 40, true);
        using (var pill = Round(ViewAll, 19)) using (var gb = new SolidBrush(Green)) g.FillPath(gb, pill);
        Say(g, "View All  →", 19, Color.White, 426, 645, 120, 0, true);
        float[] col = { 42, 72, 188, 380 };
        string[] headers = { "#", "Photo", "Time", "Status" };
        for (int i = 0; i < 4; i++) Say(g, headers[i], 18, Ink, col[i], 686, 130, 0, true);
        var rows = mine.AsEnumerable().Reverse().Take(3).ToList();
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i]; float y = 720 + i * 57;
            if (!thumbs.TryGetValue(r.Image, out var t))
            {
                try { using var ms = new MemoryStream(File.ReadAllBytes(r.Image)); using var img = Image.FromStream(ms); t = new Bitmap(img, 100, 54); } catch { t = null; }
                thumbs[r.Image] = t;
            }
            Say(g, (i + 1).ToString(), 19, Ink, col[0], y + 12, 40, 0, true);
            if (t != null) g.DrawImage(t, col[1], y + 2, 100, 50);
            Say(g, r.Time.ToString("dd MMM hh:mm tt"), 18, Ink, col[2], y + 13, 180, 0, true);
            Dot(g, Tint(r), col[3], y + 15, 22);
            Say(g, Word(r), 18, Tint(r), col[3] + 28, y + 13, 124, 0, true);
        }

        Card(g, Status, 30);
        Dot(g, Running ? Green : Color.Gray, 602, 648, 24);
        Say(g, "Live Status", 28, Ink, 636, 638, 300, 40, true);
        using (var sp = Round(Shot, 19)) using (var gb = new SolidBrush(Green)) g.FillPath(gb, sp);
        Say(g, "Capture Now", 17, Color.White, 1250, 649, 120, 0, true);

        var last = mine.LastOrDefault();
        bool alert = last != null && (last.Fallen || Level(last) < 2);
        var top = message.Length > 0 ? message : busy ? "Analysing plant..."
            : last?.Fallen == true ? "ALERT: Fallen leaves seen."
            : alert ? "ALERT: Please check your plant."
            : Running ? "Monitoring in Progress..." : "Monitoring Paused";
        Say(g, top, 19, message.Length == 0 && !busy && alert ? Red : Ink, 598, 684, 768, 0, true);
        if (last != null)
        {
            Say(g, "Plant: " + last.Plant, 18, Ink, 598, 712, 768);
            Say(g, "Status: " + Word(last), 18, Tint(last), 598, 736, 768, 0, true);
            Say(g, $"Health (AI estimate): {last.Health}%", 18, Ink, 598, 760, 768);
            Say(g, $"Leaves (estimate): {last.Leaves}", 18, Ink, 598, 784, 768);
            Say(g, "Issue: " + last.Disease, 18, Ink, 598, 808, 768);
            Say(g, "Advice: " + last.Advice, 18, Ink, 598, 832, 768, 52);
            Say(g, $"Time: {last.Time:dd-MM-yyyy hh:mm tt}", 18, Ink, 598, 888, 768);
        }
        g.FillRectangle(Brushes.DarkSeaGreen, 598, 916, 762, 7);
        if (Running) { var span = (double)minutes.Value * 60; g.FillRectangle(Brushes.Green, 598, 916, (float)(762 * Math.Clamp(1 - left.TotalSeconds / span, 0, 1)), 7); }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { Stop(); timer.Dispose(); frame?.Dispose(); art?.Dispose(); back?.Dispose(); foreach (var t in thumbs.Values) t?.Dispose(); }
        base.Dispose(disposing);
    }
}

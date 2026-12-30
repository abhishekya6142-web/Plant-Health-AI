using System.Drawing.Drawing2D;
using System.Media;

namespace AquaRise.Windows;

// Full-window intro video. When it ends (or is skipped) a square opens from the centre and shows the app.
internal sealed class IntroOverlay : Control
{
    private readonly string video, audio;
    private readonly GlowButton skip = new() { Text = "Skip  \u25B6", Width = Theme.S(130), Height = Theme.S(44) };
    private readonly System.Windows.Forms.Timer reveal = new() { Interval = 15 };
    private readonly System.Diagnostics.Stopwatch revealClock = new();
    private Bitmap? frame;
    private SoundPlayer? sound;
    private volatile bool stop;
    private bool revealing;
    private int pending;
    private float side;

    public static IntroOverlay? Create(int choice)
    {
        if (choice != 0 && choice != 1) return null;   // 2 = off
        var name = choice == 1 ? "intro2" : "intro";
        var v = Path.Combine(AppContext.BaseDirectory, name + ".mp4");
        return File.Exists(v) ? new IntroOverlay(v, Path.Combine(AppContext.BaseDirectory, name + ".wav")) : null;
    }

    private IntroOverlay(string video, string audio)
    {
        this.video = video; this.audio = audio;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        BackColor = Color.Black;
        Controls.Add(skip);
        skip.Click += (_, _) => Skip();
        reveal.Tick += (_, _) => Step();
    }

    public void Start()
    {
        try { if (File.Exists(audio)) { sound = new SoundPlayer(audio); sound.Load(); sound.Play(); } } catch { }
        new Thread(PlayLoop) { IsBackground = true }.Start();
    }

    private void PlayLoop()
    {
        try
        {
            using var cap = new OpenCvSharp.VideoCapture(video);
            using var mat = new OpenCvSharp.Mat();
            double fps = cap.Fps > 1 ? cap.Fps : 30;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long index = 0;
            while (!stop && cap.IsOpened() && cap.Read(mat) && !mat.Empty())
            {
                double wait = index++ * 1000.0 / fps - clock.Elapsed.TotalMilliseconds;
                if (wait < -60) continue;                 // late: drop frame to stay in sync
                if (wait > 1) Thread.Sleep((int)wait);
                if (stop || Interlocked.Exchange(ref pending, 1) == 1) continue;
                var bmp = OpenCvSharp.Extensions.BitmapConverter.ToBitmap(mat);
                BeginInvoke(() =>
                {
                    if (stop) bmp.Dispose();
                    else { frame?.Dispose(); frame = bmp; Invalidate(); }
                    Interlocked.Exchange(ref pending, 0);
                });
            }
        }
        catch { }
        try { if (!stop && IsHandleCreated) BeginInvoke(BeginReveal); } catch { }
    }

    public void Skip() { sound?.Stop(); BeginReveal(); }

    private void BeginReveal()
    {
        if (revealing || IsDisposed) return;
        revealing = true; stop = true;
        skip.Visible = false;
        revealClock.Restart();
        reveal.Start();
    }

    private void Step()
    {
        float t = Math.Min(1f, revealClock.ElapsedMilliseconds / 1100f);
        float e = t * t * (3 - 2 * t);
        side = Theme.S(24) + e * (Math.Max(Width, Height) * 1.04f);
        if (t >= 1f) { reveal.Stop(); Parent?.Controls.Remove(this); Dispose(); return; }
        using var hole = Square(side, (1 - e) * side * .22f);
        var region = new Region(ClientRectangle);
        region.Exclude(hole);
        var old = Region; Region = region; old?.Dispose();
        Invalidate();
    }

    private GraphicsPath Square(float s, float radius) =>
        Theme.Round(new RectangleF((Width - s) / 2f, (Height - s) / 2f, s, s), Math.Max(1f, radius));

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        skip.Location = new System.Drawing.Point(Width - skip.Width - Theme.S(28), Height - skip.Height - Theme.S(28));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.Black);
        if (frame != null)
        {
            float k = Math.Min((float)Width / frame.Width, (float)Height / frame.Height);
            float w = frame.Width * k, h = frame.Height * k;
            g.DrawImage(frame, (Width - w) / 2f, (Height - h) / 2f, w, h);
        }
        if (!revealing || side <= 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float radius = Math.Max(1f, (1 - Math.Min(1f, side / Math.Max(Width, Height))) * side * .22f);
        using var path = Square(side, radius);
        using var glow = new Pen(Color.FromArgb(90, Theme.Green), Theme.Sf(18));
        using var edge = new Pen(Theme.Green, Theme.Sf(6));
        g.DrawPath(glow, path); g.DrawPath(edge, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { stop = true; sound?.Stop(); sound?.Dispose(); reveal.Dispose(); frame?.Dispose(); frame = null; }
        base.Dispose(disposing);
    }
}

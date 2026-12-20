using System.Drawing;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using VideoCapture = OpenCvSharp.VideoCapture;
using VideoCaptureAPIs = OpenCvSharp.VideoCaptureAPIs;
using Mat = OpenCvSharp.Mat;
using Cv2 = OpenCvSharp.Cv2;
using OpenCvSharp.Extensions;

namespace AquaRise.Windows;

public sealed class MainForm : Form
{
    private const string ApiUrl = "https://aquarise-plant-api.vercel.app/api/analyze";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly PictureBox preview = new();
    private readonly Label status = new();
    private Label report = new();
    private Button analyseButton = new();
    private Button cameraButton = new();
    private Button captureButton = new();
    private readonly System.Windows.Forms.Timer cameraTimer = new() { Interval = 33 };
    private VideoCapture? camera;
    private Mat? currentFrame;
    private byte[]? selectedBytes;
    private string selectedMimeType = "image/jpeg";

    private static readonly Color Canvas = Color.FromArgb(5, 17, 22);
    private static readonly Color Card = Color.FromArgb(20, 48, 43);
    private static readonly Color CardLight = Color.FromArgb(27, 67, 52);
    private static readonly Color Green = Color.FromArgb(25, 224, 119);
    private static readonly Color Mint = Color.FromArgb(153, 255, 198);
    private static readonly Color Muted = Color.FromArgb(164, 190, 184);

    public MainForm()
    {
        Text = "AquaRise Plant Monitoring";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(1080, 700);
        Size = new Size(1440, 900);
        BackColor = Canvas;
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        DoubleBuffered = true;
        BuildInterface();
        cameraTimer.Tick += CameraTimer_Tick;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var bg = new System.Drawing.Drawing2D.LinearGradientBrush(ClientRectangle,
            Color.FromArgb(5, 24, 24), Color.FromArgb(13, 39, 30), 25f))
            g.FillRectangle(bg, ClientRectangle);

        // Soft, colourful botanical artwork painted into the desktop background.
        DrawBotanicalBranch(g, new PointF(Width - 115, Height + 20), -145f, 390f,
            new[] { Color.FromArgb(155, 218, 89), Color.FromArgb(74, 176, 112), Color.FromArgb(218, 170, 76), Color.FromArgb(117, 190, 170) });
        DrawBotanicalBranch(g, new PointF(Width - 25, Height * .62f), -125f, 270f,
            new[] { Color.FromArgb(91, 190, 126), Color.FromArgb(197, 151, 78), Color.FromArgb(151, 207, 101) });
        DrawBotanicalBranch(g, new PointF(18, Height - 5), -42f, 230f,
            new[] { Color.FromArgb(68, 160, 112), Color.FromArgb(187, 177, 82), Color.FromArgb(92, 188, 151) });
        using var haze = new SolidBrush(Color.FromArgb(18, 102, 171, 116));
        g.FillEllipse(haze, Width - 520, 80, 520, 420);
    }

    private static void DrawBotanicalBranch(Graphics g, PointF origin, float angle, float length, Color[] colours)
    {
        var radians = angle * Math.PI / 180.0;
        var end = new PointF(origin.X + (float)Math.Cos(radians) * length, origin.Y + (float)Math.Sin(radians) * length);
        using (var stem = new Pen(Color.FromArgb(125, 114, 170, 111), 3f))
            g.DrawBezier(stem, origin, new PointF(origin.X - 65, origin.Y - length * .28f),
                new PointF(end.X + 55, end.Y + length * .28f), end);
        for (int i = 0; i < 7; i++)
        {
            float t = (i + 1) / 8f;
            var x = origin.X + (end.X - origin.X) * t;
            var y = origin.Y + (end.Y - origin.Y) * t;
            var side = i % 2 == 0 ? -1f : 1f;
            var leafAngle = radians + side * 0.88f;
            var w = 42f + (i % 3) * 9f;
            var h = 18f + (i % 2) * 7f;
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.RotateTransform((float)(leafAngle * 180.0 / Math.PI));
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            path.AddBezier(-w / 2, 0, -w / 3, -h, w / 3, -h, w / 2, 0);
            path.AddBezier(w / 2, 0, w / 3, h, -w / 3, h, -w / 2, 0);
            using var brush = new SolidBrush(Color.FromArgb(90, colours[i % colours.Length]));
            g.FillPath(brush, path);
            using var vein = new Pen(Color.FromArgb(100, 225, 235, 175), 1f);
            g.DrawLine(vein, -w / 2, 0, w / 2, 0);
            g.Restore(state);
        }
    }

    private void BuildInterface()
    {
        var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Canvas, Padding = new Padding(30, 18, 30, 20) };
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        Controls.Add(main);

        var top = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
        top.Controls.Add(new Label { Text = "✦  Smart Care. Healthy Plants.", Dock = DockStyle.Left, Width = 560, ForeColor = Color.White, Font = new Font("Segoe UI", 14, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft });
        top.Controls.Add(new Label { Text = "●  ONLINE", Dock = DockStyle.Right, Width = 120, ForeColor = Green, Font = new Font("Segoe UI", 10, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
        main.Controls.Add(top, 0, 0);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Color.Transparent, Padding = new Padding(0, 10, 0, 10) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 68));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32));
        main.Controls.Add(content, 0, 1);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Color.Transparent, Padding = new Padding(0, 0, 18, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 58));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 66));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        content.Controls.Add(left, 0, 0);

        var hero = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Padding = new Padding(8, 0, 0, 0) };
        hero.Controls.Add(new Label { Text = "AquaRise", Dock = DockStyle.Top, Height = 68, ForeColor = Color.White, Font = new Font("Segoe UI", 39, FontStyle.Bold) });
        hero.Controls.Add(new Label { Text = "Plant Monitoring", Dock = DockStyle.Top, Height = 40, ForeColor = Mint, Font = new Font("Segoe UI", 23, FontStyle.Bold) });
        hero.Controls.Add(new Label { Text = "Capture  •  Analyse  •  Nurture     |     AI-powered plant health insights", Dock = DockStyle.Top, Height = 30, ForeColor = Muted, Font = new Font("Segoe UI", 10) });
        left.Controls.Add(hero, 0, 0);

        var previewCard = MakeCard(); previewCard.Padding = new Padding(16);
        preview.Dock = DockStyle.Fill; preview.BackColor = Color.FromArgb(7, 24, 25); preview.SizeMode = PictureBoxSizeMode.Zoom;
        previewCard.Controls.Add(preview);
        previewCard.Controls.Add(new Label { Text = "PLANT PHOTO PREVIEW", Dock = DockStyle.Top, Height = 30, ForeColor = Mint, Font = new Font("Segoe UI", 9, FontStyle.Bold) });
        left.Controls.Add(previewCard, 0, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(0, 10, 0, 0), BackColor = Color.Transparent };
        var choose = MakeButton("▧  Choose Photo", false); choose.Click += ChoosePhoto;
        cameraButton = MakeButton("◉  Open Camera", false); cameraButton.Click += (_, _) => ToggleCamera();
        captureButton = MakeButton("Capture", false); captureButton.Enabled = false; captureButton.Click += (_, _) => CapturePhoto();
        analyseButton = MakeButton("✦  Analyse Plant", true); analyseButton.Click += async (_, _) => await AnalyseAsync();
        actions.Controls.AddRange(new Control[] { choose, cameraButton, captureButton, analyseButton });
        left.Controls.Add(actions, 0, 2);

        var reportCard = MakeCard(); reportCard.Padding = new Padding(18);
        report = new Label { Text = "Your plant health report will appear here after analysis.", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(235, 245, 235), Font = new Font("Segoe UI", 10), AutoEllipsis = true };
        reportCard.Controls.Add(report);
        left.Controls.Add(reportCard, 0, 3);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = Color.Transparent, Padding = new Padding(0, 0, 0, 0) };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        content.Controls.Add(right, 1, 0);

        var health = MakeCard(); health.Padding = new Padding(20);
        health.Controls.Add(new Label { Text = "🛡  PLANT HEALTH STATUS", Dock = DockStyle.Top, Height = 40, ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold) });
        health.Controls.Add(new Label { Text = "🌱", Dock = DockStyle.Fill, ForeColor = Green, Font = new Font("Segoe UI", 58), TextAlign = ContentAlignment.MiddleCenter });
        health.Controls.Add(new Label { Text = "Awaiting analysis", Dock = DockStyle.Bottom, Height = 38, ForeColor = Mint, Font = new Font("Segoe UI", 13, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
        right.Controls.Add(health, 0, 0);

        var tips = MakeCard(); tips.Padding = new Padding(20); tips.Margin = new Padding(5, 12, 5, 5);
        tips.Controls.Add(new Label { Text = "☼  QUICK TIPS", Dock = DockStyle.Top, Height = 40, ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold) });
        tips.Controls.Add(new Label { Text = "• Keep plants in suitable light.\n\n• Water according to the plant's needs.\n\n• Check leaves regularly.", Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font("Segoe UI", 10) });
        right.Controls.Add(tips, 0, 1);

        main.Controls.Add(new Label { Text = "🌿  AquaRise Plant Monitoring                                      Healthy Plants  •  A Healthier Planet", Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font("Segoe UI", 9), TextAlign = ContentAlignment.MiddleLeft }, 0, 2);
    }

    private static Panel MakeCard()
    {
        return new RoundedCardPanel { Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = new Padding(5), Padding = new Padding(12), FillColor = Card, CornerRadius = 28 };
    }

    private sealed class RoundedCardPanel : Panel
    {
        public Color FillColor { get; set; } = Card;
        public int CornerRadius { get; set; } = 24;
        public RoundedCardPanel() { DoubleBuffered = true; }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
            using var brush = new SolidBrush(FillColor);
            e.Graphics.FillPath(brush, path);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var path = RoundedPath(new Rectangle(0, 0, Width - 1, Height - 1), CornerRadius);
            using var pen = new Pen(Color.FromArgb(75, 118, 91), 1.2f);
            e.Graphics.DrawPath(pen, path);
        }
        private static System.Drawing.Drawing2D.GraphicsPath RoundedPath(Rectangle r, int radius)
        {
            var d = radius * 2;
            var p = new System.Drawing.Drawing2D.GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
    }

    private static Button MakeButton(string text, bool primary)
    {
        var b = new Button { Text = text, AutoSize = true, Height = 43, Padding = new Padding(14, 0, 14, 0), FlatStyle = FlatStyle.Flat, BackColor = primary ? Color.FromArgb(15, 174, 91) : CardLight, ForeColor = Color.White, Font = new Font("Segoe UI", 9, FontStyle.Bold), Cursor = Cursors.Hand, Margin = new Padding(0, 0, 10, 0) };
        b.FlatAppearance.BorderColor = primary ? Green : Color.FromArgb(53, 94, 91);
        return b;
    }

    private void ChoosePhoto(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog { Title = "Choose a plant photo", Filter = "Plant images|*.jpg;*.jpeg;*.png;*.webp", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var bytes = File.ReadAllBytes(dialog.FileName);
            using var memory = new MemoryStream(bytes); using var image = Image.FromStream(memory);
            SetPreview(new Bitmap(image)); selectedBytes = bytes;
            selectedMimeType = Path.GetExtension(dialog.FileName).ToLowerInvariant() switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            status.Text = "Photo selected"; report.Text = "Photo selected. Choose Analyse Plant to start.";
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not open this image. Please choose a JPG, PNG or WEBP photo.\n\n" + ex.Message, "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void ToggleCamera()
    {
        if (camera is not null) { StopCamera(); return; }
        try
        {
            camera = new VideoCapture(0, VideoCaptureAPIs.DSHOW);
            if (!camera.IsOpened()) throw new InvalidOperationException("No camera was found. Check Windows camera privacy settings and try again.");
            currentFrame = new Mat(); cameraButton.Text = "Close Camera"; captureButton.Enabled = true; status.Text = "Laptop camera is on"; cameraTimer.Start();
        }
        catch (Exception ex) { StopCamera(); MessageBox.Show(this, ex.Message, "Camera unavailable", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    private void CameraTimer_Tick(object? sender, EventArgs e)
    {
        if (camera is null || currentFrame is null) return;
        try { if (camera.Read(currentFrame) && !currentFrame.Empty()) SetPreview(BitmapConverter.ToBitmap(currentFrame)); }
        catch { StopCamera(); status.Text = "Camera stopped"; }
    }

    private void CapturePhoto()
    {
        if (camera is null || currentFrame is null || currentFrame.Empty()) { MessageBox.Show(this, "The camera has not provided an image yet. Please wait and try again.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (!Cv2.ImEncode(".jpg", currentFrame, out var bytes)) { MessageBox.Show(this, "Could not capture the camera image. Please try again.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        selectedBytes = bytes; selectedMimeType = "image/jpeg";
        report.Text = "Camera photo captured. Choose Analyse Plant to start."; status.Text = "Photo captured"; StopCamera();
    }

    private void StopCamera()
    {
        cameraTimer.Stop(); camera?.Release(); camera?.Dispose(); camera = null; currentFrame?.Dispose(); currentFrame = null;
        cameraButton.Text = "◉  Open Camera"; captureButton.Enabled = false;
    }

    private void SetPreview(Bitmap bitmap) { var old = preview.Image; preview.Image = bitmap; old?.Dispose(); }

    private async Task AnalyseAsync()
    {
        if (selectedBytes is null || selectedBytes.Length == 0) { MessageBox.Show(this, "Please take a camera photo or choose a plant photo first.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
        if (selectedBytes.Length > 5_000_000) { MessageBox.Show(this, "Photo is too large. Please choose an image under 5 MB.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
        analyseButton.Enabled = false; status.Text = "Analysing..."; report.Text = "Please wait while AquaRise analyses the plant photo...";
        try
        {
            var payload = new { imageBase64 = Convert.ToBase64String(selectedBytes), mimeType = selectedMimeType };
            using var response = await Client.PostAsJsonAsync(ApiUrl, payload); var body = await response.Content.ReadAsStringAsync(); using var json = JsonDocument.Parse(body);
            if (!response.IsSuccessStatusCode) { var message = json.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null; throw new InvalidOperationException(message ?? $"Analysis failed (HTTP {(int)response.StatusCode}). Please try again."); }
            var resultText = json.RootElement.TryGetProperty("text", out var result) ? result.GetString() : null;
            if (string.IsNullOrWhiteSpace(resultText)) throw new InvalidOperationException("The AI returned an empty result. Please try another photo.");
            report.Text = resultText;
            status.Text = "Analysis complete";
        }
        catch (TaskCanceledException) { report.Text = "The request timed out. Please check your internet connection and try again."; status.Text = "Timed out"; }
        catch (Exception ex) { report.Text = ex.Message; status.Text = "Could not analyse photo"; confidenceValue.Text = "—"; confidenceCaption.Text = "Analysis incomplete"; }
        finally { analyseButton.Enabled = true; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e) { StopCamera(); base.OnFormClosing(e); }
    protected override void Dispose(bool disposing) { if (disposing) { StopCamera(); cameraTimer.Dispose(); preview.Image?.Dispose(); } base.Dispose(disposing); }
}
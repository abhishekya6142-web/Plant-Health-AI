using System.Drawing;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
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
    private readonly Label report = new();
    private readonly Label confidenceValue = new();
    private readonly Label confidenceCaption = new();
    private readonly Button analyseButton = new();
    private readonly Button cameraButton = new();
    private readonly Button captureButton = new();
    private readonly System.Windows.Forms.Timer cameraTimer = new() { Interval = 33 };
    private VideoCapture? camera;
    private Mat? currentFrame;
    private byte[]? selectedBytes;
    private string selectedMimeType = "image/jpeg";

    private static readonly Color Canvas = Color.FromArgb(5, 17, 22);
    private static readonly Color Sidebar = Color.FromArgb(8, 25, 35);
    private static readonly Color Card = Color.FromArgb(15, 37, 45);
    private static readonly Color CardLight = Color.FromArgb(20, 48, 55);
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

    private void BuildInterface()
    {
        var shell = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Canvas, Margin = Padding.Empty };
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 218));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(shell);

        var sidebar = new Panel { Dock = DockStyle.Fill, BackColor = Sidebar, Padding = new Padding(18, 22, 14, 18) };
        shell.Controls.Add(sidebar, 0, 0);
        sidebar.Controls.Add(new Label { Text = "🌿\nAquaRise", Dock = DockStyle.Top, Height = 112, ForeColor = Color.White, Font = new Font("Segoe UI", 23, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
        sidebar.Controls.Add(new Label { Text = "PLANT MONITORING", Dock = DockStyle.Top, Height = 26, ForeColor = Mint, Font = new Font("Segoe UI", 8, FontStyle.Bold), TextAlign = ContentAlignment.TopCenter });
        var nav = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 310, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(0, 28, 0, 0), BackColor = Sidebar };
        sidebar.Controls.Add(nav);
        nav.Controls.Add(NavItem("⌂   Home", true));
        nav.Controls.Add(NavItem("◉   Camera", false));
        nav.Controls.Add(NavItem("▧   Gallery", false));
        nav.Controls.Add(NavItem("◷   Analysis History", false));
        sidebar.Controls.Add(new Label { Text = "GREENER TOMORROW\nTOGETHER  🌱", Dock = DockStyle.Bottom, Height = 78, ForeColor = Mint, Font = new Font("Segoe UI", 11, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });

        var main = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(28, 18, 28, 20), ColumnCount = 1, RowCount = 3, BackColor = Canvas };
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        main.RowStyles.Add(new RowStyle(SizeType.Percent, 85));
        main.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        shell.Controls.Add(main, 1, 0);

        var top = new Panel { Dock = DockStyle.Fill };
        top.Controls.Add(new Label { Text = "✦  Smart Care. Healthy Plants.", Dock = DockStyle.Left, Width = 500, ForeColor = Color.White, Font = new Font("Segoe UI", 12, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft });
        top.Controls.Add(new Label { Text = "●  ONLINE", Dock = DockStyle.Right, Width = 120, ForeColor = Green, Font = new Font("Segoe UI", 10, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
        main.Controls.Add(top, 0, 0);

        var content = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = Canvas, Padding = new Padding(0, 12, 0, 14) };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 72));
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 28));
        main.Controls.Add(content, 0, 1);

        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, BackColor = Canvas, Padding = new Padding(0, 0, 16, 0) };
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 145));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        left.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        content.Controls.Add(left, 0, 0);

        var hero = new Panel { Dock = DockStyle.Fill, BackColor = Canvas, Padding = new Padding(8, 0, 0, 0) };
        hero.Controls.Add(new Label { Text = "AquaRise", Dock = DockStyle.Top, Height = 68, ForeColor = Color.White, Font = new Font("Segoe UI", 39, FontStyle.Bold) });
        hero.Controls.Add(new Label { Text = "Plant Monitoring", Dock = DockStyle.Top, Height = 40, ForeColor = Mint, Font = new Font("Segoe UI", 23, FontStyle.Bold) });
        hero.Controls.Add(new Label { Text = "Capture  •  Analyse  •  Nurture     |     AI-powered plant health insights", Dock = DockStyle.Top, Height = 30, ForeColor = Muted, Font = new Font("Segoe UI", 10) });
        left.Controls.Add(hero, 0, 0);

        var previewCard = MakeCard();
        previewCard.Padding = new Padding(16);
        preview.Dock = DockStyle.Fill; preview.BackColor = Color.FromArgb(7, 24, 30); preview.SizeMode = PictureBoxSizeMode.Zoom;
        previewCard.Controls.Add(preview);
        previewCard.Controls.Add(new Label { Text = "PLANT PHOTO PREVIEW", Dock = DockStyle.Top, Height = 30, ForeColor = Mint, Font = new Font("Segoe UI", 9, FontStyle.Bold) });
        left.Controls.Add(previewCard, 0, 1);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Padding = new Padding(0, 10, 0, 0) };
        var choose = MakeButton("▧  Choose Photo", false); choose.Click += ChoosePhoto;
        cameraButton = MakeButton("◉  Open Camera", false); cameraButton.Click += (_, _) => ToggleCamera();
        captureButton = MakeButton("Capture", false); captureButton.Enabled = false; captureButton.Click += (_, _) => CapturePhoto();
        analyseButton = MakeButton("✦  Analyse Plant", true); analyseButton.Click += async (_, _) => await AnalyseAsync();
        actions.Controls.AddRange(new Control[] { choose, cameraButton, captureButton, analyseButton });
        left.Controls.Add(actions, 0, 2);

        var reportCard = MakeCard(); reportCard.Padding = new Padding(18);
        report = new Label { Text = "Your plant health report will appear here after analysis.", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(225, 239, 231), Font = new Font("Segoe UI", 10), AutoEllipsis = true };
        reportCard.Controls.Add(report);
        left.Controls.Add(reportCard, 0, 3);

        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = Canvas };
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 27));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        content.Controls.Add(right, 1, 0);

        var health = MakeCard(); health.Padding = new Padding(18);
        health.Controls.Add(new Label { Text = "🛡  PLANT HEALTH STATUS", Dock = DockStyle.Top, Height = 36, ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold) });
        health.Controls.Add(new Label { Text = "🌱", Dock = DockStyle.Fill, ForeColor = Green, Font = new Font("Segoe UI", 52), TextAlign = ContentAlignment.MiddleCenter });
        health.Controls.Add(new Label { Text = "Awaiting analysis", Dock = DockStyle.Bottom, Height = 34, ForeColor = Mint, Font = new Font("Segoe UI", 13, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter });
        right.Controls.Add(health, 0, 0);

        var confidence = MakeCard(); confidence.Padding = new Padding(18);
        confidence.Controls.Add(new Label { Text = "✦  AI CONFIDENCE SCORE", Dock = DockStyle.Top, Height = 34, ForeColor = Color.White, Font = new Font("Segoe UI", 10, FontStyle.Bold) });
        confidenceValue = new Label { Text = "—", Dock = DockStyle.Top, Height = 58, ForeColor = Green, Font = new Font("Segoe UI", 32, FontStyle.Bold), TextAlign = ContentAlignment.MiddleCenter };
        confidenceCaption = new Label { Text = "Shown when supplied by AI", Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font("Segoe UI", 9), TextAlign = ContentAlignment.MiddleCenter };
        confidence.Controls.Add(confidenceCaption); confidence.Controls.Add(confidenceValue);
        right.Controls.Add(confidence, 0, 1);

        var tips = MakeCard(); tips.Padding = new Padding(18);
        tips.Controls.Add(new Label { Text = "☼  QUICK TIPS", Dock = DockStyle.Top, Height = 34, ForeColor = Color.White, Font = new Font("Segoe UI", 11, FontStyle.Bold) });
        tips.Controls.Add(new Label { Text = "• Keep plants in suitable light.\n\n• Water according to the plant's needs.\n\n• Check leaves regularly.", Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font("Segoe UI", 10) });
        right.Controls.Add(tips, 0, 2);

        main.Controls.Add(new Label { Text = "🌿  AquaRise Plant Monitoring                                      Healthy Plants  •  A Healthier Planet", Dock = DockStyle.Fill, ForeColor = Muted, Font = new Font("Segoe UI", 9), TextAlign = ContentAlignment.MiddleLeft }, 0, 2);
    }

    private static Panel MakeCard()
    {
        var p = new Panel { Dock = DockStyle.Fill, BackColor = Card, Margin = new Padding(5), Padding = new Padding(12) };
        p.Paint += (_, e) => { using var pen = new Pen(Color.FromArgb(45, 93, 88), 1); e.Graphics.DrawRectangle(pen, 0, 0, p.Width - 1, p.Height - 1); };
        return p;
    }

    private static Button NavItem(string text, bool active) => new()
    {
        Text = text, Width = 178, Height = 48, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0),
        FlatStyle = FlatStyle.Flat, BackColor = active ? Color.FromArgb(13, 78, 60) : Sidebar,
        ForeColor = active ? Green : Color.FromArgb(220, 232, 227), Font = new Font("Segoe UI", 10, active ? FontStyle.Bold : FontStyle.Regular),
        Margin = new Padding(0, 5, 0, 5), Cursor = Cursors.Hand
    };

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
            confidenceValue.Text = "—"; confidenceCaption.Text = "Waiting for analysis";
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
        confidenceValue.Text = "—"; confidenceCaption.Text = "Waiting for analysis";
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
        confidenceValue.Text = "…"; confidenceCaption.Text = "Analysing image";
        try
        {
            var payload = new { imageBase64 = Convert.ToBase64String(selectedBytes), mimeType = selectedMimeType };
            using var response = await Client.PostAsJsonAsync(ApiUrl, payload); var body = await response.Content.ReadAsStringAsync(); using var json = JsonDocument.Parse(body);
            if (!response.IsSuccessStatusCode) { var message = json.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null; throw new InvalidOperationException(message ?? $"Analysis failed (HTTP {(int)response.StatusCode}). Please try again."); }
            var resultText = json.RootElement.TryGetProperty("text", out var result) ? result.GetString() : null;
            if (string.IsNullOrWhiteSpace(resultText)) throw new InvalidOperationException("The AI returned an empty result. Please try another photo.");
            report.Text = resultText;
            var score = ReadConfidence(json.RootElement, resultText);
            if (score.HasValue) { confidenceValue.Text = $"{score.Value}%"; confidenceCaption.Text = "AI-reported confidence"; }
            else { confidenceValue.Text = "N/A"; confidenceCaption.Text = "Confidence not supplied by AI"; }
            status.Text = "Analysis complete";
        }
        catch (TaskCanceledException) { report.Text = "The request timed out. Please check your internet connection and try again."; status.Text = "Timed out"; confidenceValue.Text = "—"; confidenceCaption.Text = "Analysis incomplete"; }
        catch (Exception ex) { report.Text = ex.Message; status.Text = "Could not analyse photo"; confidenceValue.Text = "—"; confidenceCaption.Text = "Analysis incomplete"; }
        finally { analyseButton.Enabled = true; }
    }

    private static int? ReadConfidence(JsonElement root, string text)
    {
        foreach (var key in new[] { "confidence", "confidenceScore", "confidence_score" })
        {
            if (root.TryGetProperty(key, out var value))
            {
                if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
                    return (int)Math.Clamp(number <= 1 ? Math.Round(number * 100) : Math.Round(number), 0, 100);
                if (value.ValueKind == JsonValueKind.String && double.TryParse(value.GetString()?.TrimEnd('%'), out var parsed))
                    return (int)Math.Clamp(parsed <= 1 ? Math.Round(parsed * 100) : Math.Round(parsed), 0, 100);
            }
        }
        var match = Regex.Match(text, @"(?:AI\s*)?confidence(?:\s*score)?\s*[:\-]\s*(\d{1,3})\s*%", RegexOptions.IgnoreCase);
        return match.Success && int.TryParse(match.Groups[1].Value, out var score) ? Math.Clamp(score, 0, 100) : null;
    }

    protected override void OnFormClosing(FormClosingEventArgs e) { StopCamera(); base.OnFormClosing(e); }
    protected override void Dispose(bool disposing) { if (disposing) { StopCamera(); cameraTimer.Dispose(); preview.Image?.Dispose(); } base.Dispose(disposing); }
}
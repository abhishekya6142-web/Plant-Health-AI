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
    private readonly RichTextBox report = new();
    private readonly Button analyseButton = new();
    private readonly Button cameraButton = new();
    private readonly Button captureButton = new();
    private readonly System.Windows.Forms.Timer cameraTimer = new() { Interval = 33 };
    private VideoCapture? camera;
    private Mat? currentFrame;
    private byte[]? selectedBytes;
    private string selectedMimeType = "image/jpeg";
    private string selectedName = "";

    public MainForm()
    {
        Text = "AquaRise Plant Monitoring";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(760, 680);
        Size = new Size(900, 780);
        BackColor = Color.FromArgb(245, 247, 240);
        Font = new Font("Segoe UI", 10);
        BuildInterface();
        cameraTimer.Tick += CameraTimer_Tick;
    }

    private void BuildInterface()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), ColumnCount = 1, RowCount = 5 };
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 70));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
        Controls.Add(root);
        root.Controls.Add(new Label { Text = "🌿  AquaRise\n      Plant Monitoring", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(23, 77, 53), Font = new Font("Segoe UI", 19, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft }, 0, 0);
        root.Controls.Add(new Label { Text = "Take a photo with your laptop camera or choose an image, then get AI-powered plant health guidance.", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(65, 82, 70), TextAlign = ContentAlignment.MiddleLeft }, 0, 1);
        preview.Dock = DockStyle.Fill; preview.BackColor = Color.White; preview.BorderStyle = BorderStyle.FixedSingle; preview.SizeMode = PictureBoxSizeMode.Zoom;
        root.Controls.Add(preview, 0, 2);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 10, 0, 0), WrapContents = true };
        var choose = MakeButton("Choose photo"); choose.Click += ChoosePhoto;
        cameraButton.Text = "Open laptop camera"; StyleButton(cameraButton, false); cameraButton.Click += (_, _) => ToggleCamera();
        captureButton.Text = "Capture photo"; StyleButton(captureButton, false); captureButton.Enabled = false; captureButton.Click += (_, _) => CapturePhoto();
        analyseButton.Text = "Analyse Plant"; StyleButton(analyseButton, true); analyseButton.Click += async (_, _) => await AnalyseAsync();
        status.AutoSize = true; status.Padding = new Padding(8, 9, 0, 0); status.ForeColor = Color.FromArgb(23, 77, 53);
        actions.Controls.AddRange(new Control[] { choose, cameraButton, captureButton, analyseButton, status });
        root.Controls.Add(actions, 0, 3);
        report.Dock = DockStyle.Fill; report.ReadOnly = true; report.BorderStyle = BorderStyle.FixedSingle; report.BackColor = Color.White; report.Font = new Font("Segoe UI", 10);
        report.Text = "Your plant health report will appear here."; root.Controls.Add(report, 0, 4);
    }

    private static Button MakeButton(string text) { var b = new Button { Text = text, AutoSize = true, Height = 38 }; StyleButton(b, false); return b; }
    private static void StyleButton(Button b, bool primary) { b.AutoSize = true; b.Height = 38; b.BackColor = primary ? Color.FromArgb(46,139,87) : Color.White; b.ForeColor = primary ? Color.White : Color.FromArgb(23,77,53); b.FlatStyle = FlatStyle.Flat; }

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
            selectedName = Path.GetFileName(dialog.FileName); report.Text = "Photo selected. Choose Analyse Plant to start."; status.Text = selectedName;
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
            currentFrame = new Mat(); cameraButton.Text = "Close camera"; captureButton.Enabled = true; status.Text = "Laptop camera is on"; cameraTimer.Start();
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
        selectedBytes = bytes; selectedMimeType = "image/jpeg"; selectedName = "Laptop camera photo.jpg";
        report.Text = "Camera photo captured. Choose Analyse Plant to start."; status.Text = "Photo captured"; StopCamera();
    }

    private void StopCamera()
    {
        cameraTimer.Stop(); camera?.Release(); camera?.Dispose(); camera = null; currentFrame?.Dispose(); currentFrame = null;
        cameraButton.Text = "Open laptop camera"; captureButton.Enabled = false;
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
            report.Text = resultText; status.Text = "Analysis complete";
        }
        catch (TaskCanceledException) { report.Text = "The request timed out. Please check your internet connection and try again."; status.Text = "Timed out"; }
        catch (Exception ex) { report.Text = ex.Message; status.Text = "Could not analyse photo"; }
        finally { analyseButton.Enabled = true; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e) { StopCamera(); base.OnFormClosing(e); }
    protected override void Dispose(bool disposing) { if (disposing) { StopCamera(); cameraTimer.Dispose(); preview.Image?.Dispose(); } base.Dispose(disposing); }
}
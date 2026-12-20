using System.Drawing;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace AquaRise.Windows;

public sealed class MainForm : Form
{
    private const string ApiUrl = "https://aquarise-plant-api.vercel.app/api/analyze";
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(120) };
    private readonly PictureBox preview = new();
    private readonly Label status = new();
    private readonly RichTextBox report = new();
    private readonly Button analyseButton = new();
    private string? selectedPath;

    public MainForm()
    {
        Text = "AquaRise Plant Monitoring";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(760, 680);
        Size = new Size(900, 780);
        BackColor = Color.FromArgb(245, 247, 240);
        Font = new Font("Segoe UI", 10);
        BuildInterface();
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

        var heading = new Label { Text = "🌿  AquaRise\n      Plant Monitoring", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(23, 77, 53), Font = new Font("Segoe UI", 19, FontStyle.Bold), TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(heading, 0, 0);

        var intro = new Label { Text = "Choose a clear plant photo and get AI-powered visual health guidance and practical care suggestions.", Dock = DockStyle.Fill, ForeColor = Color.FromArgb(65, 82, 70), Font = new Font("Segoe UI", 10), TextAlign = ContentAlignment.MiddleLeft };
        root.Controls.Add(intro, 0, 1);

        preview.Dock = DockStyle.Fill;
        preview.BackColor = Color.White;
        preview.BorderStyle = BorderStyle.FixedSingle;
        preview.SizeMode = PictureBoxSizeMode.Zoom;
        root.Controls.Add(preview, 0, 2);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 10, 0, 0), WrapContents = false };
        var chooseButton = new Button { Text = "Choose plant photo", AutoSize = true, Height = 38, BackColor = Color.White, ForeColor = Color.FromArgb(23, 77, 53), FlatStyle = FlatStyle.Flat };
        chooseButton.Click += ChoosePhoto;
        analyseButton.Text = "Analyse Plant";
        analyseButton.AutoSize = true;
        analyseButton.Height = 38;
        analyseButton.BackColor = Color.FromArgb(46, 139, 87);
        analyseButton.ForeColor = Color.White;
        analyseButton.FlatStyle = FlatStyle.Flat;
        analyseButton.Click += async (_, _) => await AnalyseAsync();
        status.AutoSize = true;
        status.Padding = new Padding(8, 9, 0, 0);
        status.ForeColor = Color.FromArgb(23, 77, 53);
        actions.Controls.Add(chooseButton);
        actions.Controls.Add(analyseButton);
        actions.Controls.Add(status);
        root.Controls.Add(actions, 0, 3);

        report.Dock = DockStyle.Fill;
        report.ReadOnly = true;
        report.BorderStyle = BorderStyle.FixedSingle;
        report.BackColor = Color.White;
        report.Font = new Font("Segoe UI", 10);
        report.Text = "Your plant health report will appear here.";
        root.Controls.Add(report, 0, 4);
    }

    private void ChoosePhoto(object? sender, EventArgs e)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose a plant photo",
            Filter = "Plant images|*.jpg;*.jpeg;*.png;*.webp",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            using var stream = new FileStream(dialog.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            memory.Position = 0;
            using var image = Image.FromStream(memory);
            preview.Image?.Dispose();
            preview.Image = new Bitmap(image);
            selectedPath = dialog.FileName;
            report.Text = "Photo selected. Choose Analyse Plant to start.";
            status.Text = Path.GetFileName(selectedPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not open this image. Please choose a JPG, PNG or WEBP photo.\n\n" + ex.Message, "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task AnalyseAsync()
    {
        if (string.IsNullOrWhiteSpace(selectedPath))
        {
            MessageBox.Show(this, "Please choose a plant photo first.", "AquaRise", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        analyseButton.Enabled = false;
        status.Text = "Analysing...";
        report.Text = "Please wait while AquaRise analyses the plant photo...";
        try
        {
            var bytes = await File.ReadAllBytesAsync(selectedPath);
            if (bytes.Length > 5_000_000)
                throw new InvalidOperationException("Photo is too large. Please choose an image under 5 MB.");

            var extension = Path.GetExtension(selectedPath).ToLowerInvariant();
            var mimeType = extension switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => "image/jpeg"
            };
            var payload = new { imageBase64 = Convert.ToBase64String(bytes), mimeType };
            using var response = await Client.PostAsJsonAsync(ApiUrl, payload);
            var body = await response.Content.ReadAsStringAsync();
            using var json = JsonDocument.Parse(body);
            if (!response.IsSuccessStatusCode)
            {
                var message = json.RootElement.TryGetProperty("error", out var error) ? error.GetString() : null;
                throw new InvalidOperationException(message ?? $"Analysis failed (HTTP {(int)response.StatusCode}). Please try again.");
            }
            var text = json.RootElement.TryGetProperty("text", out var result) ? result.GetString() : null;
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("The AI returned an empty result. Please try another photo.");
            report.Text = text;
            status.Text = "Analysis complete";
        }
        catch (TaskCanceledException)
        {
            report.Text = "The request timed out. Please check your internet connection and try again.";
            status.Text = "Timed out";
        }
        catch (Exception ex)
        {
            report.Text = ex.Message;
            status.Text = "Could not analyse photo";
        }
        finally
        {
            analyseButton.Enabled = true;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) preview.Image?.Dispose();
        base.Dispose(disposing);
    }
}

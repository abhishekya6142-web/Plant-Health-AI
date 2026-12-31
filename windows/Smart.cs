using System.Drawing.Drawing2D;
using System.Text;
using System.Text.Json;

namespace AquaRise.Windows;

internal sealed class Reading
{
    public DateTime Time { get; set; }
    public string Plant { get; set; } = "";
    public string Status { get; set; } = "";
    public int Health { get; set; }
    public int Leaves { get; set; }
    public string Disease { get; set; } = "";
    public string Advice { get; set; } = "";
    public string Image { get; set; } = "";
}

internal static class Smart
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(120) };
    public static string LogFile => Path.Combine(AppSettings.Folder, "monitor.json");
    public static List<Reading> Load()
    {
        try { return JsonSerializer.Deserialize<List<Reading>>(File.ReadAllText(LogFile)) ?? new(); } catch { return new(); }
    }
    public static async Task<string> Ask(string analyzeUrl, object payload)
    {
        var url = new Uri(new Uri(analyzeUrl), "assistant");
        var res = await Http.PostAsync(url, new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"));
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        if (doc.RootElement.TryGetProperty("text", out var t)) return t.GetString() ?? "";
        throw new Exception(doc.RootElement.GetProperty("error").GetString());
    }
    public static Button Btn(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(14, 120, 62), ForeColor = Color.White, Font = Theme.F(10.5f, FontStyle.Bold), Padding = new Padding(Theme.S(6)), Cursor = Cursors.Hand };
        b.Click += click;
        return b;
    }
    public static TextBox Box(bool multi) => new() { Multiline = multi, ReadOnly = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, Font = Theme.F(11) };
}

internal sealed class Graph : Control
{
    public List<Reading> Data = new();
    public Graph() { DoubleBuffered = true; BackColor = Color.FromArgb(240, 248, 238); Dock = DockStyle.Fill; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        var f = Theme.F(9);
        using var green = new Pen(Theme.Green, 3); using var gold = new Pen(Color.DarkOrange, 2);
        g.DrawString("Health % (green)   Leaves (orange)", f, Brushes.DarkGreen, 6, 4);
        var d = Data.TakeLast(20).ToList();
        if (d.Count == 0) return;
        int maxLeaf = Math.Max(1, d.Max(x => x.Leaves)), pad = Theme.S(28);
        PointF P(int i, double v) => new(pad + i * (Width - 2f * pad) / Math.Max(1, d.Count - 1), Height - pad - (float)v * (Height - 2f * pad));
        for (int i = 0; i < d.Count; i++)
        {
            var a = P(i, d[i].Health / 100.0);
            if (i > 0) { g.DrawLine(green, P(i - 1, d[i - 1].Health / 100.0), a); g.DrawLine(gold, P(i - 1, (double)d[i - 1].Leaves / maxLeaf), P(i, (double)d[i].Leaves / maxLeaf)); }
            g.FillEllipse(Brushes.DarkGreen, a.X - 3, a.Y - 3, 6, 6);
        }
        var last = d[^1];
        g.DrawString($"Now: {last.Health}%  |  {last.Leaves} leaves  |  {last.Time:dd MMM HH:mm}", f, Brushes.DarkGreen, 6, Height - pad + 6);
    }
}

internal sealed class LivePage : Painted
{
    private readonly AppSettings settings;
    private readonly PictureBox view = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Black };
    private readonly TextBox name = Smart.Box(false), report = Smart.Box(true);
    private readonly NumericUpDown minutes = new() { Minimum = 1, Maximum = 1440, Value = 5, Width = Theme.S(80) };
    private readonly Graph graph = new();
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 100 };
    private OpenCvSharp.VideoCapture? cam;
    private DateTime next;
    public bool Running => cam != null;
    private bool busy;

    public LivePage(AppSettings s)
    {
        settings = s;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, BackColor = Color.Transparent };
        var every = new Label { Text = "Every (minutes):", AutoSize = true, ForeColor = Theme.Text, BackColor = Color.Transparent, Margin = new Padding(8, 12, 0, 0) };
        bar.Controls.AddRange(new Control[] { Smart.Btn("Start", (_, _) => Start()), Smart.Btn("Stop / Pause", (_, _) => Stop()), Smart.Btn("Capture Now", async (_, _) => await Capture()), every, minutes });
        name.PlaceholderText = "Plant name (e.g. Lettuce 1)"; name.Dock = DockStyle.Top;
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, BackColor = Color.Transparent };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60)); grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 55)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        grid.Controls.Add(view, 0, 0); grid.SetRowSpan(view, 2);
        grid.Controls.Add(report, 1, 0); grid.Controls.Add(graph, 1, 1);
        Controls.Add(grid); Controls.Add(name); Controls.Add(bar);
        name.TextChanged += (_, _) => Show(null);
        timer.Tick += async (_, _) => await Tick();
    }

    private void Start()
    {
        if (cam == null)
        {
            cam = new OpenCvSharp.VideoCapture(settings.CameraIndex, OpenCvSharp.VideoCaptureAPIs.DSHOW);
            if (!cam.IsOpened()) { Stop(); report.Text = "Camera not found."; return; }
        }
        next = DateTime.Now.AddSeconds(3);
        timer.Start();
    }

    private void Stop() { timer.Stop(); cam?.Dispose(); cam = null; }

    private async Task Tick()
    {
        using var m = new OpenCvSharp.Mat();
        if (cam == null || !cam.Read(m) || m.Empty()) return;
        if (settings.FlipCamera) OpenCvSharp.Cv2.Flip(m, m, OpenCvSharp.FlipMode.Y);
        var old = view.Image; view.Image = OpenCvSharp.Extensions.BitmapConverter.ToBitmap(m); old?.Dispose();
        if (DateTime.Now >= next) { next = DateTime.Now.AddMinutes((double)minutes.Value); await Capture(); }
    }

    private async Task Capture()
    {
        if (busy) return;
        if (view.Image == null) { report.Text = "Press Start first."; return; }
        busy = true;
        try
        {
            var dir = Path.Combine(AppSettings.Folder, "monitor"); Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss}.jpg");
            view.Image.Save(file, System.Drawing.Imaging.ImageFormat.Jpeg);
            var plant = name.Text.Trim();
            report.Text = "Analysing...";
            var json = await Smart.Ask(settings.ApiUrl, new { imageBase64 = Convert.ToBase64String(File.ReadAllBytes(file)) });
            var r = JsonSerializer.Deserialize<Reading>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true, NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString })!;
            using var doc = JsonDocument.Parse(json);
            bool fallen = doc.RootElement.TryGetProperty("fallen", out var fv) && fv.ValueKind == JsonValueKind.True;
            r.Time = DateTime.Now; r.Image = file; if (plant.Length > 0) r.Plant = plant;
            var all = Smart.Load();
            var prev = all.LastOrDefault(x => x.Plant.Equals(r.Plant, StringComparison.OrdinalIgnoreCase));
            string alert = "";
            if (fallen) alert += "Fallen leaves seen. ";
            if (prev != null && r.Leaves < prev.Leaves) alert += $"Leaf count dropped {prev.Leaves} to {r.Leaves}, please check. ";
            if (r.Status == "Diseased") alert += "Possible disease detected. ";
            all.Add(r);
            File.WriteAllText(Smart.LogFile, JsonSerializer.Serialize(all));
            Show(r, alert);
            if (alert.Length > 0) Speak(alert);
        }
        catch (Exception ex) { report.Text = "Error: " + ex.Message; }
        finally { busy = false; }
    }

    private void Show(Reading? r, string alert = "")
    {
        var plant = r?.Plant ?? name.Text.Trim();
        graph.Data = Smart.Load().Where(x => x.Plant.Equals(plant, StringComparison.OrdinalIgnoreCase)).ToList();
        graph.Invalidate();
        if (r != null) report.Text = $"{(alert.Length > 0 ? "ALERT: " + alert + "\r\n\r\n" : "")}Plant: {r.Plant}\r\nStatus: {r.Status}\r\nHealth (AI estimate): {r.Health}%\r\nLeaves (estimate): {r.Leaves}\r\nIssue: {r.Disease}\r\nAdvice: {r.Advice}\r\nTime: {r.Time:g}";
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

    protected override void Dispose(bool disposing) { if (disposing) { Stop(); timer.Dispose(); } base.Dispose(disposing); }
}

internal sealed class BotPage : Painted
{
    private readonly List<object> messages = new();

    public BotPage(AppSettings s)
    {
        var chat = Smart.Box(true); var input = Smart.Box(false);
        input.PlaceholderText = "Ask AquaBot about your plants...";
        chat.Text = "AquaBot: Hello! Ask me anything about your plants.\r\n";
        Button send = null!;
        send = Smart.Btn("Send", async (_, _) =>
        {
            var q = input.Text.Trim();
            if (q.Length == 0 || !send.Enabled) return;
            send.Enabled = false; input.Clear();
            chat.AppendText($"\r\nYou: {q}\r\n");
            messages.Add(new { role = "user", text = q });
            try
            {
                string scans = "";
                try { scans = File.ReadAllText(Path.Combine(AppSettings.Folder, "history.json")); } catch { }
                var log = string.Join("\n", Smart.Load().TakeLast(60).Select(r => $"{r.Time:g} | {r.Plant} | {r.Status} | {r.Health}% | {r.Leaves} leaves | {r.Disease}"));
                var context = "Now: " + DateTime.Now.ToString("g") + "\nMONITORING:\n" + log + "\nSCAN HISTORY:\n" + scans[..Math.Min(scans.Length, 10000)];
                var a = await Smart.Ask(s.ApiUrl, new { messages, context });
                messages.Add(new { role = "model", text = a });
                chat.AppendText($"\r\nAquaBot: {a.Replace("\r", "").Replace("\n", "\r\n")}\r\n");
            }
            catch (Exception ex) { messages.RemoveAt(messages.Count - 1); chat.AppendText("Error: " + ex.Message + "\r\n"); }
            send.Enabled = true;
        });
        input.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; send.PerformClick(); } };
        var row = new Panel { Dock = DockStyle.Bottom, Height = Theme.S(48), BackColor = Color.Transparent };
        send.Dock = DockStyle.Right;
        row.Controls.Add(input); row.Controls.Add(send);
        Controls.Add(chat); Controls.Add(row);
    }
}

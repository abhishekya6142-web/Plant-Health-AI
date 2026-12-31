namespace AquaRise.Windows;

internal sealed class DashPage : Painted
{
    private readonly Label head = new() { Dock = DockStyle.Top, AutoSize = false, Height = Theme.S(70), Font = Theme.F(15, FontStyle.Bold), ForeColor = Theme.Text, BackColor = Color.Transparent };
    private readonly Button[] cards = new Button[4];
    private readonly ListBox plants = List(), records = List();
    private readonly TextBox info = Smart.Box(true), alerts = Smart.Box(true);
    private readonly PictureBox photo = new() { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.Transparent };
    private readonly System.Windows.Forms.Timer clock = new() { Interval = 1000 };
    private readonly Func<bool> camera;
    private List<Reading> all = new(), shown = new();
    private int filter;

    private static ListBox List() => new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, Font = Theme.F(10.5f), BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false };

    public DashPage(Func<bool> cameraOn, Action openBot)
    {
        camera = cameraOn;
        var top = new TableLayoutPanel { Dock = DockStyle.Top, Height = Theme.S(80), ColumnCount = 4, BackColor = Color.Transparent };
        for (int i = 0; i < 4; i++)
        {
            int n = i;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            cards[i] = Smart.Btn("", (_, _) => { filter = n; FillPlants(); });
            cards[i].AutoSize = false; cards[i].Dock = DockStyle.Fill;
            top.Controls.Add(cards[i], i, 0);
        }
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = Color.Transparent };
        foreach (var w in new[] { 27, 33, 40 }) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, w));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 62)); grid.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        grid.Controls.Add(plants, 0, 0); grid.Controls.Add(records, 1, 0); grid.Controls.Add(photo, 2, 0);
        grid.Controls.Add(alerts, 0, 1); grid.SetColumnSpan(alerts, 2); grid.Controls.Add(info, 2, 1);
        var bot = Smart.Btn("Ask AquaBot (AI Plant Assistant)", (_, _) => openBot()); bot.Dock = DockStyle.Bottom;
        Controls.Add(grid); Controls.Add(top); Controls.Add(head); Controls.Add(bot);
        plants.SelectedIndexChanged += (_, _) =>
        {
            shown = all.Where(r => r.Plant == plants.SelectedItem as string).Reverse().ToList();
            records.Items.Clear();
            foreach (var r in shown) records.Items.Add($"{r.Time:dd MMM HH:mm}  {r.Status}  {r.Health}%");
            if (shown.Count > 0) records.SelectedIndex = 0;
        };
        records.SelectedIndexChanged += (_, _) =>
        {
            if (records.SelectedIndex < 0) return;
            var r = shown[records.SelectedIndex];
            info.Text = $"{r.Plant}: {r.Status}, {r.Health}%, {r.Leaves} leaves\r\nIssue: {r.Disease}\r\nAdvice: {r.Advice}";
            var old = photo.Image; photo.Image = null; old?.Dispose();
            try { using var s = new MemoryStream(File.ReadAllBytes(r.Image)); using var img = Image.FromStream(s); photo.Image = new Bitmap(img); } catch { }
        };
        clock.Tick += (_, _) => Head(); clock.Start();
        Reload();
    }

    private void Head() => head.Text = $"Welcome to AquaRise\r\n{DateTime.Now:dddd, dd MMM yyyy  hh:mm:ss tt}   |   Camera monitoring: {(camera() ? "ON" : "OFF")}";

    private IEnumerable<Reading> Latest() => all.GroupBy(r => r.Plant).Select(g => g.Last());

    private static bool Match(Reading r, int f)
    {
        bool sick = r.Status == "Diseased", ok = r.Status == "Healthy" && r.Health >= 70;
        return f == 0 || (f == 1 && ok) || (f == 2 && !ok && !sick) || (f == 3 && sick);
    }

    public void Reload()
    {
        all = Smart.Load();
        var names = new[] { "Total Plants", "Healthy", "Need Attention", "Diseased" };
        for (int i = 0; i < 4; i++) cards[i].Text = $"{Latest().Count(r => Match(r, i))}\r\n{names[i]}";
        var bad = Latest().Where(r => !Match(r, 1)).Select(r => $"ALERT  {r.Plant}: {r.Status} ({r.Disease})");
        var recent = all.AsEnumerable().Reverse().Take(8).Select(r => $"{r.Time:dd MMM HH:mm}  {r.Plant}: {r.Status}");
        alerts.Text = string.Join("\r\n", bad.Append("").Append("Recent monitoring:").Concat(recent));
        Head(); FillPlants();
    }

    private void FillPlants()
    {
        plants.Items.Clear(); records.Items.Clear(); info.Text = "Select a plant to see its history.";
        foreach (var r in Latest().Where(r => Match(r, filter))) plants.Items.Add(r.Plant);
    }

    protected override void Dispose(bool disposing) { if (disposing) { clock.Dispose(); photo.Image?.Dispose(); } base.Dispose(disposing); }
}

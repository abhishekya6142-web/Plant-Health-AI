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
    public bool Fallen { get; set; }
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
        var body = await res.Content.ReadAsStringAsync();
        JsonDocument doc;
        // A missing or crashed server sends plain text, not JSON.
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { throw new Exception((int)res.StatusCode == 404 ? "Server not found (404). Check API." : $"Server error ({(int)res.StatusCode}). Try again."); }
        using (doc)
        {
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("text", out var t)) return t.GetString() ?? "";
                if (doc.RootElement.TryGetProperty("error", out var e)) throw new Exception(e.ToString());
            }
            throw new Exception($"Unexpected server reply ({(int)res.StatusCode}).");
        }
    }
    public static Button Btn(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(14, 120, 62), ForeColor = Color.White, Font = Theme.F(10.5f, FontStyle.Bold), Padding = new Padding(Theme.S(6)), Cursor = Cursors.Hand };
        b.Click += click;
        return b;
    }
    public static TextBox Box(bool multi) => new() { Multiline = multi, ReadOnly = multi, ScrollBars = multi ? ScrollBars.Vertical : ScrollBars.None, Dock = DockStyle.Fill, BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(240, 248, 238), ForeColor = Theme.Text, Font = Theme.F(11) };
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

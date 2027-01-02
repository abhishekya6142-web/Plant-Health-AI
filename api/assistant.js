const MODEL = process.env.GEMINI_MODEL || "gemini-3.5-flash-lite";

const MONITOR = `Examine this plant photo carefully. Reply ONLY as JSON: {"plant":"common name and variety if visible","status":"Healthy|Possible Issue|Diseased|Unclear","health":0-100 visual estimate,"leaves":number of clearly visible, distinct leaves attached to the plant, or null if the count cannot be judged reliably,"disease":"possible issue or None","fallen":true only if dropped leaves are lying on the ground or tray (a leaf held in a hand is not fallen),"advice":"short safe care steps"}. Count each distinct visible leaf only once. Do not count the same leaf twice, do not infer hidden or overlapping leaves, and do not guess a precise number when leaves are obscured, overlapping, blurred or outside the frame; return null in those cases. A leaf count is an image estimate, not a guaranteed botanical count. Never claim certainty from one photo.`;
const CHAT = `You are AquaBot, the plant assistant inside the AquaRise app. Answer only plant-related questions, briefly, in the user's language. Use the APP DATA when asked about the user's plants, scans or growth. Never invent data. Health score and leaf count are photo estimates.\nAPP DATA:\n`;

module.exports = async function handler(req, res) {
  if (req.method !== "POST") return res.status(405).json({ error: "Method not allowed." });
  const key = process.env.GEMINI_API_KEY;
  if (!key) return res.status(503).json({ error: "AI service is not configured." });
  try {
    const { imageBase64, messages, context } = req.body || {};
    let body;
    if (imageBase64 && !(Array.isArray(messages) && messages.length)) {
      body = { contents: [{ parts: [{ text: MONITOR }, { inline_data: { mime_type: "image/jpeg", data: imageBase64 } }] }], generationConfig: { responseMimeType: "application/json" } };
    } else if (Array.isArray(messages) && messages.length) {
      const contents = messages.slice(-10).map((m) => ({ role: m.role === "model" ? "model" : "user", parts: [{ text: String(m.text).slice(0, 4000) }] }));
      if (imageBase64) {
        const last = contents[contents.length - 1];
        if (last && last.role === "user") {
          last.parts.push({ inline_data: { mime_type: "image/jpeg", data: String(imageBase64).replace(/^data:image\\/[^;]+;base64,/, "") } });
        }
      }
      body = {
        systemInstruction: { parts: [{ text: CHAT + String(context || "").slice(0, 20000) }] },
        contents,
      };
    } else return res.status(400).json({ error: "Nothing to process." });
    const r = await fetch(`https://generativelanguage.googleapis.com/v1beta/models/${MODEL}:generateContent?key=${encodeURIComponent(key)}`, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
    const data = await r.json().catch(() => ({}));
    const text = data?.candidates?.[0]?.content?.parts?.map((p) => p.text || "").join("");
    if (!r.ok || !text) return res.status(r.status === 429 ? 429 : 502).json({ error: r.status === 429 ? "AI limit reached. Try later." : "AI could not answer right now." });
    return res.status(200).json({ text });
  } catch {
    return res.status(500).json({ error: "Server error." });
  }
};

const MODEL = process.env.GEMINI_MODEL || "gemini-3.5-flash-lite";

const PROMPT = `You are a careful plant-health assistant. Examine this plant photo. Give: 1) Overall visible condition (Healthy / Possible issue / Unclear), 2) plant identification if reasonably possible, 3) visible symptoms, 4) likely causes or disease possibilities (never claim certainty from one photo), 5) practical safe care steps, 6) what extra photo or information would help. If the image is not a plant or is too unclear, say so. Do not invent confidence percentages. Mention that watering/fertilizer changes should be gradual and depend on the plant and soil. Use simple language and concise headings.`;

module.exports = async function handler(req, res) {
  res.setHeader("Cache-Control", "no-store");
  if (req.method !== "POST") {
    res.setHeader("Allow", "POST");
    return res.status(405).json({ error: "Method not allowed." });
  }

  const apiKey = process.env.GEMINI_API_KEY;
  if (!apiKey) {
    return res.status(503).json({ error: "AI service is not configured yet. Please try again later." });
  }

  try {
    const body = req.body || {};
    const imageBase64 = body.imageBase64;
    const mimeType = body.mimeType || "image/jpeg";
    if (typeof imageBase64 !== "string" || imageBase64.length < 100) {
      return res.status(400).json({ error: "A valid plant photo is required." });
    }
    if (!["image/jpeg", "image/png", "image/webp"].includes(mimeType)) {
      return res.status(400).json({ error: "Unsupported image format." });
    }
    if (imageBase64.length > 7_000_000) {
      return res.status(413).json({ error: "Photo is too large. Please choose a smaller image." });
    }

    const googleResponse = await fetch(
      `https://generativelanguage.googleapis.com/v1beta/models/${MODEL}:generateContent?key=${encodeURIComponent(apiKey)}`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          contents: [{
            parts: [
              { text: PROMPT },
              { inline_data: { mime_type: mimeType, data: imageBase64 } }
            ]
          }]
        })
      }
    );

    const data = await googleResponse.json().catch(() => ({}));
    if (!googleResponse.ok) {
      console.error("Gemini API request failed:", googleResponse.status, data?.error?.status || "provider_error");
      if (googleResponse.status === 429) {
        return res.status(429).json({ error: "AI request limit reached. Please wait a little and try again." });
      }
      return res.status(502).json({ error: "The AI service could not analyse this photo right now. Please try again." });
    }

    const text = data?.candidates?.[0]?.content?.parts
      ?.map((part) => part.text || "")
      .filter(Boolean)
      .join("\n");
    if (!text) return res.status(502).json({ error: "The AI returned an empty result. Please try another photo." });
    return res.status(200).json({ text });
  } catch (error) {
    console.error("Plant analysis function error:", error?.message || "unknown_error");
    return res.status(500).json({ error: "Something went wrong while analysing the photo. Please try again." });
  }
};

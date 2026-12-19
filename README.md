# Plant Health AI 🌿

An Android app that lets you take or select a plant photo and request an online visual health assessment with practical care suggestions.

## Build
Every push to `main` triggers GitHub Actions. The workflow builds a debug APK, uploads it as an Actions artifact, and publishes the latest APK release.

## Online AI setup
1. Create a Gemini API key from Google AI Studio.
2. Install the app and open **Settings**.
3. Paste the key and save it on the device.
4. Select a plant photo and tap **Analyse Plant**.

The key is stored locally on the device and is not included in the APK or repository. API usage may be subject to Google's limits and pricing.

## Important
This app provides visual guidance only. A single image cannot reliably confirm every disease or diagnose soil, watering, or nutrient conditions. Use local agricultural expertise for serious or persistent plant problems.

# AquaRise Plant Monitoring 🌿

AquaRise is an Android plant-monitoring app. Take or select a plant photo to receive visual health guidance and practical care suggestions.

## Build
Every push to `main` triggers GitHub Actions. The workflow builds an APK, uploads it as an Actions artifact, and publishes the latest build.

## AI configuration
The current app build still uses the on-device Settings field for an API key. Before removing that field, a secure server-side API proxy must be deployed and configured with a private environment variable. Do not put a provider key into the APK or public repository.

## Important
The app provides visual guidance only. A single image cannot reliably confirm every disease or diagnose soil, watering, or nutrient conditions. Seek local agricultural expertise for serious or persistent plant problems.

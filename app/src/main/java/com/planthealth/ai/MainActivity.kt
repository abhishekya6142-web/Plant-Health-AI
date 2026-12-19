package com.planthealth.ai

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import android.net.Uri
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Environment
import androidx.core.content.FileProvider
import java.io.File
import java.io.FileOutputStream
import android.util.Base64
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.net.HttpURLConnection
import java.net.URL

private val Forest = Color(0xFF174D35)
private val Leaf = Color(0xFF2E8B57)
private val Cream = Color(0xFFF5F7F0)

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContent { PlantHealthApp(this) }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun PlantHealthApp(context: Context) {
    val prefs = remember { context.getSharedPreferences("plant_ai", Context.MODE_PRIVATE) }
    var apiKey by remember { mutableStateOf(prefs.getString("gemini_key", "") ?: "") }
    var showSettings by remember { mutableStateOf(false) }
    var bitmap by remember { mutableStateOf<Bitmap?>(null) }
    var result by remember { mutableStateOf("") }
    var loading by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf("") }
    var updateInfo by remember { mutableStateOf<UpdateInfo?>(null) }
    var updateChecking by remember { mutableStateOf(true) }
    var updateDownloading by remember { mutableStateOf(false) }
    var updateMessage by remember { mutableStateOf("") }
    val scope = rememberCoroutineScope()

    val gallery = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        uri?.let {
            context.contentResolver.openInputStream(it)?.use { stream ->
                bitmap = BitmapFactory.decodeStream(stream)
                result = ""; error = ""
            }
        }
    }
    LaunchedEffect(Unit) {
        updateChecking = true
        try { updateInfo = checkForUpdate(BuildConfig.VERSION_CODE) }
        catch (_: Exception) { /* Update checks must never block plant analysis. */ }
        finally { updateChecking = false }
    }

    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicturePreview()) { photo ->
        if (photo != null) { bitmap = photo; result = ""; error = "" }
    }

    MaterialTheme(colorScheme = lightColorScheme(primary = Forest, secondary = Leaf, background = Cream, surface = Color.White)) {
        Scaffold(containerColor = Cream, topBar = {
            TopAppBar(
                title = { Row(verticalAlignment = Alignment.CenterVertically) {
                    Text("🌿", fontSize = 25.sp); Spacer(Modifier.width(9.dp))
                    Column { Text("AquaRise", fontWeight = FontWeight.Bold, color = Forest); Text("Plant Monitoring", fontSize = 11.sp, color = Color.Gray) }
                } },
                actions = { IconButton(onClick = { showSettings = true }) { Icon(Icons.Default.Settings, "Settings", tint = Forest) } },
                colors = TopAppBarDefaults.topAppBarColors(containerColor = Cream)
            )
        }) { padding ->
            Column(Modifier.padding(padding).fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal = 18.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Spacer(Modifier.height(12.dp))
                if (updateInfo != null) {
                    Card(modifier = Modifier.fillMaxWidth(), colors = CardDefaults.cardColors(containerColor = Color(0xFFE4F3E8)), shape = RoundedCornerShape(16.dp)) {
                        Column(Modifier.padding(14.dp)) {
                            Text("A new version is available", color = Forest, fontWeight = FontWeight.Bold)
                            Text("Update AquaRise to get the latest improvements.", color = Forest, fontSize = 12.sp)
                            Spacer(Modifier.height(8.dp))
                            Button(
                                onClick = {
                                    val info = updateInfo ?: return@Button
                                    updateDownloading = true
                                    updateMessage = "Downloading update..."
                                    scope.launch {
                                        try {
                                            val apk = downloadUpdate(context, info.downloadUrl) { downloaded, total ->
                                                updateMessage = if (total > 0L) "Downloading: ${(downloaded * 100 / total).toInt()}%" else "Downloading: ${downloaded / 1024} KB"
                                            }
                                            val uri = FileProvider.getUriForFile(context, context.packageName + ".fileprovider", apk)
                                            val installIntent = Intent(Intent.ACTION_VIEW).apply {
                                                setDataAndType(uri, "application/vnd.android.package-archive")
                                                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
                                            }
                                            context.startActivity(installIntent)
                                            updateMessage = "Download complete. Confirm installation in Android."
                                        } catch (e: Exception) {
                                            updateMessage = e.message ?: "Could not download update."
                                        } finally { updateDownloading = false }
                                    }
                                },
                                enabled = !updateDownloading,
                                modifier = Modifier.fillMaxWidth()
                            ) {
                                if (updateDownloading) CircularProgressIndicator(Modifier.size(18.dp), color = Color.White, strokeWidth = 2.dp)
                                else Text("Download and Update")
                            }
                            if (updateMessage.isNotBlank()) Text(updateMessage, color = Forest, fontSize = 12.sp)
                        }
                    }
                    Spacer(Modifier.height(12.dp))
                } else if (updateChecking) {
                    Text("Checking for updates...", color = Color.Gray, fontSize = 11.sp)
                    Spacer(Modifier.height(8.dp))
                }
                Card(colors = CardDefaults.cardColors(containerColor = Forest), shape = RoundedCornerShape(22.dp), modifier = Modifier.fillMaxWidth()) {
                    Column(Modifier.padding(20.dp)) {
                        Text("A healthier plant starts here.", color = Color.White, fontSize = 22.sp, fontWeight = FontWeight.Bold)
                        Spacer(Modifier.height(7.dp))
                        Text("Take a clear photo of a leaf and let AI check its visible condition.", color = Color(0xFFE1F0E5), fontSize = 14.sp)
                        Spacer(Modifier.height(12.dp))
                        Text("📷  •  Photo analysis     🌱  •  Care guidance", color = Color.White, fontSize = 12.sp)
                    }
                }
                Spacer(Modifier.height(18.dp))
                Card(modifier = Modifier.fillMaxWidth(), shape = RoundedCornerShape(20.dp), colors = CardDefaults.cardColors(containerColor = Color.White)) {
                    Column(Modifier.padding(16.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                        if (bitmap != null) {
                            Image(bitmap!!.asImageBitmap(), contentDescription = "Selected plant photo", modifier = Modifier.fillMaxWidth().heightIn(max = 280.dp))
                            TextButton(onClick = { bitmap = null; result = ""; error = "" }) { Text("Remove photo") }
                        } else {
                            Box(Modifier.fillMaxWidth().height(190.dp).background(Color(0xFFF0F5EC), RoundedCornerShape(16.dp)), contentAlignment = Alignment.Center) {
                                Column(horizontalAlignment = Alignment.CenterHorizontally) {
                                    Text("🌿", fontSize = 54.sp)
                                    Spacer(Modifier.height(8.dp))
                                    Text("Your plant photo will appear here", color = Forest, fontWeight = FontWeight.Medium)
                                    Text("Use a clear, well-lit photo of the leaves", color = Color.Gray, fontSize = 12.sp)
                                }
                            }
                        }
                        Spacer(Modifier.height(14.dp))
                        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                            Button(onClick = { camera.launch(null) }, modifier = Modifier.weight(1f), shape = RoundedCornerShape(12.dp)) {
                                Icon(Icons.Default.CameraAlt, null); Spacer(Modifier.width(6.dp)); Text("Camera")
                            }
                            OutlinedButton(onClick = { gallery.launch("image/*") }, modifier = Modifier.weight(1f), shape = RoundedCornerShape(12.dp)) {
                                Icon(Icons.Default.PhotoLibrary, null); Spacer(Modifier.width(6.dp)); Text("Gallery")
                            }
                        }
                    }
                }
                Spacer(Modifier.height(14.dp))
                Button(
                    onClick = {
                        val photo = bitmap
                        if (photo != null && apiKey.isNotBlank()) {
                            loading = true; error = ""; result = ""
                            scope.launch {
                                try { result = analyzePlant(photo, apiKey) }
                                catch (e: Exception) { error = e.message ?: "Analysis failed. Please try again." }
                                finally { loading = false }
                            }
                        } else if (photo == null) error = "Please take or choose a plant photo first."
                        else error = "Add your Gemini API key in Settings to enable online AI analysis."
                    },
                    enabled = !loading,
                    modifier = Modifier.fillMaxWidth().height(54.dp),
                    shape = RoundedCornerShape(14.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = Leaf)
                ) {
                    if (loading) { CircularProgressIndicator(modifier = Modifier.size(20.dp), color = Color.White, strokeWidth = 2.dp); Spacer(Modifier.width(10.dp)); Text("Analysing plant...") }
                    else { Icon(Icons.Default.AutoAwesome, null); Spacer(Modifier.width(8.dp)); Text("Analyse Plant", fontSize = 16.sp, fontWeight = FontWeight.Bold) }
                }
                if (error.isNotBlank()) {
                    Spacer(Modifier.height(10.dp))
                    Text(error, color = Color(0xFFB3261E), fontSize = 13.sp, textAlign = TextAlign.Center)
                }
                if (result.isNotBlank()) {
                    Spacer(Modifier.height(16.dp))
                    Card(Modifier.fillMaxWidth(), shape = RoundedCornerShape(18.dp), colors = CardDefaults.cardColors(containerColor = Color.White)) {
                        Column(Modifier.padding(18.dp)) {
                            Text("🌱  Plant health report", fontSize = 18.sp, color = Forest, fontWeight = FontWeight.Bold)
                            Spacer(Modifier.height(10.dp))
                            Text(result, color = Color(0xFF26352B), fontSize = 14.sp, lineHeight = 21.sp)
                        }
                    }
                }
                Spacer(Modifier.height(18.dp))
                Text("Note: AI results are visual guidance, not a confirmed diagnosis. Check multiple leaves and consult a local agriculture expert if the plant is worsening.", color = Color.Gray, fontSize = 11.sp, textAlign = TextAlign.Center, lineHeight = 16.sp)
                Spacer(Modifier.height(24.dp))
            }
        }
        if (showSettings) {
            var draft by remember { mutableStateOf(apiKey) }
            AlertDialog(
                onDismissRequest = { showSettings = false },
                title = { Text("AI Settings") },
                text = {
                    Column {
                        Text("Add your Google Gemini API key to enable online photo analysis.", fontSize = 13.sp)
                        Spacer(Modifier.height(10.dp))
                        OutlinedTextField(value = draft, onValueChange = { draft = it }, label = { Text("Gemini API key") }, singleLine = true)
                        Spacer(Modifier.height(6.dp))
                        Text("The key is stored on this device only. Do not share it with anyone.", fontSize = 11.sp, color = Color.Gray)
                    }
                },
                confirmButton = { TextButton(onClick = { apiKey = draft.trim(); prefs.edit().putString("gemini_key", apiKey).apply(); showSettings = false }) { Text("Save") } },
                dismissButton = { TextButton(onClick = { showSettings = false }) { Text("Cancel") } }
            )
        }
    }
}

private data class UpdateInfo(val versionCode: Int, val downloadUrl: String)

private suspend fun checkForUpdate(currentVersion: Int): UpdateInfo? = withContext(Dispatchers.IO) {
    val connection = (URL("https://api.github.com/repos/abhishekya6142-web/Plant-Health-AI/releases/latest").openConnection() as HttpURLConnection)
    try {
        connection.requestMethod = "GET"
        connection.connectTimeout = 10000
        connection.readTimeout = 10000
        connection.setRequestProperty("Accept", "application/vnd.github+json")
        if (connection.responseCode !in 200..299) return@withContext null
        val release = JSONObject(connection.inputStream.bufferedReader().use { it.readText() })
        val releaseBody = release.optString("body")
        val version = Regex("versionCode=(\\d+)").find(releaseBody)?.groupValues?.get(1)?.toIntOrNull()
            ?: return@withContext null
        val assets = release.optJSONArray("assets") ?: return@withContext null
        var apkUrl: String? = null
        for (i in 0 until assets.length()) {
            val asset = assets.getJSONObject(i)
            if (asset.optString("name") == "app-debug.apk") {
                apkUrl = asset.optString("browser_download_url")
                break
            }
        }
        if (version > currentVersion && !apkUrl.isNullOrBlank()) UpdateInfo(version, apkUrl) else null
    } finally { connection.disconnect() }
}

private suspend fun downloadUpdate(
    context: Context,
    downloadUrl: String,
    onProgress: (Long, Long) -> Unit
): File = withContext(Dispatchers.IO) {
    val connection = (URL(downloadUrl).openConnection() as HttpURLConnection)
    val targetDir = context.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS)
        ?: throw IllegalStateException("Download folder is unavailable.")
    val apkFile = File(targetDir, "plant-health-ai-update.apk")
    val tempFile = File(targetDir, "plant-health-ai-update.apk.part")
    try {
        connection.requestMethod = "GET"
        connection.instanceFollowRedirects = true
        connection.connectTimeout = 30000
        connection.readTimeout = 180000
        connection.setRequestProperty("User-Agent", "AquaRise-Android-Updater")
        connection.setRequestProperty("Accept", "application/octet-stream")
        val responseCode = connection.responseCode
        if (responseCode !in 200..299) {
            throw IllegalStateException("APK download failed (HTTP $responseCode). Please retry on a stable internet connection.")
        }
        val contentType = connection.contentType.orEmpty()
        if (contentType.contains("text/html", ignoreCase = true)) {
            throw IllegalStateException("GitHub returned a web page instead of the APK. Please try again later.")
        }
        val totalBytes = connection.contentLengthLong
        var downloaded = 0L
        tempFile.delete()
        connection.inputStream.buffered().use { input ->
            FileOutputStream(tempFile).buffered().use { output ->
                val buffer = ByteArray(32 * 1024)
                while (true) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    output.write(buffer, 0, count)
                    downloaded += count
                    withContext(kotlinx.coroutines.Dispatchers.Main) {
                        onProgress(downloaded, totalBytes)
                    }
                }
                output.flush()
            }
        }
        if (downloaded < 1_000_000L || (totalBytes > 0L && downloaded != totalBytes)) {
            tempFile.delete()
            throw IllegalStateException("APK download was incomplete ($downloaded of $totalBytes bytes). Please retry.")
        }
        if (apkFile.exists() && !apkFile.delete()) {
            tempFile.delete()
            throw IllegalStateException("Could not replace the previous update file.")
        }
        if (!tempFile.renameTo(apkFile)) {
            tempFile.copyTo(apkFile, overwrite = true)
            tempFile.delete()
        }
        apkFile
    } catch (e: java.net.SocketTimeoutException) {
        tempFile.delete()
        throw IllegalStateException("Download timed out. Check your internet connection and tap Download and Update again.")
    } finally {
        connection.disconnect()
    }
}

private suspend fun analyzePlant(bitmap: Bitmap, apiKey: String): String = withContext(Dispatchers.IO) {
    val scaled = Bitmap.createScaledBitmap(bitmap, minOf(bitmap.width, 1024), (bitmap.height * (minOf(bitmap.width, 1024).toFloat() / bitmap.width)).toInt().coerceAtLeast(1), true)
    val output = ByteArrayOutputStream()
    scaled.compress(Bitmap.CompressFormat.JPEG, 82, output)
    val encoded = Base64.encodeToString(output.toByteArray(), Base64.NO_WRAP)
    val prompt = """You are a careful plant-health assistant. Examine this plant photo. Give: 1) Overall visible condition (Healthy / Possible issue / Unclear), 2) plant identification if reasonably possible, 3) visible symptoms, 4) likely causes or disease possibilities (never claim certainty from one photo), 5) practical safe care steps, 6) what extra photo or information would help. If the image is not a plant or is too unclear, say so. Do not invent confidence percentages. Mention that watering/fertilizer changes should be gradual and depend on the plant and soil. Use simple language and concise headings."""
    val body = JSONObject().put("contents", org.json.JSONArray().put(JSONObject().put("parts", org.json.JSONArray()
        .put(JSONObject().put("text", prompt))
        .put(JSONObject().put("inline_data", JSONObject().put("mime_type", "image/jpeg").put("data", encoded))))))
    val connection = (URL("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent?key=$apiKey").openConnection() as HttpURLConnection)
    try {
        connection.requestMethod = "POST"
        connection.connectTimeout = 20000
        connection.readTimeout = 60000
        connection.doOutput = true
        connection.setRequestProperty("Content-Type", "application/json")
        connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
        val code = connection.responseCode
        val stream = if (code in 200..299) connection.inputStream else connection.errorStream
        val response = stream.bufferedReader().use { it.readText() }
        if (code !in 200..299) {
            val message = runCatching { JSONObject(response).optJSONObject("error")?.optString("message") }.getOrNull()
            throw IllegalStateException(message?.takeIf { it.isNotBlank() } ?: "AI request failed (HTTP $code). Check your API key and internet.")
        }
        val json = JSONObject(response)
        json.optJSONArray("candidates")?.optJSONObject(0)?.optJSONObject("content")?.optJSONArray("parts")
            ?.let { parts -> (0 until parts.length()).joinToString("\n") { parts.getJSONObject(it).optString("text") } }
            ?.takeIf { it.isNotBlank() } ?: "The AI could not read this image. Please try a clearer photo."
    } finally { connection.disconnect() }
}

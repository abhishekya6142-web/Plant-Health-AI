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
import android.provider.Settings
import android.util.Base64
import androidx.core.content.FileProvider
import java.io.File
import java.io.FileOutputStream
import java.security.MessageDigest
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
    var showSettings by remember { mutableStateOf(false) }
    var bitmap by remember { mutableStateOf<Bitmap?>(null) }
    var result by remember { mutableStateOf("") }
    var loading by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf("") }
    var updateInfo by remember { mutableStateOf<UpdateInfo?>(null) }
    var updateChecking by remember { mutableStateOf(true) }
    var updateMessage by remember { mutableStateOf("") }
    var updateDownloading by remember { mutableStateOf(false) }
    var updateProgress by remember { mutableIntStateOf(0) }
    var downloadedApk by remember { mutableStateOf<File?>(null) }
    var updateError by remember { mutableStateOf("") }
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
                            if (downloadedApk != null) {
                                Button(
                                    onClick = {
                                        try {
                                            openApkInstaller(context, downloadedApk!!)
                                            updateMessage = "Android installer opened. Review the app details and approve the installation if you want to update."
                                            updateError = ""
                                        } catch (e: Exception) {
                                            updateError = e.message ?: "Could not open Android installer."
                                        }
                                    },
                                    modifier = Modifier.fillMaxWidth()
                                ) { Text("Install downloaded update") }
                            } else {
                                Button(
                                    enabled = !updateDownloading,
                                    onClick = {
                                        val info = updateInfo ?: return@Button
                                        updateDownloading = true
                                        updateProgress = 0
                                        updateError = ""
                                        updateMessage = ""
                                        scope.launch {
                                            try {
                                                downloadedApk = downloadUpdateApk(context, info.apkUrl, info.sha256) { value -> updateProgress = value }
                                            } catch (e: Exception) {
                                                updateError = e.message ?: "Update download failed. Please try again."
                                            } finally {
                                                updateDownloading = false
                                            }
                                        }
                                    },
                                    modifier = Modifier.fillMaxWidth()
                                ) {
                                    if (updateDownloading) {
                                        CircularProgressIndicator(modifier = Modifier.size(18.dp), color = Color.White, strokeWidth = 2.dp)
                                        Spacer(Modifier.width(8.dp))
                                        Text("Downloading update...")
                                    } else Text("Download update")
                                }
                            }
                            if (updateDownloading) {
                                Spacer(Modifier.height(8.dp))
                                LinearProgressIndicator(
                                    progress = { updateProgress / 100f },
                                    modifier = Modifier.fillMaxWidth()
                                )
                                Text("$updateProgress%", color = Forest, fontSize = 12.sp)
                            }
                            if (updateMessage.isNotBlank()) Text(updateMessage, color = Forest, fontSize = 12.sp)
                            if (updateError.isNotBlank()) Text(updateError, color = Color(0xFFB3261E), fontSize = 12.sp)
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
                        if (photo != null) {
                            loading = true; error = ""; result = ""
                            scope.launch {
                                try { result = analyzePlant(photo) }
                                catch (e: Exception) { error = e.message ?: "Analysis failed. Please try again." }
                                finally { loading = false }
                            }
                        } else if (photo == null) error = "Please take or choose a plant photo first."
                        else error = "Please take or choose a plant photo first."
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
            AlertDialog(
                onDismissRequest = { showSettings = false },
                title = { Text("AI Settings") },
                text = {
                    Text(
                        "Online plant analysis is securely connected. The service key is stored on the server and is not saved in this app.",
                        fontSize = 13.sp
                    )
                },
                confirmButton = { TextButton(onClick = { showSettings = false }) { Text("OK") } }
            )
        }
    }
}

private data class UpdateInfo(val versionCode: Int, val releaseUrl: String, val apkUrl: String, val sha256: String)

private suspend fun checkForUpdate(currentVersion: Int): UpdateInfo? = withContext(Dispatchers.IO) {
    val connection = (URL("https://api.github.com/repos/abhishekya6142-web/Plant-Health-AI/releases/latest").openConnection() as HttpURLConnection)
    try {
        connection.requestMethod = "GET"
        connection.connectTimeout = 15000
        connection.readTimeout = 15000
        connection.setRequestProperty("Accept", "application/vnd.github+json")
        connection.setRequestProperty("User-Agent", "AquaRise-Plant-Monitoring")
        if (connection.responseCode !in 200..299) return@withContext null
        val release = JSONObject(connection.inputStream.bufferedReader().use { it.readText() })
        val version = Regex("versionCode=(\\d+)").find(release.optString("body"))?.groupValues?.get(1)?.toIntOrNull()
            ?: return@withContext null
        val releaseUrl = release.optString("html_url")
        val expectedSha256 = Regex("sha256=([a-fA-F0-9]{64})").find(release.optString("body"))?.groupValues?.get(1)?.lowercase()
            ?: return@withContext null
        val assets = release.optJSONArray("assets") ?: return@withContext null
        var apkUrl = ""
        for (i in 0 until assets.length()) {
            val asset = assets.optJSONObject(i) ?: continue
            if (asset.optString("name") == "app-debug.apk") {
                apkUrl = asset.optString("browser_download_url")
                break
            }
        }
        if (version > currentVersion &&
            releaseUrl.startsWith("https://github.com/") &&
            apkUrl.startsWith("https://github.com/")) UpdateInfo(version, releaseUrl, apkUrl, expectedSha256) else null
    } finally { connection.disconnect() }
}

private suspend fun downloadUpdateApk(context: Context, url: String, expectedSha256: String, onProgress: (Int) -> Unit): File = withContext(Dispatchers.IO) {
    require(url.startsWith("https://github.com/")) { "The update download URL is not trusted." }
    val connection = (URL(url).openConnection() as HttpURLConnection)
    val appDir = context.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS) ?: context.cacheDir
    if (!appDir.exists() && !appDir.mkdirs()) throw IllegalStateException("Could not create the update download folder.")
    val apkFile = File(appDir, "aquarise-update.apk")
    try {
        connection.instanceFollowRedirects = true
        connection.connectTimeout = 20000
        connection.readTimeout = 60000
        connection.setRequestProperty("User-Agent", "AquaRise-Plant-Monitoring")
        val code = connection.responseCode
        if (code !in 200..299) throw IllegalStateException("Update download failed (HTTP $code).")
        val total = connection.contentLengthLong
        connection.inputStream.use { input ->
            FileOutputStream(apkFile).use { output ->
                val buffer = ByteArray(32 * 1024)
                var received = 0L
                while (true) {
                    val count = input.read(buffer)
                    if (count < 0) break
                    output.write(buffer, 0, count)
                    received += count
                    if (total > 0) withContext(Dispatchers.Main) { onProgress(((received * 100) / total).toInt().coerceIn(0, 100)) }
                }
            }
        }
        val header = ByteArray(2)
        apkFile.inputStream().use { if (it.read(header) != 2 || header[0] != 0x50.toByte() || header[1] != 0x4B.toByte()) {
            apkFile.delete()
            throw IllegalStateException("Downloaded update is not a valid APK file.")
        } }
        val digest = MessageDigest.getInstance("SHA-256")
        apkFile.inputStream().use { input ->
            val buffer = ByteArray(32 * 1024)
            while (true) {
                val count = input.read(buffer)
                if (count < 0) break
                digest.update(buffer, 0, count)
            }
        }
        val actualSha256 = digest.digest().joinToString("") { "%02x".format(it) }
        if (!actualSha256.equals(expectedSha256, ignoreCase = true)) {
            apkFile.delete()
            throw IllegalStateException("Update file verification failed. Please download it again.")
        }
        withContext(Dispatchers.Main) { onProgress(100) }
        apkFile
    } catch (e: Exception) {
        apkFile.delete()
        throw e
    } finally { connection.disconnect() }
}

private fun openApkInstaller(context: Context, apkFile: File) {
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O && !context.packageManager.canRequestPackageInstalls()) {
        val settingsIntent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${context.packageName}"))
        context.startActivity(settingsIntent)
        throw IllegalStateException("Allow installs from this app in Android settings, return to AquaRise, then tap Install downloaded update.")
    }
    val apkUri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", apkFile)
    val installIntent = Intent(Intent.ACTION_VIEW).apply {
        setDataAndType(apkUri, "application/vnd.android.package-archive")
        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
    }
    context.startActivity(installIntent)
}

private suspend fun analyzePlant(bitmap: Bitmap): String = withContext(Dispatchers.IO) {
    val scaledWidth = minOf(bitmap.width, 1024)
    val scaledHeight = (bitmap.height * (scaledWidth.toFloat() / bitmap.width)).toInt().coerceAtLeast(1)
    val scaled = Bitmap.createScaledBitmap(bitmap, scaledWidth, scaledHeight, true)
    val output = ByteArrayOutputStream()
    scaled.compress(Bitmap.CompressFormat.JPEG, 82, output)
    val encoded = Base64.encodeToString(output.toByteArray(), Base64.NO_WRAP)

    val body = JSONObject()
        .put("imageBase64", encoded)
        .put("mimeType", "image/jpeg")

    val connection = (URL("https://aquarise-plant-api.vercel.app/api/analyze").openConnection() as HttpURLConnection)
    try {
        connection.requestMethod = "POST"
        connection.connectTimeout = 20000
        connection.readTimeout = 90000
        connection.doOutput = true
        connection.setRequestProperty("Content-Type", "application/json")
        connection.setRequestProperty("Accept", "application/json")
        connection.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
        val code = connection.responseCode
        val stream = if (code in 200..299) connection.inputStream else connection.errorStream
        val response = stream?.bufferedReader()?.use { it.readText() }.orEmpty()
        val json = runCatching { JSONObject(response) }.getOrNull()
        if (code !in 200..299) {
            val message = json?.optString("error")?.takeIf { it.isNotBlank() }
            throw IllegalStateException(message ?: "Plant analysis service failed (HTTP $code). Please try again.")
        }
        json?.optString("text")?.takeIf { it.isNotBlank() }
            ?: "The AI could not read this image. Please try a clearer photo."
    } finally { connection.disconnect() }
}

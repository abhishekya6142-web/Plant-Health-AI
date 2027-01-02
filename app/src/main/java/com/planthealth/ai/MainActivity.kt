package com.planthealth.ai

import android.graphics.Bitmap

import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageCapture
import androidx.camera.core.ImageCaptureException
import androidx.camera.view.CameraController
import androidx.camera.view.LifecycleCameraController
import androidx.camera.view.PreviewView
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.clickable
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.StrokeCap
import androidx.core.content.ContextCompat
import android.Manifest
import android.content.pm.PackageManager
import android.widget.Toast
import java.util.UUID
import kotlinx.coroutines.delay
import android.graphics.BitmapFactory
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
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
import androidx.media3.ui.PlayerView
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.common.Player
import androidx.media3.common.MediaItem
import java.io.File
import java.io.FileOutputStream
import java.security.MessageDigest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import org.json.JSONArray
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
    val introPrefs = remember(context) { context.getSharedPreferences("aquarise", Context.MODE_PRIVATE) }
    var introEnabled by remember { mutableStateOf(introPrefs.getBoolean("intro_enabled", true)) }
    var showIntro by remember { mutableStateOf(introEnabled) }
    var page by remember { mutableStateOf("Home") }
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
    var scans by remember { mutableStateOf(loadScans(context)) }
    var readings by remember { mutableStateOf(loadMonitor(context)) }
    var plantName by remember { mutableStateOf("") }
    var interval by remember { mutableIntStateOf(1) }
    var running by remember { mutableStateOf(false) }
    var nextCapture by remember { mutableLongStateOf(0L) }
    var liveBusy by remember { mutableStateOf(false) }
    var liveMessage by remember { mutableStateOf("Monitoring is paused") }
    var chatInput by remember { mutableStateOf("") }
    var chatPhoto by remember { mutableStateOf<Bitmap?>(null) }
    var chat by remember { mutableStateOf(listOf<Pair<String,String>>()) }
    var chatBusy by remember { mutableStateOf(false) }
    val scope = rememberCoroutineScope()
    val chatGallery = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        uri?.let { context.contentResolver.openInputStream(it)?.use { stream -> chatPhoto = BitmapFactory.decodeStream(stream) } }
    }
    val gallery = rememberLauncherForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        uri?.let { context.contentResolver.openInputStream(it)?.use { stream -> bitmap = BitmapFactory.decodeStream(stream); result = ""; error = "" } }
    }
    val camera = rememberLauncherForActivityResult(ActivityResultContracts.TakePicturePreview()) { photo ->
        if (photo != null) { bitmap = photo; result = ""; error = "" }
    }
    val permission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (!granted) Toast.makeText(context, "Camera permission is needed for live monitoring.", Toast.LENGTH_LONG).show()
        else { running = true; nextCapture = System.currentTimeMillis() + interval * 60000L; liveMessage = "Monitoring in progress" }
    }
    val controller = remember { LifecycleCameraController(context).apply { cameraSelector = CameraSelector.DEFAULT_BACK_CAMERA; setEnabledUseCases(CameraController.IMAGE_CAPTURE) } }
    val owner = LocalLifecycleOwner.current
    LaunchedEffect(Unit) {
        updateChecking = true
        try { updateInfo = checkForUpdate(BuildConfig.VERSION_CODE) } catch (_: Exception) { }
        finally { updateChecking = false }
    }
    fun captureLive() {
        if (liveBusy) return
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            permission.launch(Manifest.permission.CAMERA); return
        }
        liveBusy = true
        val dir = File(context.filesDir, "monitor").apply { mkdirs() }
        val file = File(dir, "capture_" + System.currentTimeMillis() + ".jpg")
        val options = ImageCapture.OutputFileOptions.Builder(file).build()
        controller.takePicture(options, ContextCompat.getMainExecutor(context), object : ImageCapture.OnImageSavedCallback {
            override fun onImageSaved(output: ImageCapture.OutputFileResults) {
                scope.launch {
                    try {
                        val photo = BitmapFactory.decodeFile(file.absolutePath) ?: throw IllegalStateException("Could not read captured photo.")
                        val r = analyseMonitor(photo)
                        val record = MonitorRecord(UUID.randomUUID().toString(), System.currentTimeMillis(),
                            plantName.ifBlank { r.optString("plant", "Unknown plant") }, r.optString("status", "Unclear"),
                            r.optInt("health"), r.optInt("leaves", -1), r.optString("disease", "Not identified"),
                            r.optString("advice", "Review the plant and capture another clear photo."),
                            r.optBoolean("fallen"), file.absolutePath)
                        readings = (readings + record).takeLast(500)
                        saveMonitor(context, readings)
                        liveMessage = "Saved: " + record.status + " • " + Date(record.time)
                    } catch (e: Exception) { liveMessage = e.message ?: "Live analysis failed." }
                    finally { liveBusy = false }
                }
            }
            override fun onError(exception: ImageCaptureException) {
                liveBusy = false
                liveMessage = exception.message ?: "Camera capture failed."
            }
        })
    }
    LaunchedEffect(running, interval, plantName, readings) {
        while (running) {
            delay(1000)
            if (nextCapture > 0 && System.currentTimeMillis() >= nextCapture && !liveBusy) {
                nextCapture = System.currentTimeMillis() + interval * 60000L
                captureLive()
            }
        }
    }
    MaterialTheme(colorScheme = lightColorScheme(primary = Forest, secondary = Leaf, background = Cream, surface = Color.White)) {
        Box(Modifier.fillMaxSize()) {
        Scaffold(containerColor = Cream, bottomBar = {
            Surface(Modifier.fillMaxWidth().padding(horizontal = 9.dp, vertical = 6.dp), shape = RoundedCornerShape(28.dp),
                color = Color.White.copy(alpha = .82f), shadowElevation = 12.dp,
                border = androidx.compose.foundation.BorderStroke(1.dp, Color.White)) {
                NavigationBar(containerColor = Color.Transparent, tonalElevation = 0.dp) {
                    val nav = listOf(
                        Triple("Home", Icons.Filled.Home, "Home"),
                        Triple("Live", Icons.Filled.Sensors, "Live"),
                        Triple("Scan", Icons.Filled.CenterFocusStrong, "Scan"),
                        Triple("Bot", Icons.Filled.SmartToy, "AquaBot"),
                        Triple("History", Icons.Filled.History, "History"),
                        Triple("Settings", Icons.Filled.Settings, "Settings"),
                        Triple("About", Icons.Filled.Info, "About")
                    )
                    nav.forEach { item ->
                        NavigationBarItem(selected = page == item.first, onClick = { page = item.first; if (item.first != "Live") running = false },
                            icon = { Icon(item.second, contentDescription = item.third) }, label = { Text(item.third, fontSize = 9.sp, maxLines = 1) },
                            alwaysShowLabel = true, colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = Color.White, selectedTextColor = Forest, indicatorColor = Forest,
                                unselectedIconColor = Forest.copy(alpha = .7f), unselectedTextColor = Forest.copy(alpha = .7f)))
                    }
                }
            }
        }) { padding ->
            Column(Modifier.padding(padding).fillMaxSize()) {
                Row(Modifier.fillMaxWidth().padding(horizontal = 17.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                    Text("🌱", fontSize = 27.sp); Spacer(Modifier.width(9.dp))
                    Column(Modifier.weight(1f)) {
                        Text("AquaRise", color = Forest, fontWeight = FontWeight.ExtraBold, fontSize = 22.sp)
                        Text("Smarter Plants. Healthier Growth.", color = Color(0xFF52745B), fontSize = 10.sp)
                    }
                    if (page == "Live") AssistChip(onClick = {}, label = { Text(if (running) "LIVE" else "STANDBY") })
                }
                when (page) {
                    "Home" -> HomeScreen(scans, readings) { page = it }
                    "Live" -> LiveScreen(controller, owner, plantName, { plantName = it }, interval, { interval = it },
                        running, {
                            if (running) { running = false; liveMessage = "Monitoring paused" }
                            else if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
                                running = true; nextCapture = System.currentTimeMillis() + interval * 60000L; liveMessage = "Monitoring in progress"
                            } else permission.launch(Manifest.permission.CAMERA)
                        }, nextCapture, liveBusy, liveMessage, readings, { captureLive() }, { page = "History" })
                    "Scan" -> ScanScreen(bitmap, { camera.launch(null) }, { gallery.launch("image/*") }, loading, result, error, {
                        val photo = bitmap
                        if (photo == null) error = "Take or choose a plant photo first."
                        else if (!loading) {
                            loading = true; error = ""; result = ""
                            scope.launch {
                                try {
                                    result = analyzePlant(photo)
                                    val id = UUID.randomUUID().toString()
                                    val saved = File(context.filesDir, "scans/" + id + ".jpg")
                                    saved.parentFile?.mkdirs()
                                    FileOutputStream(saved).use { photo.compress(Bitmap.CompressFormat.JPEG, 85, it) }
                                    scans = (listOf(ScanRecord(id, System.currentTimeMillis(), extractPlantName(result), result, saved.absolutePath)) + scans).take(40)
                                    saveScans(context, scans)
                                } catch (e: Exception) { error = e.message ?: "Analysis failed." }
                                finally { loading = false }
                            }
                        }
                    }, { bitmap = null; result = ""; error = "" })
                    "Bot" -> AquaBotScreen(chat, chatInput, { chatInput = it }, chatPhoto, { chatGallery.launch("image/*") }, { chatPhoto = null }, chatBusy, {
                        val question = chatInput.trim()
                        if ((question.isNotEmpty() || chatPhoto != null) && !chatBusy) {
                            chatInput = ""; chatBusy = true; chat = chat + ("user" to (question.ifBlank { "Please analyse this plant photo." } + if (chatPhoto != null) " [Plant photo attached]" else ""))
                            scope.launch {
                                try {
                                    val contextData = buildString {
                                        append("LIVE MONITORING:\n")
                                        readings.takeLast(60).forEach { append(Date(it.time) + " | " + it.plant + " | " + it.status + " | " + it.health + "% | " + it.disease + "\n") }
                                        append("\nMANUAL SCANS:\n")
                                        scans.take(25).forEach { append(Date(it.time) + " | " + it.plant + " | " + it.report.take(500) + "\n") }
                                    }
                                    val messages = chat.map { JSONObject().put("role", it.first).put("text", it.second) }
                                    chat = chat + ("model" to askAquaBot(messages, contextData, chatPhoto?.let { bitmapToBase64(it) }))
                                    chatPhoto = null
                                } catch (e: Exception) { chat = chat + ("model" to (e.message ?: "AquaBot could not reply.")) }
                                finally { chatBusy = false }
                            }
                        }
                    }, readings.size, scans.size)
                    "History" -> HistoryScreen(scans, readings, { item ->
                        scans = scans.filterNot { it.id == item.id }; File(item.image).delete(); saveScans(context, scans)
                    }, { item ->
                        readings = readings.filterNot { it.id == item.id }; File(item.image).delete(); saveMonitor(context, readings)
                    })
                    "Settings" -> SettingsScreen(introEnabled, { enabled -> introEnabled = enabled; introPrefs.edit().putBoolean("intro_enabled", enabled).apply() }, updateInfo, updateChecking, updateDownloading, updateProgress, downloadedApk,
                        updateMessage, updateError, {
                            val info = updateInfo
                            if (info != null && !updateDownloading) {
                                updateDownloading = true; updateProgress = 0; updateError = ""; updateMessage = ""
                                scope.launch {
                                    try { downloadedApk = downloadUpdateApk(context, info.apkUrl, info.sha256) { updateProgress = it } }
                                    catch (e: Exception) { updateError = e.message ?: "Update download failed." }
                                    finally { updateDownloading = false }
                                }
                            }
                        }, {
                            try { openApkInstaller(context, downloadedApk!!); updateMessage = "Installer opened. Review and approve the update." }
                            catch (e: Exception) { updateError = e.message ?: "Could not open installer." }
                        })
                    "About" -> AboutScreen()
                }
            }
        }
        if (showIntro) AquaRiseIntroOverlay(onFinished = { showIntro = false }, onSkip = { showIntro = false })
        }
    }
}

@Composable
private fun AquaRiseIntroOverlay(onFinished: () -> Unit, onSkip: () -> Unit) {
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val player = remember(ctx) {
        ExoPlayer.Builder(ctx).build().apply {
            setMediaItem(MediaItem.fromUri(Uri.parse("android.resource://" + ctx.packageName + "/" + R.raw.aquarise_intro)))
            repeatMode = Player.REPEAT_MODE_OFF
            prepare()
            playWhenReady = true
        }
    }
    var finished by remember { mutableStateOf(false) }
    DisposableEffect(player) {
        val listener = object : Player.Listener {
            override fun onPlaybackStateChanged(playbackState: Int) { if (playbackState == Player.STATE_ENDED) finished = true }
        }
        player.addListener(listener)
        onDispose { player.removeListener(listener); player.release() }
    }
    LaunchedEffect(finished) { if (finished) onFinished() }
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        AndroidView(factory = { viewContext -> PlayerView(viewContext).apply { useController = false; this.player = player } }, modifier = Modifier.fillMaxSize(), update = { it.player = player })
        Button(onClick = { player.pause(); onSkip() }, modifier = Modifier.align(Alignment.BottomEnd).padding(22.dp), shape = RoundedCornerShape(24.dp), colors = ButtonDefaults.buttonColors(containerColor = Forest)) { Text("Skip intro", color = Color.White) }
    }
}

@Composable
private fun HomeScreen(scans: List<ScanRecord>, readings: List<MonitorRecord>, navigate: (String) -> Unit) {
    val last = readings.lastOrNull()
    LazyColumn(Modifier.fillMaxSize().padding(horizontal = 15.dp), verticalArrangement = Arrangement.spacedBy(11.dp), contentPadding = PaddingValues(bottom = 18.dp)) {
        item {
            Card(shape = RoundedCornerShape(23.dp), colors = CardDefaults.cardColors(containerColor = Forest)) {
                Column(Modifier.padding(19.dp)) {
                    Text("Your plant care workspace", color = Color.White, fontSize = 21.sp, fontWeight = FontWeight.Bold)
                    Text("Scan leaves, monitor growth and ask AquaBot.", color = Color(0xFFD7F1DF), fontSize = 13.sp)
                    Spacer(Modifier.height(12.dp))
                    Button(onClick = { navigate("Live") }, colors = ButtonDefaults.buttonColors(containerColor = Color(0xFF9CEB57))) {
                        Icon(Icons.Filled.Sensors, null, tint = Forest); Spacer(Modifier.width(6.dp)); Text("Open Live Monitoring", color = Forest)
                    }
                }
            }
        }
        item {
            Row(horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                Metric("Live photos", readings.size.toString(), Modifier.weight(1f))
                Metric("Manual scans", scans.size.toString(), Modifier.weight(1f))
                Metric("Latest status", last?.status ?: "—", Modifier.weight(1f))
            }
        }
        item {
            Card(shape = RoundedCornerShape(19.dp), colors = CardDefaults.cardColors(containerColor = Color.White)) {
                Column(Modifier.padding(15.dp)) {
                    Text("Latest Live Status", color = Forest, fontWeight = FontWeight.Bold)
                    Text(if (last == null) "No records yet. Start a live session to capture your first plant photo."
                    else last.plant + " • " + last.status + "\nHealth estimate: " + last.health + "%\n" + last.advice,
                        color = Color(0xFF405B47), fontSize = 13.sp)
                }
            }
        }
        item { Button(onClick = { navigate("Scan") }, Modifier.fillMaxWidth()) { Icon(Icons.Filled.CenterFocusStrong, null); Text("  Manual Leaf Scan") } }
        item { OutlinedButton(onClick = { navigate("Bot") }, Modifier.fillMaxWidth()) { Icon(Icons.Filled.SmartToy, null); Text("  Ask AquaBot") } }
    }
}
@Composable
private fun Metric(label: String, value: String, modifier: Modifier) {
    Card(modifier, shape = RoundedCornerShape(15.dp), colors = CardDefaults.cardColors(containerColor = Color(0xFFE4F0E3))) {
        Column(Modifier.padding(10.dp)) { Text(value, color = Forest, fontSize = 17.sp, fontWeight = FontWeight.Bold, maxLines = 1); Text(label, color = Color.Gray, fontSize = 9.sp) }
    }
}
@Composable
private fun LiveScreen(controller: LifecycleCameraController, owner: androidx.lifecycle.LifecycleOwner, plant: String, setPlant: (String)->Unit,
    interval: Int, setInterval: (Int)->Unit, running: Boolean, toggle: ()->Unit, next: Long, busy: Boolean, message: String,
    records: List<MonitorRecord>, capture: ()->Unit, history: ()->Unit) {
    var expanded by remember { mutableStateOf(false) }
    var clockNow by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(running, next) {
        if (running) {
            while (true) {
                clockNow = System.currentTimeMillis()
                if (clockNow >= next) break
                delay(250)
            }
        }
    }
    val remaining = if (running) ((next - clockNow).coerceAtLeast(0) / 1000) else 0
    LazyColumn(Modifier.fillMaxSize().padding(horizontal = 13.dp), verticalArrangement = Arrangement.spacedBy(10.dp), contentPadding = PaddingValues(bottom = 16.dp)) {
        item {
            Card(shape = RoundedCornerShape(20.dp), colors = CardDefaults.cardColors(containerColor = Color(0xFF0E4931))) {
                Column(Modifier.padding(13.dp)) {
                    Text("Live Plant Monitoring", color = Color.White, fontWeight = FontWeight.Bold, fontSize = 18.sp)
                    OutlinedTextField(plant, setPlant, Modifier.fillMaxWidth(), label = { Text("Plant name (optional)") }, singleLine = true)
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text("Capture interval", color = Color.White, fontSize = 12.sp)
                        Box {
                            TextButton(onClick = { expanded = true }) { Text(interval.toString() + " min", color = Color.White) }
                            DropdownMenu(expanded, { expanded = false }) {
                                listOf(1,2,5,10,15,30,60).forEach { DropdownMenuItem(text = { Text(it.toString() + " minutes") }, onClick = { setInterval(it); expanded = false }) }
                            }
                        }
                        Spacer(Modifier.weight(1f)); Text(if (running) "● LIVE" else "● PAUSED", color = Color(0xFFB5EF88))
                    }
                }
            }
        }
        item {
            Card(shape = RoundedCornerShape(20.dp), colors = CardDefaults.cardColors(containerColor = Color(0xFF102B20))) {
                Column(Modifier.padding(8.dp)) {
                    AndroidView(factory = { ctx -> PreviewView(ctx).apply { scaleType = PreviewView.ScaleType.FILL_CENTER; this.controller = controller; controller.bindToLifecycle(owner) } },
                        modifier = Modifier.fillMaxWidth().height(220.dp))
                    Row(Modifier.fillMaxWidth().padding(6.dp), verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            Text("Next photo in", color = Color(0xFFB9D8C1), fontSize = 10.sp)
                            Text(if (running) "%02d:%02d".format(remaining/60, remaining%60) else "Paused", color = Color.White, fontSize = 23.sp, fontWeight = FontWeight.Bold)
                        }
                        Button(onClick = toggle) { Icon(if (running) Icons.Filled.Pause else Icons.Filled.PlayArrow, null); Text(if (running) "Pause" else "Start") }
                        Spacer(Modifier.width(5.dp))
                        OutlinedButton(onClick = capture, enabled = !busy) { Text(if (busy) "Analysing" else "Capture") }
                    }
                }
            }
        }
        item {
            Card(shape = RoundedCornerShape(19.dp), colors = CardDefaults.cardColors(containerColor = Color.White)) {
                Column(Modifier.padding(13.dp)) {
                    Text("Health Trend", color = Forest, fontSize = 18.sp, fontWeight = FontWeight.Bold)
                    Text("Historical AI photo estimates", color = Color.Gray, fontSize = 10.sp)
                    TrendGraph(records, Modifier.fillMaxWidth().height(170.dp))
                }
            }
        }
        item {
            Card(shape = RoundedCornerShape(19.dp), colors = CardDefaults.cardColors(containerColor = Color.White)) {
                Column(Modifier.padding(13.dp)) {
                    Text("Live Status", color = Forest, fontSize = 18.sp, fontWeight = FontWeight.Bold)
                    Text(message, color = Leaf, fontSize = 12.sp)
                    records.lastOrNull()?.let { r ->
                        Text(r.plant + " • " + r.status, color = Forest, fontWeight = FontWeight.SemiBold)
                        Text("Health estimate: " + r.health + "% • Leaves: " + r.leaves + "\nIssue: " + r.disease + "\nAdvice: " + r.advice + "\nTime: " + Date(r.time), color = Color(0xFF405B47), fontSize = 12.sp)
                    }
                }
            }
        }
        item { Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) { Text("Recent captures", color = Forest, fontWeight = FontWeight.Bold); TextButton(onClick = history) { Text("View all live data") } } }
        items(records.takeLast(3).reversed()) { r -> MonitorRow(r) }
    }
}
@Composable
private fun TrendGraph(records: List<MonitorRecord>, modifier: Modifier) {
    val data = records.takeLast(30)
    if (data.size < 2) { Box(modifier, contentAlignment = Alignment.Center) { Text("Capture at least 2 photos to show the trend.", color = Color.Gray, fontSize = 11.sp) }; return }
    Canvas(modifier) {
        val l=18f; val r=size.width-10f; val t=12f; val b=size.height-18f
        for (i in 0..4) { val y=t+(b-t)*i/4f; drawLine(Color(0xFFE0EADF),Offset(l,y),Offset(r,y),1.dp.toPx()) }
        val pts=data.mapIndexed { i,v -> Offset(l+(r-l)*i/(data.size-1).toFloat(), b-(b-t)*v.health.coerceIn(0,100)/100f) }
        val path=Path().apply { moveTo(pts.first().x,pts.first().y); pts.drop(1).forEach { lineTo(it.x,it.y) } }
        drawPath(path,Color(0xFF24934F),style=Stroke(3.dp.toPx(),cap=StrokeCap.Round))
        pts.forEachIndexed { i,p -> drawCircle(if(data[i].status.equals("Healthy",true)) Color(0xFF279B53) else Color(0xFFE58A38),4.dp.toPx(),p) }
    }
}
@Composable
private fun MonitorRow(r: MonitorRecord) {
    Card(Modifier.fillMaxWidth(), shape=RoundedCornerShape(14.dp), colors=CardDefaults.cardColors(containerColor=Color(0xFFF0F6EE))) {
        Row(Modifier.padding(9.dp),verticalAlignment=Alignment.CenterVertically) {
            val image=remember(r.image) { BitmapFactory.decodeFile(r.image) }
            if(image!=null) Image(image.asImageBitmap(),null,Modifier.size(52.dp),contentScale=androidx.compose.ui.layout.ContentScale.Crop)
            Spacer(Modifier.width(9.dp))
            Column { Text(r.plant,color=Forest,fontWeight=FontWeight.Bold); Text(r.status+" • "+r.health+"% • "+Date(r.time),color=Color.Gray,fontSize=10.sp) }
        }
    }
}
@Composable
private fun ScanScreen(bitmap: Bitmap?, camera: ()->Unit, gallery: ()->Unit, loading: Boolean, result: String, error: String, analyse: ()->Unit, remove: ()->Unit) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),verticalArrangement=Arrangement.spacedBy(12.dp)) {
        Text("Leaf Scanner",color=Forest,fontSize=22.sp,fontWeight=FontWeight.Bold)
        Card(shape=RoundedCornerShape(20.dp),colors=CardDefaults.cardColors(containerColor=Color.White)) {
            Column(Modifier.padding(13.dp),horizontalAlignment=Alignment.CenterHorizontally) {
                if(bitmap!=null) { Image(bitmap.asImageBitmap(),null,Modifier.fillMaxWidth().heightIn(max=270.dp),contentScale=androidx.compose.ui.layout.ContentScale.Fit); TextButton(onClick=remove){Text("Remove photo")} }
                else Box(Modifier.fillMaxWidth().height(170.dp).background(Color(0xFFEAF3E8),RoundedCornerShape(15.dp)),contentAlignment=Alignment.Center){Text("🌿\nChoose or capture a clear leaf photo",color=Forest,textAlign=TextAlign.Center)}
                Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(8.dp)) {
                    Button(onClick=camera,modifier=Modifier.weight(1f)){Icon(Icons.Filled.CameraAlt,null);Text("Camera")}
                    OutlinedButton(onClick=gallery,modifier=Modifier.weight(1f)){Icon(Icons.Filled.PhotoLibrary,null);Text("Gallery")}
                }
            }
        }
        Button(onClick=analyse,enabled=bitmap!=null&&!loading,modifier=Modifier.fillMaxWidth().height(50.dp)){if(loading)CircularProgressIndicator(Modifier.size(18.dp),color=Color.White,strokeWidth=2.dp) else Text("Analyse Plant")}
        if(error.isNotBlank()) Text(error,color=Color(0xFFB3261E))
        if(result.isNotBlank()) Card(colors=CardDefaults.cardColors(containerColor=Color.White)){Text(result,Modifier.padding(16.dp),color=Forest,lineHeight=21.sp)}
    }
}
@Composable
private fun AquaBotScreen(messages: List<Pair<String,String>>, input: String, setInput: (String)->Unit, photo: Bitmap?, choosePhoto: ()->Unit, removePhoto: ()->Unit, busy: Boolean, send: ()->Unit, liveCount: Int, scanCount: Int) {
    Column(Modifier.fillMaxSize().imePadding().padding(horizontal=13.dp,vertical=5.dp)) {
        Text("AquaBot",color=Forest,fontSize=22.sp,fontWeight=FontWeight.Bold)
        Text("Plant assistant • Uses your saved monitoring and scan records",color=Color.Gray,fontSize=10.sp)
        Text(liveCount.toString()+" live records • "+scanCount+" manual scans",color=Leaf,fontSize=10.sp)
        LazyColumn(Modifier.weight(1f).fillMaxWidth(),contentPadding=PaddingValues(start=0.dp, top=10.dp, end=0.dp, bottom=18.dp),verticalArrangement=Arrangement.spacedBy(8.dp)) {
            if(messages.isEmpty()) item { Text("Ask about plant care, visible symptoms or your monitoring history.",Modifier.padding(12.dp),color=Forest) }
            items(messages) { m -> Row(Modifier.fillMaxWidth(),horizontalArrangement=if(m.first=="user")Arrangement.End else Arrangement.Start) {
                Surface(color=if(m.first=="user")Color(0xFFDDEEDB) else Color.White,shape=RoundedCornerShape(16.dp)){Text(m.second,Modifier.widthIn(max=300.dp).padding(11.dp),color=Forest,fontSize=13.sp)}
            } }
        }
        if(photo!=null) {
            Row(Modifier.fillMaxWidth().padding(bottom=6.dp),verticalAlignment=Alignment.CenterVertically) {
                Image(photo.asImageBitmap(),null,Modifier.size(58.dp),contentScale=androidx.compose.ui.layout.ContentScale.Crop)
                Text("Plant photo attached",Modifier.weight(1f).padding(start=9.dp),color=Forest,fontSize=12.sp)
                IconButton(onClick=removePhoto){Icon(Icons.Filled.Close,"Remove photo",tint=Forest)}
            }
        }
        Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(6.dp)) {
            IconButton(onClick=choosePhoto,enabled=!busy){Icon(Icons.Filled.AddPhotoAlternate,"Attach plant photo",tint=Forest)}
            OutlinedTextField(value=input,onValueChange=setInput,modifier=Modifier.weight(1f),placeholder={Text("Ask AquaBot…")},maxLines=3,shape=RoundedCornerShape(26.dp))
            IconButton(onClick=send,enabled=!busy&&(input.isNotBlank()||photo!=null)){if(busy)CircularProgressIndicator(Modifier.size(19.dp),strokeWidth=2.dp) else Icon(Icons.Filled.Send,"Send",tint=Forest)}
        }
    }
}
@Composable
private fun HistoryScreen(scans: List<ScanRecord>, records: List<MonitorRecord>, deleteScan: (ScanRecord)->Unit, deleteRecord: (MonitorRecord)->Unit) {
    var tab by remember { mutableIntStateOf(0) }
    LazyColumn(Modifier.fillMaxSize().padding(horizontal=14.dp),contentPadding=PaddingValues(bottom=18.dp)) {
        item { Text("Plant History",color=Forest,fontSize=22.sp,fontWeight=FontWeight.Bold); TabRow(selectedTabIndex=tab) { Tab(tab==0,{tab=0},text={Text("Live Data")}); Tab(tab==1,{tab=1},text={Text("Leaf Scans")}) } }
        if(tab==0) {
            if(records.isEmpty()) item { Text("No live captures yet.",Modifier.padding(18.dp),color=Color.Gray) }
            items(records.reversed()) { r -> MonitorRow(r); TextButton(onClick={deleteRecord(r)}){Text("Delete record",color=Color(0xFFB3261E))} }
        } else {
            if(scans.isEmpty()) item { Text("No manual scans yet.",Modifier.padding(18.dp),color=Color.Gray) }
            items(scans) { r -> Card(Modifier.fillMaxWidth().padding(vertical=5.dp),colors=CardDefaults.cardColors(containerColor=Color.White)) {
                Column(Modifier.padding(12.dp)){Text(r.plant+" • "+Date(r.time),color=Forest,fontWeight=FontWeight.Bold);Text(r.report,color=Color(0xFF405B47),fontSize=12.sp,maxLines=5);TextButton(onClick={deleteScan(r)}){Text("Delete",color=Color(0xFFB3261E))}}
            } }
        }
    }
}
@Composable
private fun SettingsScreen(introEnabled: Boolean, setIntroEnabled: (Boolean) -> Unit, update: UpdateInfo?, checking: Boolean, downloading: Boolean, progress: Int, downloaded: File?, message: String, error: String, download: ()->Unit, install: ()->Unit) {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(16.dp),verticalArrangement=Arrangement.spacedBy(12.dp)) {
        Text("Settings",color=Forest,fontSize=22.sp,fontWeight=FontWeight.Bold)
        Card(colors=CardDefaults.cardColors(containerColor=Color.White),shape=RoundedCornerShape(19.dp)) { Row(Modifier.fillMaxWidth().padding(15.dp), verticalAlignment=Alignment.CenterVertically) { Column(Modifier.weight(1f)) { Text("Intro video", color=Forest, fontWeight=FontWeight.Bold); Text("Play the AquaRise intro when the app starts.", color=Color.Gray, fontSize=12.sp) }; Switch(checked=introEnabled, onCheckedChange=setIntroEnabled) } }
        Card(colors=CardDefaults.cardColors(containerColor=Color.White),shape=RoundedCornerShape(19.dp)){Column(Modifier.padding(15.dp)){Text("AI connection",color=Forest,fontWeight=FontWeight.Bold);Text("Plant analysis and AquaBot use the secure online service. API credentials stay on the server.",color=Color.Gray,fontSize=12.sp)}}
        Card(colors=CardDefaults.cardColors(containerColor=Color.White),shape=RoundedCornerShape(19.dp)){Column(Modifier.padding(15.dp)){
            Text("App updates",color=Forest,fontWeight=FontWeight.Bold)
            when { checking -> Text("Checking for updates…"); downloaded!=null -> Button(onClick=install){Text("Install downloaded update")}; update!=null -> Button(onClick=download,enabled=!downloading){Text(if(downloading)"Downloading "+progress+"%" else "Download update")}; else -> Text("AquaRise is up to date.",color=Leaf) }
            if(downloading) LinearProgressIndicator({progress/100f},Modifier.fillMaxWidth())
            if(message.isNotBlank()) Text(message,color=Forest,fontSize=11.sp)
            if(error.isNotBlank()) Text(error,color=Color(0xFFB3261E),fontSize=11.sp)
        }}
    }
}
@Composable
private fun AboutScreen() {
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(18.dp),verticalArrangement=Arrangement.spacedBy(12.dp)) {
        Text("About AquaRise",color=Forest,fontSize=22.sp,fontWeight=FontWeight.Bold)
        Card(colors=CardDefaults.cardColors(containerColor=Color.White),shape=RoundedCornerShape(21.dp)){Column(Modifier.fillMaxWidth().padding(20.dp),horizontalAlignment=Alignment.CenterHorizontally){
            Text("🌱",fontSize=55.sp);Text("AquaRise Plant Monitoring",color=Forest,fontSize=20.sp,fontWeight=FontWeight.Bold);Text("Smarter Plants. Healthier Growth.",color=Leaf)
            Text("AI-assisted leaf scanning, scheduled live camera monitoring, health trend tracking and AquaBot plant guidance. Results are visual estimates, not a confirmed diagnosis.",Modifier.padding(top=12.dp),color=Color(0xFF405B47),textAlign=TextAlign.Center)
        }}
    }
}
private data class ScanRecord(val id:String,val time:Long,val plant:String,val report:String,val image:String)
private data class MonitorRecord(val id:String,val time:Long,val plant:String,val status:String,val health:Int,val leaves:Int,val disease:String,val advice:String,val fallen:Boolean,val image:String)
private fun loadScans(c:Context):List<ScanRecord> = runCatching { val a=JSONArray(c.getSharedPreferences("aquarise",0).getString("scans","[]")); (0 until a.length()).map { val o=a.getJSONObject(it);ScanRecord(o.getString("id"),o.getLong("time"),o.optString("plant"),o.optString("report"),o.optString("image")) }.filter { File(it.image).exists() } }.getOrDefault(emptyList())
private fun saveScans(c:Context,l:List<ScanRecord>){val a=JSONArray();l.forEach{a.put(JSONObject().put("id",it.id).put("time",it.time).put("plant",it.plant).put("report",it.report).put("image",it.image))};c.getSharedPreferences("aquarise",0).edit().putString("scans",a.toString()).apply()}
private fun loadMonitor(c:Context):List<MonitorRecord> = runCatching { val a=JSONArray(c.getSharedPreferences("aquarise",0).getString("monitor","[]"));(0 until a.length()).map{val o=a.getJSONObject(it);MonitorRecord(o.getString("id"),o.getLong("time"),o.optString("plant"),o.optString("status"),o.optInt("health"),o.optInt("leaves"),o.optString("disease"),o.optString("advice"),o.optBoolean("fallen"),o.optString("image"))}.filter{File(it.image).exists()} }.getOrDefault(emptyList())
private fun saveMonitor(c:Context,l:List<MonitorRecord>){val a=JSONArray();l.forEach{a.put(JSONObject().put("id",it.id).put("time",it.time).put("plant",it.plant).put("status",it.status).put("health",it.health).put("leaves",it.leaves).put("disease",it.disease).put("advice",it.advice).put("fallen",it.fallen).put("image",it.image))};c.getSharedPreferences("aquarise",0).edit().putString("monitor",a.toString()).apply()}
private fun extractPlantName(s:String):String = Regex("(?i)(?:plant identification|identification|plant name)\\s*[:\\-]\\s*([^\\n]+)").find(s)?.groupValues?.getOrNull(1)?.trim()?.take(60) ?: "Plant scan"
private suspend fun analyseMonitor(b:Bitmap):JSONObject = withContext(Dispatchers.IO){
    val w=minOf(b.width,1024);val h=(b.height*w.toFloat()/b.width).toInt().coerceAtLeast(1);val scaled=Bitmap.createScaledBitmap(b,w,h,true);val out=ByteArrayOutputStream();scaled.compress(Bitmap.CompressFormat.JPEG,82,out)
    val conn=URL("https://aquarise-plant-api.vercel.app/api/assistant").openConnection() as HttpURLConnection
    try{conn.requestMethod="POST";conn.connectTimeout=20000;conn.readTimeout=90000;conn.doOutput=true;conn.setRequestProperty("Content-Type","application/json");conn.outputStream.use{it.write(JSONObject().put("imageBase64",Base64.encodeToString(out.toByteArray(),Base64.NO_WRAP)).toString().toByteArray())}
    val code=conn.responseCode;val body=(if(code in 200..299)conn.inputStream else conn.errorStream)?.bufferedReader()?.use{it.readText()}.orEmpty();if(code !in 200..299)throw IllegalStateException(runCatching{JSONObject(body).optString("error")}.getOrNull()?:("Monitor API HTTP "+code))
    val text=JSONObject(body).optString("text");val x=text.indexOf('{');val y=text.lastIndexOf('}');if(x<0||y<=x)throw IllegalStateException("AI monitoring response was unreadable.");JSONObject(text.substring(x,y+1))
    }finally{conn.disconnect()}
}
private fun bitmapToBase64(bitmap: Bitmap): String {
    val output = ByteArrayOutputStream()
    bitmap.compress(Bitmap.CompressFormat.JPEG, 82, output)
    return Base64.encodeToString(output.toByteArray(), Base64.NO_WRAP)
}
private suspend fun askAquaBot(messages:List<JSONObject>,context:String,imageBase64:String?=null):String=withContext(Dispatchers.IO){
    val a=JSONArray();messages.takeLast(10).forEach{a.put(it)};val conn=URL("https://aquarise-plant-api.vercel.app/api/assistant").openConnection() as HttpURLConnection
    try{conn.requestMethod="POST";conn.connectTimeout=20000;conn.readTimeout=90000;conn.doOutput=true;conn.setRequestProperty("Content-Type","application/json");conn.outputStream.use{it.write(JSONObject().put("messages",a).put("context",context).apply { if (!imageBase64.isNullOrBlank()) put("imageBase64", imageBase64) }.toString().toByteArray())}
    val code=conn.responseCode;val body=(if(code in 200..299)conn.inputStream else conn.errorStream)?.bufferedReader()?.use{it.readText()}.orEmpty();val j=runCatching{JSONObject(body)}.getOrNull();if(code !in 200..299)throw IllegalStateException(j?.optString("error")?:("AquaBot HTTP "+code));j?.optString("text")?.takeIf{it.isNotBlank()}?:"AquaBot could not answer."
    }finally{conn.disconnect()}
}
private fun Date(t:Long):String=java.text.SimpleDateFormat("dd MMM, hh:mm a",java.util.Locale.getDefault()).format(java.util.Date(t))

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

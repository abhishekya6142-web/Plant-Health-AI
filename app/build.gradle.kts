plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
}
android {
    namespace = "com.planthealth.ai"
    compileSdk = 35
    defaultConfig {
        applicationId = "com.planthealth.ai"
        minSdk = 23
        targetSdk = 35
        versionCode = providers.gradleProperty("appVersionCode").orElse("1").get().toInt()
        versionName = "1.0"
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }

    // Keep the existing debug APK workflow/signing, but remove unused code
    // and resources before packaging to reduce the update download size.
    // One fixed signing key, so a new APK can install over the old one.
    signingConfigs {
        getByName("debug") {
            val keyFile = System.getenv("KEYSTORE_FILE")
            if (keyFile != null) {
                storeFile = file(keyFile)
                storeType = "pkcs12"
                storePassword = System.getenv("KEYSTORE_PASSWORD")
                keyAlias = "aquarise"
                keyPassword = System.getenv("KEYSTORE_PASSWORD")
            }
        }
    }

    buildTypes {
        getByName("debug") {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(
                getDefaultProguardFile("proguard-android-optimize.txt"),
                "proguard-rules.pro"
            )
        }
    }
}
dependencies {
    implementation(platform("androidx.compose:compose-bom:2024.12.01"))
    implementation("androidx.activity:activity-compose:1.10.0")
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.ui:ui-tooling-preview")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.camera:camera-camera2:1.4.1")
    implementation("androidx.camera:camera-lifecycle:1.4.1")
    implementation("androidx.camera:camera-view:1.4.1")
    implementation("androidx.media3:media3-exoplayer:1.5.1")
    implementation("androidx.media3:media3-ui:1.5.1")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.9.0")
    debugImplementation("androidx.compose.ui:ui-tooling")
}


// Bundle the same intro media used by the Windows app.
val introRawDir = layout.projectDirectory.dir("src/main/res/raw").asFile
tasks.register("downloadAquaRiseIntroAssets") {
    val video = file("src/main/res/raw/aquarise_intro.mp4")
    val audio = file("src/main/res/raw/aquarise_intro_audio.wav")
    outputs.files(video, audio)
    doLast {
        introRawDir.mkdirs()
        val assets = mapOf(
            "https://raw.githubusercontent.com/abhishekya6142-web/Plant-Health-AI/main/windows/intro.mp4" to video,
            "https://raw.githubusercontent.com/abhishekya6142-web/Plant-Health-AI/main/windows/intro.wav" to audio
        )
        assets.forEach { (url, destination) ->
            if (!destination.exists() || destination.length() == 0L) {
                URL(url).openStream().use { input -> destination.outputStream().use { output -> input.copyTo(output) } }
            }
            check(destination.exists() && destination.length() > 0L) { "AquaRise intro asset download failed: $url" }
        }
    }
}
tasks.named("preBuild").configure { dependsOn("downloadAquaRiseIntroAssets") }

plugins { id("com.android.library") }

val tools = System.getenv("OP_TOOLS_WIN") ?: "F:/oldplayer-tools"

android {
    namespace = "com.oldplayer.core"
    compileSdk { version = release(37) { minorApiLevel = 1 } }
    buildToolsVersion = "37.0.0"
    if (file("$tools/ndk").exists()) ndkPath = "$tools/ndk"
    defaultConfig {
        minSdk = 26
        consumerProguardFiles("consumer-rules.pro")
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64") }
        if (file("$tools/ffmpeg-android").exists()) {
            externalNativeBuild { cmake { arguments += listOf("-DFFMPEG_ROOT=$tools/ffmpeg-android", "-DANDROID_STL=c++_static") } }
        }
    }
    if (file("$tools/ndk").exists() && file("$tools/ffmpeg-android").exists()) {
        externalNativeBuild { cmake { path = file("src/main/cpp/CMakeLists.txt"); version = "3.31.6"; buildStagingDirectory = file("$tools/android-cxx") } }
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    testOptions { unitTests.isReturnDefaultValues = true }
}

dependencies {
    api("androidx.media3:media3-session:1.11.2")
    api("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.11.0")
    implementation("androidx.core:core-ktx:1.20.0")
    implementation("com.squareup.okhttp3:okhttp:5.5.1")
    implementation("com.hierynomus:smbj:0.15.0")
    implementation("io.github.kyant0:taglib:1.0.6")
    implementation("io.github.dokar3:quickjs-kt-android:1.1.4")
    testImplementation("com.squareup.okhttp3:mockwebserver3:5.5.1")
    testImplementation("io.github.dokar3:quickjs-kt-jvm:1.1.4") // the same engine with a library for the PC
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
}

// On the PC the engine comes from quickjs-kt-jvm; both hold classes of the same names.
configurations.matching { it.name.endsWith("UnitTestRuntimeClasspath") }.configureEach { exclude(group = "io.github.dokar3", module = "quickjs-kt-android") }

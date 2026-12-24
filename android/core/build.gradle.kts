plugins { id("com.android.library") }

val tools = System.getenv("OP_TOOLS_WIN") ?: "F:/oldplayer-tools"

android {
    namespace = "com.oldplayer.core"
    compileSdk { version = release(37) { minorApiLevel = 1 } }
    buildToolsVersion = "37.0.0"
    ndkPath = "$tools/ndk"
    defaultConfig {
        minSdk = 26
        consumerProguardFiles("consumer-rules.pro")
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64") }
        externalNativeBuild { cmake { arguments += listOf("-DFFMPEG_ROOT=$tools/ffmpeg-android", "-DANDROID_STL=c++_static") } }
    }
    externalNativeBuild { cmake { path = file("src/main/cpp/CMakeLists.txt"); version = "3.31.6"; buildStagingDirectory = file("$tools/android-cxx") } }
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
    testImplementation("com.squareup.okhttp3:mockwebserver3:5.5.1")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.json:json:20250517")
}

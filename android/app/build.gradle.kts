import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// Key and passwords live outside the repository; native/package.sh makes them once.
val signing = File(System.getenv("OP_TOOLS_WIN") ?: "F:/oldplayer-tools", "signing/signing.properties")

// One number for both systems; -Pop.version=… builds another one to try updating.
val version = providers.gradleProperty("op.version").orElse(providers.fileContents(rootProject.layout.projectDirectory.file("../VERSION")).asText).get().trim()

android {
    namespace = "com.oldplayer.app"
    compileSdk { version = release(37) { minorApiLevel = 1 } }
    buildToolsVersion = "37.0.0"
    defaultConfig {
        applicationId = "com.oldplayer.app"
        minSdk = 26
        targetSdk = 36
        versionName = version
        versionCode = version.split('.').map { it.toInt() }.let { it[0] * 10000 + it[1] * 100 + (it.getOrNull(2) ?: 0) }
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64") } // some libraries bring more than FFmpeg was built for
    }
    if (signing.exists()) {
        val p = Properties().apply { signing.inputStream().use { load(it) } }
        signingConfigs.create("release") {
            storeFile = File(signing.parentFile, p.getProperty("file"))
            storePassword = p.getProperty("password"); keyAlias = p.getProperty("alias"); keyPassword = p.getProperty("password")
        }
        buildTypes { release { signingConfig = signingConfigs["release"] } }
    }
    buildFeatures { compose = true; buildConfig = true }
    sourceSets["main"].assets.directories += "../../shared"
    androidResources { ignoreAssetsPatterns += listOf("!testdata", "!voice.h"); noCompress += "bin" }
    testOptions {
        unitTests.isIncludeAndroidResources = true
        unitTests.all {
            it.systemProperty("robolectric.pixelCopyRenderMode", "hardware")
            it.systemProperty("shots", System.getenv("OP_TOOLS_WIN")?.let { t -> "$t/shots/android" } ?: layout.buildDirectory.dir("shots/android").get().asFile.absolutePath)
            it.maxHeapSize = "768m"
            it.setForkEvery(1)
            it.maxParallelForks = 1
            it.testLogging { exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL }
        }
    }
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
}

dependencies {
    implementation(project(":core"))
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.activity:activity-compose:1.13.1")
    implementation("androidx.core:core-ktx:1.20.0")
    testImplementation("io.github.dokar3:quickjs-kt-jvm:1.1.4")
    testImplementation("junit:junit:4.13.2")
    testImplementation("org.robolectric:robolectric:4.18.1")
    testImplementation(platform("androidx.compose:compose-bom:2026.12.00"))
    testImplementation("androidx.compose.ui:ui-test-junit4")
    debugImplementation("androidx.compose.ui:ui-test-manifest")
}

// As in core: on the PC the script engine comes from quickjs-kt-jvm.
configurations.matching { it.name.endsWith("UnitTestRuntimeClasspath") }.configureEach { exclude(group = "io.github.dokar3", module = "quickjs-kt-android") }

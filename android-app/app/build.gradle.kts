import java.security.MessageDigest
import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

// The release key comes from keystore.properties on this computer, or from
// environment variables on GitHub Actions. Without either, the release build
// falls back to the debug key so the project still builds.
val keystoreProps = Properties().apply {
    val file = rootProject.file("keystore.properties")
    if (file.exists()) file.inputStream().use { load(it) }
}
fun signingValue(name: String): String? =
    (keystoreProps.getProperty(name) ?: System.getenv("SIGNING_" + name.uppercase()))?.takeIf { it.isNotBlank() }

val releaseStoreFile = signingValue("storeFile")

// On GitHub Actions a tag like v1.2.3 sets the version: versionName 1.2.3 and
// versionCode 10203. Android only installs an update with a higher versionCode,
// so the in-app updater depends on this. Local builds use the defaults below.
val tagVersion = System.getenv("GITHUB_REF_NAME")
    ?.let { Regex("""^v(\d+)\.(\d+)\.(\d+)$""").matchEntire(it) }
    ?.destructured?.let { (major, minor, patch) -> Triple(major.toInt(), minor.toInt(), patch.toInt()) }

android {
    namespace = "com.sanekxarcs.fixerrors"
    compileSdk = 37

    defaultConfig {
        applicationId = "com.sanekxarcs.fixerrors"
        minSdk = 26
        targetSdk = 34
        versionCode = tagVersion?.let { (major, minor, patch) -> major * 10000 + minor * 100 + patch } ?: 10801
        versionName = tagVersion?.let { (major, minor, patch) -> "$major.$minor.$patch" } ?: "1.8.1"
    }

    signingConfigs {
        if (releaseStoreFile != null) {
            create("release") {
                storeFile = rootProject.file(releaseStoreFile)
                storePassword = signingValue("storePassword")
                keyAlias = signingValue("keyAlias")
                keyPassword = signingValue("keyPassword") ?: signingValue("storePassword")
                storeType = "pkcs12"
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.findByName("release") ?: signingConfigs.getByName("debug")
        }
    }

    // TinyASR's library is built separately, on GitHub Actions too. It is GPL: see LICENSING.md.
    sourceSets["main"].jniLibs.directories.add(rootProject.file("tinyasr-jni/out").path)

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildFeatures {
        compose = true
        buildConfig = true
    }
    testOptions {
        unitTests {
            isIncludeAndroidResources = true
            all {
                // Robolectric cannot load its files from a user folder with a space in
                // its name. There it gets the temp folder, whose short name has none.
                if (' ' in System.getProperty("user.home")) {
                    it.systemProperty("user.home", File(System.getProperty("java.io.tmpdir"), "robolectric").path)
                }
                // The README screenshots are drawn only on request: -Pscreenshots
                if (project.hasProperty("screenshots")) {
                    it.systemProperty("roborazzi.test.record", "true")
                    it.outputs.upToDateWhen { false }
                    // Or name the folder: -Pscreenshots=C:/robolectric
                    (project.property("screenshots") as String).takeIf { home -> home.isNotBlank() }
                        ?.let { home -> it.systemProperty("user.home", home) }
                } else {
                    it.exclude("**/Screenshots*")
                }
            }
        }
    }
    lint {
        abortOnError = false
        checkReleaseBuilds = false
    }
}

// The offline speech recognition is big, so it is packed for 64-bit phones only (and for the
// emulator in debug builds). The app itself still runs on the others.
androidComponents.onVariants { variant ->
    val without = listOf("armeabi-v7a", "x86") + if (variant.buildType == "release") listOf("x86_64") else emptyList()
    for (abi in without) for (library in listOf("libsherpa-onnx-*", "libonnxruntime", "libtinyasr_jni")) {
        variant.packaging.jniLibs.excludes.add("lib/$abi/$library.so")
    }
    // For C and C++ programs; the app uses the JNI library.
    variant.packaging.jniLibs.excludes.addAll("**/libsherpa-onnx-c-api.so", "**/libsherpa-onnx-cxx-api.so")
}

val sherpaOnnx = "com.k2fsa:sherpa-onnx:2.0.4@aar"
val sherpaOnnxSha256 = "1a0408dd0b315e20c2f7a340476c56e5581e923f44e0dc38e9f7750640905efc"
val checkSherpaOnnx = tasks.register("checkSherpaOnnx") {
    description = "Makes sure the downloaded speech recognition library is the one this app was tested with."
    val library = files(configurations.detachedConfiguration(project.dependencies.create(sherpaOnnx)))
    val expected = sherpaOnnxSha256
    inputs.files(library)
    doLast {
        val digest = MessageDigest.getInstance("SHA-256")
        library.singleFile.inputStream().use { input ->
            val buffer = ByteArray(1 shl 16)
            while (true) {
                val read = input.read(buffer)
                if (read < 0) break
                digest.update(buffer, 0, read)
            }
        }
        val actual = digest.digest().joinToString("") { "%02x".format(it) }
        check(actual == expected) { "sherpa-onnx has an unexpected checksum: $actual" }
    }
}
tasks.named("preBuild") { dependsOn(checkSherpaOnnx) }

dependencies {
    implementation(sherpaOnnx)
    implementation(platform("androidx.compose:compose-bom:2026.09.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-core")
    implementation("androidx.activity:activity-compose:1.13.0")
    implementation("androidx.core:core-ktx:1.19.1")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.11.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.11.0")

    testImplementation("junit:junit:4.13.2")
    // The real JSON classes: the ones in the Android stubs only throw.
    testImplementation("org.json:json:20250517")
    // For ServiceTest.kt, and Screenshots.kt, which draws the README screenshots.
    testImplementation("org.robolectric:robolectric:4.18.1")
    testImplementation("io.github.takahirom.roborazzi:roborazzi:1.79.0")
    testImplementation("androidx.test:core:1.7.0")
    testImplementation("androidx.compose.ui:ui-test-junit4")
    debugImplementation("androidx.compose.ui:ui-test-manifest")
}

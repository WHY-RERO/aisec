import java.util.Properties

plugins {
    id("com.android.application") version "8.7.3"
    id("org.jetbrains.kotlin.android") version "2.0.21"
    id("org.jetbrains.kotlin.plugin.compose") version "2.0.21"
}

val releaseProperties = Properties().apply {
    val file = File(System.getProperty("user.home"), "aisec-release/android-keystore.properties")
    if (file.exists()) file.inputStream().use { load(it) }
}

android {
    namespace = "dev.aisec.mobile"
    compileSdk = 35
    defaultConfig {
        applicationId = "dev.aisec.mobile"
        minSdk = 29
        targetSdk = 35
        versionCode = (findProperty("aisecBuild") as String?)?.toInt() ?: 10
        versionName = (findProperty("aisecVersion") as String?) ?: "0.5.2"
        ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a") }
    }
    signingConfigs {
        if (!releaseProperties.isEmpty) create("release") {
            storeFile = File(releaseProperties.getProperty("storeFile"))
            storePassword = releaseProperties.getProperty("password")
            keyAlias = releaseProperties.getProperty("alias")
            keyPassword = releaseProperties.getProperty("password")
        }
    }
    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
            signingConfig = signingConfigs.findByName("release")
        }
    }
    buildFeatures { compose = true }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlinOptions { jvmTarget = "17" }
}
dependencies {
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.compose.material3:material3:1.3.1")
    implementation("androidx.compose.material:material-icons-extended:1.7.5")
    implementation("androidx.core:core-ktx:1.13.1")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("com.google.android.gms:play-services-code-scanner:16.1.0")
    implementation("io.getstream:stream-webrtc-android:1.3.10")
    implementation("io.getstream:stream-webrtc-android-ui:1.3.10")
}

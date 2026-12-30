plugins { id("com.android.application") }

android {
    namespace = "design.dotterel.firstdraft.pocket"
    compileSdk = 35
    ndkVersion = "27.2.12479018"
    sourceSets["main"].jniLibs.srcDir(layout.buildDirectory.dir("studio-jni"))
    buildFeatures { buildConfig = true }

    defaultConfig {
        // Keep the installed app identity so existing libraries and pairings survive updates.
        applicationId = "design.dotterel.marginmix.pocketstudio"
        minSdk = 28
        targetSdk = 35
        testInstrumentationRunner = "design.dotterel.firstdraft.pocket.OutputSmokeTest"
        versionCode = 42
        versionName = "0.32.0"
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    implementation("com.journeyapps:zxing-android-embedded:4.3.0")
    implementation("androidx.activity:activity:1.10.1")
    implementation("androidx.core:core:1.15.0")
    implementation("androidx.fragment:fragment:1.8.9")
    testImplementation("junit:junit:4.13.2")
}

// Invoke clang directly so Windows checkout paths containing spaces work with the NDK.
val host = when {
    System.getProperty("os.name").startsWith("Windows") -> "windows-x86_64"
    System.getProperty("os.name").startsWith("Mac") -> "darwin-x86_64"
    else -> "linux-x86_64"
}
val compiler = androidComponents.sdkComponents.ndkDirectory.map {
    it.file("toolchains/llvm/prebuilt/$host/bin/clang" + if(host.startsWith("windows")) ".exe" else "")
}
mapOf("arm64-v8a" to "aarch64", "armeabi-v7a" to "armv7a", "x86" to "i686", "x86_64" to "x86_64").forEach { (abi,arch) ->
    val native = tasks.register<Exec>("compileStudio_$arch") {
        val src = file("src/main/cpp/output.c")
        val lib = layout.buildDirectory.file("studio-jni/$abi/libstudio.so").get().asFile
        inputs.file(src)
        inputs.property("ndk", android.ndkVersion!!)
        outputs.file(lib)
        doFirst { lib.parentFile.mkdirs() }
        commandLine(compiler.get().asFile.absolutePath, "--target=" + arch + "-linux-android" +
            (if(arch=="armv7a") "eabi" else "") + "28", "-O2", "-fPIC", "-shared",
            "-Wl,-z,max-page-size=16384", src.absolutePath, "-laaudio", "-o", lib.absolutePath)
    }
    tasks.named("preBuild").configure { dependsOn(native) }
}

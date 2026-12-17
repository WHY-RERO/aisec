package dev.aisec.mobile

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import android.util.Base64
import androidx.core.content.FileProvider
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.net.URI
import java.security.KeyFactory
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.X509EncodedKeySpec
import javax.net.ssl.HttpsURLConnection

private const val UPDATE_KEY =
    "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEeoRS2pY3hvGh0/4QEwAcux/nc92PX7HBHpGfqvksyGWmaduVDYGI9hCQXPQ4BObUH2NzAUQiTVyVZ9dHi3EQJQ=="
private const val MAX_APK = 200L * 1024 * 1024

internal class AppUpdate(val version: String, val build: Long, val url: String, val size: Long, val sha256: String, val notes: String)

internal class UpdateRejected(message: String) : Exception(message)

internal fun installedBuild(context: Context): Long =
    context.packageManager.getPackageInfo(context.packageName, 0).longVersionCode

private fun get(url: URI, limit: Int): ByteArray {
    val connection = url.toURL().openConnection() as HttpsURLConnection
    try {
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 10_000
        connection.readTimeout = 10_000
        if (connection.responseCode != 200) throw IOException("HTTP ${connection.responseCode}")
        return connection.inputStream.use { it.readBytesLimited(limit) } ?: throw IOException("Yanıt çok büyük")
    } finally { connection.disconnect() }
}

internal fun fetchUpdate(current: Long): AppUpdate? {
    val service = URI(SERVICE)
    val manifest = get(service.resolve("/updates/android.json"), 64 * 1024)
    val signature = get(service.resolve("/updates/android.json.sig"), 4096).toString(Charsets.UTF_8).trim()
    val key = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(Base64.decode(UPDATE_KEY, Base64.NO_WRAP)))
    val valid = try {
        Signature.getInstance("SHA256withECDSA").run {
            initVerify(key)
            update(manifest)
            verify(Base64.decode(signature, Base64.NO_WRAP))
        }
    } catch (_: IllegalArgumentException) { false } catch (_: java.security.SignatureException) { false }
    if (!valid) throw UpdateRejected("Güncelleme imzası geçersiz.")
    val json = JSONObject(manifest.toString(Charsets.UTF_8))
    val url = json.getString("url")
    val target = try { URI(url) } catch (_: java.net.URISyntaxException) { null }
    val size = json.getLong("size")
    val hash = json.getString("sha256")
    if (json.getString("platform") != "android" || target?.scheme != "https" || target.host != service.host ||
        size !in 1..MAX_APK || hash.length != 64) throw UpdateRejected("Güncelleme bilgisi geçersiz.")
    val build = json.getLong("build")
    return if (build > current) AppUpdate(json.getString("version"), build, url, size, hash, json.optString("notes")) else null
}

internal fun downloadUpdate(context: Context, update: AppUpdate, progress: (Float) -> Unit): File {
    val folder = File(context.cacheDir, "updates").apply { mkdirs() }
    folder.listFiles()?.forEach { it.delete() }
    val target = File(folder, "aisec-${update.build}.apk")
    val connection = URI(update.url).toURL().openConnection() as HttpsURLConnection
    try {
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 10_000
        connection.readTimeout = 30_000
        if (connection.responseCode != 200) throw IOException("HTTP ${connection.responseCode}")
        val digest = MessageDigest.getInstance("SHA-256")
        var total = 0L
        connection.inputStream.use { input ->
            target.outputStream().use { output ->
                val buffer = ByteArray(64 * 1024)
                while (true) {
                    val n = input.read(buffer)
                    if (n == -1) break
                    total += n
                    if (total > update.size) throw UpdateRejected("Dosya beklenenden büyük.")
                    digest.update(buffer, 0, n)
                    output.write(buffer, 0, n)
                    progress(total.toFloat() / update.size)
                }
            }
        }
        val hash = digest.digest().joinToString("") { "%02X".format(it) }
        if (total != update.size || !hash.equals(update.sha256, ignoreCase = true)) throw UpdateRejected("İndirilen dosya doğrulanamadı.")
    } catch (e: Exception) {
        target.delete()
        throw e
    } finally { connection.disconnect() }
    val info = context.packageManager.getPackageArchiveInfo(target.path, 0)
    if (info?.packageName != context.packageName || info.longVersionCode != update.build) {
        target.delete()
        throw UpdateRejected("Paket bu uygulamaya ait değil.")
    }
    return target
}

internal fun canInstall(context: Context) = context.packageManager.canRequestPackageInstalls()

internal fun installPermissionIntent(context: Context) =
    Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + context.packageName))

internal fun installIntent(context: Context, apk: File): Intent =
    Intent(Intent.ACTION_VIEW).apply {
        setDataAndType(FileProvider.getUriForFile(context, context.packageName + ".files", apk),
            "application/vnd.android.package-archive")
        addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
    }

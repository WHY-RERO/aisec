package dev.aisec.mobile

import java.io.IOException
import java.io.InputStream
import java.net.URI
import java.security.MessageDigest
import javax.net.ssl.HttpsURLConnection

internal const val SERVICE = "https://baglanti.evacore-ai.com"
internal const val PAIRING_LINK = "aisec://pair/"

internal fun pairingRoom(code: String): String =
    MessageDigest.getInstance("SHA-256").digest("AISEC-RID-1.$code".toByteArray(Charsets.US_ASCII))
        .take(16).joinToString("") { "%02X".format(it) }

internal fun InputStream.readLimited(limit: Int): String? = readBytesLimited(limit)?.toString(Charsets.UTF_8)

internal fun InputStream.readBytesLimited(limit: Int): ByteArray? {
    val buffer = ByteArray(limit + 1)
    var read = 0
    while (read < buffer.size) {
        val n = read(buffer, read, buffer.size - read)
        if (n == -1) break
        read += n
    }
    return if (read > limit) null else buffer.copyOf(read)
}

private fun openSlot(service: URI, code: String, slot: String): HttpsURLConnection =
    (service.resolve("/v1/pair/${pairingRoom(code)}/$slot").toURL().openConnection() as HttpsURLConnection).apply {
        instanceFollowRedirects = false
        connectTimeout = 10_000
        readTimeout = 10_000
    }

internal fun readSlot(service: URI, code: String, slot: String): String? {
    val connection = openSlot(service, code, slot)
    try {
        return when (connection.responseCode) {
            200 -> connection.inputStream.use { it.readLimited(64 * 1024) } ?: throw IOException("Yanıt çok büyük")
            404 -> null
            else -> throw IOException("HTTP ${connection.responseCode}")
        }
    } finally { connection.disconnect() }
}

internal fun writeSlot(service: URI, code: String, slot: String, message: String) {
    val body = message.toByteArray(Charsets.UTF_8)
    val connection = openSlot(service, code, slot)
    try {
        connection.requestMethod = "PUT"
        connection.doOutput = true
        connection.setFixedLengthStreamingMode(body.size)
        connection.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
        connection.outputStream.use { it.write(body) }
        if (connection.responseCode !in 200..299) throw IOException("HTTP ${connection.responseCode}")
    } finally { connection.disconnect() }
}

internal fun ringBell(service: URI, room: String, message: String) {
    val body = message.toByteArray(Charsets.UTF_8)
    val connection = service.resolve("/v1/bell/$room").toURL().openConnection() as HttpsURLConnection
    try {
        connection.instanceFollowRedirects = false
        connection.connectTimeout = 10_000
        connection.readTimeout = 10_000
        connection.requestMethod = "PUT"
        connection.doOutput = true
        connection.setFixedLengthStreamingMode(body.size)
        connection.setRequestProperty("Content-Type", "text/plain; charset=utf-8")
        connection.outputStream.use { it.write(body) }
        if (connection.responseCode !in 200..299) throw IOException("HTTP ${connection.responseCode}")
    } finally { connection.disconnect() }
}

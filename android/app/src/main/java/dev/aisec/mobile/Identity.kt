package dev.aisec.mobile

import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import org.json.JSONException
import org.json.JSONObject
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.Signature
import java.security.spec.ECGenParameterSpec
import java.security.spec.X509EncodedKeySpec

internal const val KEY_ALIAS = "aisec-pairing-identity-v1"

internal fun b64(bytes: ByteArray): String = Base64.encodeToString(bytes, Base64.NO_WRAP)
internal fun unb64(text: String): ByteArray = Base64.decode(text, Base64.NO_WRAP)
internal fun hexOf(bytes: ByteArray): String = bytes.joinToString("") { "%02X".format(it) }
internal fun sha256(bytes: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").digest(bytes)

@Synchronized
internal fun phoneKey(alias: String = KEY_ALIAS, create: Boolean = false): KeyStore.PrivateKeyEntry {
    val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
    if (!store.containsAlias(alias)) {
        if (!create) throw java.security.InvalidKeyException("Telefon kimliği bulunamadı.")
        val spec = KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_SIGN)
            .setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1"))
            .setDigests(KeyProperties.DIGEST_SHA256).build()
        KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
            initialize(spec)
            generateKeyPair()
        }
    }
    return store.getEntry(alias, null) as KeyStore.PrivateKeyEntry
}

internal fun phoneFingerprint(alias: String): String = hexOf(sha256(phoneKey(alias).certificate.publicKey.encoded))

internal fun seal(alias: String, context: String, payload: JSONObject): String {
    val body = b64(payload.toString().toByteArray(Charsets.UTF_8))
    val signature = Signature.getInstance("SHA256withECDSA").run {
        initSign(phoneKey(alias).privateKey)
        update("$context.$body".toByteArray(Charsets.US_ASCII))
        sign()
    }
    return "$body.${b64(signature)}"
}

internal fun openSealed(message: String, context: String, publicKey: ByteArray): JSONObject? {
    val parts = message.trim().split('.')
    if (parts.size != 2) return null
    return try {
        val key = KeyFactory.getInstance("EC").generatePublic(X509EncodedKeySpec(publicKey))
        val valid = Signature.getInstance("SHA256withECDSA").run {
            initVerify(key)
            update("$context.${parts[0]}".toByteArray(Charsets.US_ASCII))
            verify(unb64(parts[1]))
        }
        if (valid) JSONObject(String(unb64(parts[0]), Charsets.UTF_8)) else null
    } catch (_: GeneralSecurityException) { null }
    catch (_: IllegalArgumentException) { null }
    catch (_: JSONException) { null }
}

internal fun bellRoom(computerFingerprint: String): String =
    hexOf(sha256("AISEC-BELL-1.$computerFingerprint".toByteArray(Charsets.US_ASCII))).take(32)


internal fun forgetPairKey(alias: String) {
    if (!alias.startsWith("aisec-grant-")) return
    val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
    store.deleteEntry(alias)
}

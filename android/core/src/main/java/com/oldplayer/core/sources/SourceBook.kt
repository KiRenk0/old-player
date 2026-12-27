package com.oldplayer.core.sources

import com.oldplayer.core.t
import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import com.oldplayer.core.Settings
import com.oldplayer.core.audio.Decoder
import com.oldplayer.core.audio.DecoderException
import com.oldplayer.core.library.Track
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.GeneralSecurityException
import java.security.KeyStore
import java.util.UUID
import java.util.concurrent.atomic.AtomicBoolean
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/** Encrypts passwords with a key that never leaves the phone's key store. */
internal object Secrets {
    private const val NAME = "sources"
    private fun key(): SecretKey {
        val store = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (store.getKey(NAME, null) as? SecretKey)?.let { return it }
        return KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore").apply {
            init(KeyGenParameterSpec.Builder(NAME, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build())
        }.generateKey()
    }

    fun hide(text: String): String {
        if (text.isEmpty()) return ""
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
        return Base64.encodeToString(c.iv + c.doFinal(text.toByteArray()), Base64.NO_WRAP)
    }

    /** Empty when the key is gone; the server will then ask for the right password in its own words. */
    fun show(hidden: String): String {
        if (hidden.isEmpty()) return ""
        return try {
            val b = Base64.decode(hidden, Base64.NO_WRAP)
            Cipher.getInstance("AES/GCM/NoPadding").run { init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, b, 0, 12)); String(doFinal(b, 12, b.size - 12)) }
        } catch (_: GeneralSecurityException) { "" } catch (_: IllegalArgumentException) { "" }
    }
}

/** The connections the user has set up, and the one open client for each. */
class SourceBook(context: Context, private val settings: Settings) {
    val cache = File(context.cacheDir, "songs")
    private val open = HashMap<String, MediaSource>()
    @Volatile var all: List<SourceConfig> = read(); private set

    private fun read() = JSONArray(settings.sources).let { a -> (0 until a.length()).map { a.getJSONObject(it) } }.mapNotNull { o ->
        SourceConfig(o.getString("id"), SourceKind.entries.firstOrNull { it.name == o.getString("kind") } ?: return@mapNotNull null, o.getString("name"), o.getString("address"), o.getString("user"), o.getString("secret"))
    }

    private fun save(list: List<SourceConfig>) {
        settings.sources = JSONArray(list.map { JSONObject(mapOf("id" to it.id, "kind" to it.kind.name, "name" to it.name, "address" to it.address, "user" to it.user, "secret" to it.secret)) }).toString()
        all = list
    }

    private fun create(c: SourceConfig, password: String): MediaSource = when (c.kind) {
        SourceKind.WebDav -> WebDavSource(c, password, cache)
        SourceKind.Subsonic -> SubsonicSource(c, password, cache)
        SourceKind.Smb -> SmbSource(c, password)
        SourceKind.Jellyfin, SourceKind.Emby -> JellyfinSource(c, password, cache)
        SourceKind.Sftp -> SftpSource(c)
        SourceKind.Ftp -> throw DecoderException(t("Android 版暂未启用直连 FTP，请使用 WebDAV / Jellyfin / SMB", "Direct FTP is not enabled on Android yet; use WebDAV / Jellyfin / SMB"))
    }

    /** Tries the connection and keeps it if it works. Blocks; throws with a readable message. */
    fun add(kind: SourceKind, name: String, address: String, user: String, password: String): SourceConfig {
        val host = address.trim().replace('\\', '/').substringAfter("//").substringBefore('/')
        val c = SourceConfig(UUID.randomUUID().toString().take(8), kind, name.trim().ifEmpty { host }, address.trim(), user.trim(), "")
        create(c, password).use { it.test() }
        return c.copy(secret = Secrets.hide(password)).also { save(all + it) }
    }

    fun remove(id: String) {
        save(all.filter { it.id != id })
        synchronized(open) { open.remove(id) }?.let { gone -> Net.pool.execute { gone.close() } }
    }

    fun source(id: String): MediaSource = synchronized(open) {
        open.getOrPut(id) { (all.firstOrNull { it.id == id } ?: throw DecoderException(t("这个网络曲库已被移除", "This network library has been removed"))).let { create(it, Secrets.show(it.secret)) } }
    }

    fun decoder(uri: String, cancelled: AtomicBoolean = AtomicBoolean()): Decoder {
        val (id, path) = SourceUri.parse(uri)
        return Decoder.open(source(id).open(path, cancelled), Track.nameOf(uri))
    }

    fun trimCache() = RangeStream.trim(cache, settings.cacheLimitMb * 1024L * 1024)
}

package com.oldplayer.core.sources

import com.oldplayer.core.t
import com.hierynomus.msdtyp.AccessMask
import com.hierynomus.mserref.NtStatus
import com.hierynomus.msfscc.FileAttributes
import com.hierynomus.msfscc.fileinformation.FileStandardInformation
import com.hierynomus.mssmb2.SMB2CreateDisposition
import com.hierynomus.mssmb2.SMB2ShareAccess
import com.hierynomus.mssmb2.SMBApiException
import com.hierynomus.smbj.SMBClient
import com.hierynomus.smbj.SmbConfig
import com.hierynomus.smbj.auth.AuthenticationContext
import com.hierynomus.smbj.share.DiskShare
import com.oldplayer.core.audio.ByteSource
import java.io.IOException
import java.util.EnumSet
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/** A Windows or NAS share: smb://server/share/folder, or the same with backslashes. */
class SmbSource(private val config: SourceConfig, private val password: String, read: TagReader = TAGS) : FolderSource(config.id, read) {
    private val parts = config.address.trim().replace('\\', '/').removePrefix("smb:").split('/').filter { it.isNotEmpty() }
    private val folder: String
    private val client = SMBClient(SmbConfig.builder().withTimeout(15, TimeUnit.SECONDS).withSoTimeout(60, TimeUnit.SECONDS).withDfsEnabled(true).build())
    private var share: DiskShare? = null

    init {
        if (parts.size < 2) throw RefusedException(t("地址要写成 smb://服务器/共享名，后面可以再加文件夹", "Write the address as smb://server/share, optionally followed by a folder"))
        folder = parts.drop(2).joinToString("\\")
    }

    /** One connection for everything, made again after it was lost. */
    @Synchronized private fun share(): DiskShare {
        share?.let { if (it.isConnected && it.treeConnect.session.connection.isConnected) return it }
        val host = parts[0].substringBefore(':')
        val connection = client.connect(host, parts[0].substringAfter(':', "445").toIntOrNull() ?: 445)
        val who = if (config.user.isEmpty()) AuthenticationContext.guest()
            else AuthenticationContext(config.user.substringAfter('\\'), password.toCharArray(), config.user.substringBefore('\\', "").ifEmpty { null })
        return (connection.authenticate(who).connectShare(parts[1]) as? DiskShare ?: throw RefusedException(t("“${parts[1]}”不是文件共享", "“${parts[1]}” is not a file share"))).also { share = it }
    }

    private fun full(path: String) = listOf(folder, path.replace('/', '\\')).filter { it.isNotEmpty() }.joinToString("\\")

    /** The library throws its own unchecked errors; everyone else here expects an IOException. */
    private fun <T> plainly(work: () -> T): T = try { work() } catch (e: SMBApiException) {
        throw when (e.status) {
            NtStatus.STATUS_LOGON_FAILURE, NtStatus.STATUS_ACCESS_DENIED -> RefusedException(t("用户名或密码不正确，或没有访问权限", "Wrong user name or password, or no permission"))
            NtStatus.STATUS_BAD_NETWORK_NAME -> RefusedException(t("服务器上没有共享“${parts[1]}”", "The server has no share “${parts[1]}”"))
            NtStatus.STATUS_OBJECT_NAME_NOT_FOUND, NtStatus.STATUS_OBJECT_PATH_NOT_FOUND, NtStatus.STATUS_NO_SUCH_FILE -> RefusedException(t("服务器上找不到这个地址或文件", "The server does not have this address or file"))
            else -> IOException(t("服务器返回错误 ${e.status}", "The server returned error ${e.status}"), e)
        }
    } catch (e: IOException) { throw e } catch (e: RuntimeException) { throw IOException(t("连接服务器失败：${e.cause?.message ?: e.message}", "Cannot reach the server: ${e.cause?.message ?: e.message}"), e) }

    override fun list(path: String) = plainly {
        share().list(full(path)).filter { it.fileName != "." && it.fileName != ".." }.map {
            RemoteEntry(if (path.isEmpty()) it.fileName else "$path/${it.fileName}", it.fileAttributes and FileAttributes.FILE_ATTRIBUTE_DIRECTORY.value != 0L, it.endOfFile, it.lastWriteTime.toEpochMillis())
        }
    }

    private fun file(path: String) = share().openFile(full(path), EnumSet.of(AccessMask.GENERIC_READ), null, SMB2ShareAccess.ALL, SMB2CreateDisposition.FILE_OPEN, null)

    override fun peek(path: String, cancelled: AtomicBoolean) = open(path, cancelled)
    override fun open(path: String, cancelled: AtomicBoolean): ByteSource = SmbStream(path, cancelled)

    override fun fetch(path: String): ByteArray? = try {
        SmbStream(path, AtomicBoolean()).use { s ->
            if (s.length() > 32_000_000) null else ByteArray(s.length().toInt()).also { all ->
                val piece = ByteArray(65536)
                var at = 0
                while (at < all.size) { val n = s.read(piece, minOf(piece.size, all.size - at)); if (n <= 0) break; piece.copyInto(all, at, 0, n); at += n }
            }
        }
    } catch (_: RefusedException) { null }

    override fun close() { try { client.close() } catch (_: Exception) { } }

    /** Reads one block ahead, because every request to a server costs a round trip. */
    private inner class SmbStream(path: String, private val cancelled: AtomicBoolean) : ByteSource {
        private val file = Net.await(Net.pool.submit<com.hierynomus.smbj.share.File> { plainly { file(path) } }, cancelled::get)
        private val size = Net.await(Net.pool.submit<Long> { plainly { file.getFileInformation(FileStandardInformation::class.java).endOfFile } }, cancelled::get)
        private val blocks = LinkedHashMap<Long, Future<ByteArray>>()
        private var position = 0L

        private fun need(block: Long) = blocks.remove(block)?.takeUnless { it.isDone && failed(it) } ?: Net.pool.submit<ByteArray> { plainly { load(block) } }
        private fun failed(f: Future<*>) = try { f.get(); false } catch (_: Exception) { true }

        private fun load(block: Long): ByteArray {
            val from = block * BLOCK
            val data = ByteArray(minOf(BLOCK.toLong(), size - from).toInt())
            var n = 0
            while (n < data.size) { val k = file.read(data, from + n, n, data.size - n); if (k <= 0) throw IOException(t("连接中断", "The connection broke off")); n += k }
            return data
        }

        override fun length() = size
        override fun seek(offset: Long, whence: Int): Long {
            val to = when (whence) { 0 -> offset; 1 -> position + offset; else -> size + offset }
            if (to < 0) throw IOException(t("位置无效", "Invalid position"))
            position = to
            return to
        }

        override fun read(buffer: ByteArray, size: Int): Int {
            if (position >= this.size || size <= 0) return 0
            val block = position / BLOCK
            for (b in block..minOf(block + 1, (this.size - 1) / BLOCK)) blocks[b] = need(b)
            while (blocks.size > 6) blocks.remove(blocks.keys.first())
            val data = Net.await(blocks[block]!!, cancelled::get)
            val from = (position - block * BLOCK).toInt()
            val n = minOf(size, data.size - from)
            data.copyInto(buffer, 0, from, from + n)
            position += n
            return n
        }

        override fun close() { Net.pool.execute { try { file.close() } catch (_: Exception) { } } }
    }

    private companion object { const val BLOCK = 256 * 1024 }
}

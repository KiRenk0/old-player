package com.oldplayer.core

import com.oldplayer.core.sources.*
import org.junit.Assert.*
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.random.Random

/**
 * Needs a share that shows a local folder, so it only runs when told where both are:
 * OLDPLAYER_SMB="smb://server:port/share|user|password|local folder"
 */
class SmbTest {
    private val setup = System.getenv("OLDPLAYER_SMB")?.split('|')

    @Test fun readsTheSameBytesAsTheFolder() {
        assumeTrue(setup != null)
        val (address, user, word, folder) = setup!!
        SmbSource(SourceConfig("t", SourceKind.Smb, "t", address, user, ""), word) { stream, track, _ -> stream.use { it.read(ByteArray(10), 10) }; track }.use { source ->
            source.test()
            val files = File(folder).walk().filter { it.isFile }.map { it.relativeTo(File(folder)).invariantSeparatorsPath }.toList()
            for (path in files) {
                val real = File(folder, path).readBytes()
                source.open(path).use { s ->
                    assertEquals(path, real.size.toLong(), s.length())
                    val buffer = ByteArray(70_000)
                    for (at in listOf(0, real.size / 2, Random(1).nextInt(real.size), maxOf(0, real.size - 1000))) {
                        s.seek(at.toLong(), 0)
                        val n = s.read(buffer, buffer.size)
                        assertTrue("$path at $at", n > 0 && buffer.copyOf(n).contentEquals(real.copyOfRange(at, at + n)))
                    }
                }
            }
            val found = HashMap<String, com.oldplayer.core.library.Track?>()
            source.walk(emptyMap(), AtomicBoolean()) { uri, t -> found[uri] = t }
            assertTrue(found.isNotEmpty())
            assertTrue("songs without size: " + found.values.count { it!!.size == 0L }, found.values.all { it!!.size > 0 })
            source.walk(found.mapValues { it.value!!.size to it.value!!.modifiedAt }, AtomicBoolean()) { uri, t -> assertNull(uri, t) }
        }
    }
}

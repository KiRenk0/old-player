package com.oldplayer.core.sources

import java.security.SecureRandom

/** Pairing code and token gate for LAN remote control and optional library sharing. */
class LanAuth(fixedCode: String? = null) {
    private val rng = SecureRandom()
    private val tokens = HashSet<String>()
    var pairCode: String = fixedCode ?: nextCode(); private set
    var shareLibrary: Boolean = false

    fun rotateCode(): String = nextCode().also { pairCode = it }

    fun tryPair(code: String?): String? {
        if (code.isNullOrBlank() || code.trim() != pairCode) return null
        val bytes = ByteArray(24).also(rng::nextBytes)
        val tok = bytes.joinToString("") { "%02x".format(it) }
        synchronized(tokens) { tokens.add(tok) }
        return tok
    }

    fun validateToken(token: String?): Boolean {
        if (token.isNullOrEmpty()) return false
        return synchronized(tokens) { token in tokens }
    }

    fun revokeAll() = synchronized(tokens) { tokens.clear() }

    fun isRouteAllowed(path: String): Boolean {
        val low = path.lowercase()
        if (low.startsWith("/api/library") || low.startsWith("/api/stream/") || low.startsWith("/api/cover/")) {
            return shareLibrary
        }
        return true
    }

    private fun nextCode(): String = (100000 + rng.nextInt(900000)).toString()
}

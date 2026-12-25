package com.oldplayer.core.visuals

/** Wraps user/plugin GLSL fragment shader bodies into safe desktop GLSL 330 or ES 300 programs. */
object CustomShader {
    const val MAX_LENGTH = 32_768

    private const val COMMON = """
in vec2 vUv;
out vec4 fragColor;
uniform sampler2D uAudio;
uniform vec2 uRes;
uniform float uTime;
uniform vec4 uBand;
uniform float uBeat;
"""

    fun wrapDesktop(body: String) = wrap("#version 330 core", body)
    fun wrapEs(body: String) = wrap("#version 300 es\nprecision highp float;\nprecision highp sampler2D;", body)

    private fun wrap(version: String, body: String): String {
        val src = body.trim()
        return if (src.contains("void main(")) "$version\n$COMMON\n$src\n"
        else "$version\n$COMMON\n$src\nvoid main() { mainImage(fragColor, vUv); }\n"
    }
}

package com.oldplayer.core.plugins

import com.oldplayer.core.t
import com.oldplayer.core.visuals.VizBook
import com.oldplayer.core.visuals.VizPreset
import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.util.zip.ZipInputStream
import kotlin.math.abs

/** Something is wrong with a plugin; the message is for the user. */
class PluginException(message: String) : IOException(message)

/** A text in both languages, because the language can change while the player runs. */
class Named(private val zh: String, private val en: String) { override fun toString() = t(zh, en) }

/** [kind] is text, secret or switch; [default] a String, or a Boolean for a switch. */
class PluginSetting(val id: String, val name: Named, val kind: String, val default: Any)
class EqPreset(val id: String, val name: Named, val gains: DoubleArray)
class SkinTheme(val id: String, val name: Named, val base: String, val accent: String, val frame: String, val paneBack: String, val paneText: String, val paneDim: String, val barBack: String)
data class PluginLibraryQuery(val artist: String = "", val album: String = "", val genre: String = "", val title: String = "", val minRating: Int = 0, val minYear: Int = 0, val maxYear: Int = 0, val limit: Int = 200)

/** A checked plugin.json. docs/plugins.md describes the format; PluginManifest.cs reads the same. */
class PluginManifest private constructor(
    val id: String, val name: Named, val version: String, val author: String, val about: Named, val hosts: List<String>,
    val settings: List<PluginSetting>, val eqPresets: List<EqPreset>, val effects: List<VizPreset>,
    val permissions: List<String> = emptyList(), val themes: List<SkinTheme> = emptyList(),
) {
    companion object {
        /** The version of the interface, raised only when old plugins would stop working. */
        const val API = 1
        /** In [hosts]: any address, without encryption too. */
        const val ANYWHERE = "*"
        private const val LARGEST_FILE = 2_000_000
        private val idShape = Regex("[a-z][a-z0-9-]{1,39}")
        private val hostShape = Regex("[a-z0-9]([a-z0-9.-]*[a-z0-9])?")
        private val colourShape = Regex("#[0-9a-fA-F]{6}")

        fun parse(json: String): PluginManifest {
            try {
                val root = JSONObject(json.trimStart('\uFEFF'))
                val api = root.opt("api") as? Number ?: throw bad(t("缺少 api", "api is missing"))
                if (api.toDouble() != API.toDouble()) throw PluginException(if (api.toDouble() > API) t("这个插件需要更新版本的播放器", "This plugin needs a newer version of the player") else t("这个插件的接口版本已不受支持", "The plugin's interface version is no longer supported"))
                val id = id(root, "plugin.json")
                val name = name(root, "plugin.json")
                val about = text(root, "about", 1000)
                return PluginManifest(id, name, text(root, "version", 40).ifEmpty { throw bad(t("缺少 version", "version is missing")) }, text(root, "author", 100), Named(about, text(root, "aboutEn", 1000).ifEmpty { about }),
                    items(root, "hosts", 20).map(::host),
                    distinct(items(root, "settings", 30).map { setting(obj(it, "settings")) }, "settings") { it.id },
                    distinct(items(root, "eqPresets", 100).map { preset(obj(it, "eqPresets"), id) }, "eqPresets") { it.id },
                    distinct(items(root, "effects", 100).map { effect(obj(it, "effects"), root, id) }, "effects") { it.id },
                    items(root, "permissions", 10).map(::permission).distinct(),
                    distinct(items(root, "themes", 20).map { theme(obj(it, "themes"), id) }, "themes") { it.id })
            } catch (e: JSONException) { throw bad(e.message ?: "JSON") }
        }

        private fun bad(what: String) = PluginException(t("plugin.json 有误：$what", "plugin.json is not right: $what"))

        // ---- parts -----------------------------------------------------------------------------

        private fun JSONObject.value(key: String) = opt(key).takeIf { it != JSONObject.NULL }

        private fun text(o: JSONObject, key: String, longest: Int): String {
            val text = (o.value(key) ?: return "") as? String ?: throw bad(t("$key 要是文字", "$key must be a text"))
            return text.trim().also { if (it.length > longest) throw bad(t("$key 太长", "$key is too long")) }
        }

        private fun id(o: JSONObject, where: String) = text(o, "id", 40).also {
            if (!idShape.matches(it)) throw bad(t("$where 的 id 要用小写字母开头，只含小写字母、数字和连字符，2 到 40 个字符", "the id in $where must start with a lower-case letter and have 2 to 40 lower-case letters, digits and hyphens"))
        }

        private fun name(o: JSONObject, where: String): Named {
            val name = text(o, "name", 80).ifEmpty { throw bad(t("$where 缺少 name", "name is missing in $where")) }
            return Named(name, text(o, "nameEn", 80).ifEmpty { name })
        }

        private fun items(o: JSONObject, key: String, most: Int): List<Any> {
            val list = (o.value(key) ?: return emptyList()) as? JSONArray ?: throw bad(t("$key 要是列表", "$key must be a list"))
            if (list.length() > most) throw bad(t("$key 最多 $most 项", "$key may have $most entries at most"))
            return List(list.length()) { list.get(it) }
        }

        private fun obj(a: Any, where: String) = a as? JSONObject ?: throw bad(t("$where 的每一项都要是对象", "every entry of $where must be an object"))

        private fun <T> distinct(list: List<T>, where: String, id: (T) -> String) = list.also { if (it.distinctBy(id).size != it.size) throw bad(t("$where 里有重复的 id", "an id appears twice in $where")) }

        private fun host(a: Any): String {
            val host = (a as? String)?.trim()?.lowercase(java.util.Locale.ROOT) ?: ""
            if (host != ANYWHERE && !hostShape.matches(host)) throw bad(t("hosts 里只写域名，例如 api.example.org：$host", "hosts takes plain host names such as api.example.org: $host"))
            return host
        }

        private fun setting(o: JSONObject): PluginSetting {
            val id = id(o, "settings")
            val kind = text(o, "kind", 10).ifEmpty { "text" }
            val start = o.value("default")
            return PluginSetting(id, name(o, "settings"), kind, when (kind) {
                "switch" -> start ?: false
                "text", "secret" -> start ?: ""
                else -> throw bad(t("不认识的设置类型 $kind", "unknown kind of setting $kind"))
            }.also { if (it is Boolean != (kind == "switch") || it !is Boolean && it !is String) throw bad(t("$id 的 default 类型不对", "the default of $id has the wrong type")) })
        }

        private fun numbers(o: JSONObject, key: String, count: Int, most: Double): DoubleArray? {
            val list = o.value(key) as? JSONArray ?: return null
            val all = List(list.length()) { (list.get(it) as? Number)?.toDouble() ?: Double.NaN }
            return if (all.size == count && all.all { abs(it) <= most }) all.toDoubleArray() else null
        }

        private fun preset(o: JSONObject, plugin: String) = EqPreset("$plugin/${id(o, "eqPresets")}", name(o, "eqPresets"),
            numbers(o, "gains", 10, 12.0) ?: throw bad(t("gains 要有 10 个数，每个在 -12 到 12 之间", "gains needs 10 numbers from -12 to 12")))

        private fun permission(a: Any): String {
            val p = (a as? String)?.trim()?.lowercase(java.util.Locale.ROOT) ?: ""
            if (p != "library") throw bad(t("不认识的权限 $p", "unknown permission $p"))
            return p
        }

        private fun theme(o: JSONObject, plugin: String): SkinTheme {
            val id = id(o, "themes")
            val name = name(o, "themes")
            val base = text(o, "base", 20).lowercase(java.util.Locale.ROOT).ifEmpty { "wmp11" }
            if (base !in listOf("wmp9", "wmp10", "wmp11", "wmp12", "winamp", "zune"))
                throw bad("themes/$id: " + t("base 只能是 wmp9、wmp10、wmp11、wmp12、winamp 或 zune", "base must be wmp9, wmp10, wmp11, wmp12, winamp or zune"))
            fun colour(key: String, fallback: String): String {
                val c = text(o, key, 10).ifEmpty { fallback }
                if (!colourShape.matches(c)) throw bad("themes/$id: " + t("$key 要是 #rrggbb 颜色", "$key must be a #rrggbb colour"))
                return c
            }
            return SkinTheme("$plugin/$id", name, base, colour("accent", "#1583a8"), colour("frame", "#0b0c0e"),
                colour("paneBack", "#121417"), colour("paneText", "#e9eef2"), colour("paneDim", "#8e99a4"), colour("barBack", "#16181d"))
        }

        /** The shaders trust their numbers, so everything they get is checked here. */
        private fun effect(o: JSONObject, root: JSONObject, plugin: String): VizPreset {
            val id = id(o, "effects")
            name(o, "effects")
            fun wrong(what: String) = bad("effects/$id: $what")
            fun four(from: JSONObject, key: String) = numbers(from, key, 4, 10_000.0)
            val kind = text(o, "kind", 20)
            if (kind == "shader") {
                val src = text(o, "shader", com.oldplayer.core.visuals.CustomShader.MAX_LENGTH)
                if (src.isEmpty()) throw wrong(t("shader 效果需要非空的 shader 代码（不超过 32768 字符）", "a shader effect needs non-empty shader code (up to 32768 characters)"))
                val named = JSONObject(o.toString()).put("id", "$plugin/$id").put("group", root.getString("name")).put("groupEn", text(root, "nameEn", 80).ifEmpty { root.getString("name") })
                if (text(o, "nameEn", 80).isEmpty()) named.put("nameEn", o.getString("name"))
                return VizBook.preset(named)
            }
            if (kind !in listOf("feedback", "bars", "mist")) throw wrong(t("kind 只能是 feedback、bars、mist 或 shader", "kind must be feedback, bars, mist or shader"))
            for (key in listOf("warpA", "warpB", "warpC", "fade", "place", "look", "bars")) if (o.has(key) && four(o, key) == null) throw wrong(t("$key 要有 4 个数", "$key needs 4 numbers"))
            four(o, "bars")?.let { if (it[0] !in 8.0..256.0) throw wrong(t("条数要在 8 到 256 之间", "the number of bars must be from 8 to 256")) }
            val palette = o.value("palette")?.let { p -> (p as? JSONArray)?.let { a -> List(a.length()) { a.get(it) as? String ?: "" } } ?: emptyList() }
            if (palette != null && (palette.size != 4 || !palette.all(colourShape::matches)) || !colourShape.matches(text(o, "back", 20).ifEmpty { "#000000" })) throw wrong(t("palette 要有 4 个 #rrggbb 颜色，back 要有 1 个", "palette needs 4 colours as #rrggbb, back needs one"))
            if (o.has("sink") && o.opt("sink") !is Number) throw wrong(t("sink 要是数字", "sink must be a number"))
            if (o.has("max") && o.opt("max") !is Boolean) throw wrong(t("max 要是 true 或 false", "max must be true or false"))
            val lines = o.value("lines")?.let { it as? JSONArray ?: throw wrong(t("lines 要是列表", "lines must be a list")) } ?: JSONArray()
            if (lines.length() > 8) throw wrong(t("lines 最多 8 条", "lines may have 8 entries at most"))
            if (kind == "feedback" && lines.length() == 0) throw wrong(t("feedback 效果至少要有一条 lines", "a feedback effect needs at least one entry in lines"))
            for (i in 0 until lines.length()) {
                val line = obj(lines.get(i), "lines")
                val a = four(line, "a")
                if (a == null || four(line, "b") == null || four(line, "ink") == null || a[0] !in 0.0..10.0 || a[1] !in 1.0..64.0)
                    throw wrong(t("lines 的 a、b、ink 各要 4 个数，形状在 0 到 10 之间，份数在 1 到 64 之间", "a, b and ink of a line need 4 numbers each, the shape from 0 to 10, the copies from 1 to 64"))
            }
            val named = JSONObject(o.toString()).put("id", "$plugin/$id").put("group", root.getString("name")).put("groupEn", text(root, "nameEn", 80).ifEmpty { root.getString("name") })
            if (text(o, "nameEn", 80).isEmpty()) named.put("nameEn", o.getString("name"))
            return VizBook.preset(named)
        }

        // ---- files -----------------------------------------------------------------------------

        /** The texts of plugin.json and main.js in a zip, from its top or from its only folder. Nothing else in it is ever written to disk. */
        fun unzip(file: InputStream): Pair<String, String?> {
            val found = HashMap<String, String>()
            ZipInputStream(file).use { zip ->
                var entries = 0
                while (true) {
                    val e = zip.nextEntry ?: break
                    if (++entries > 1000) throw PluginException(t("zip 里的文件太多", "There are too many files in the zip"))
                    val path = e.name.replace('\\', '/')
                    val name = path.substringAfterLast('/')
                    if (name != "plugin.json" && name != "main.js" || path.count { it == '/' } > 1) continue
                    found[path] = zip.upTo(LARGEST_FILE)?.decodeToString() ?: throw PluginException(t("$name 太大", "$name is too large"))
                }
            }
            val json = found.keys.filter { it.endsWith("plugin.json") }.minByOrNull { it.length } ?: throw PluginException(t("这个文件里没有 plugin.json", "There is no plugin.json in this file"))
            return found.getValue(json) to found[json.removeSuffix("plugin.json") + "main.js"]
        }

        /** Null when there is more. */
        fun InputStream.upTo(most: Int): ByteArray? {
            val out = ByteArrayOutputStream()
            val buffer = ByteArray(16384)
            while (true) {
                val n = read(buffer)
                if (n < 0) return out.toByteArray()
                out.write(buffer, 0, n)
                if (out.size() > most) return null
            }
        }
    }
}

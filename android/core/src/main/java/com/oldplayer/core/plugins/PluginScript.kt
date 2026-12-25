package com.oldplayer.core.plugins

import com.dokar.quickjs.QuickJs
import com.dokar.quickjs.QuickJsException
import com.dokar.quickjs.binding.FunctionBinding
import com.oldplayer.core.t
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runBlocking
import org.json.JSONObject
import java.io.Closeable
import java.util.concurrent.Executors
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit

/**
 * Runs one main.js on a thread of its own. A port of PluginScript.cs. Scripts reach nothing but the function [host]: no files,
 * no Android, no other plugin. A script that computes for too long is ended for good.
 *
 * @param host name and JSON value in, JSON value out. A [PluginException] becomes an error in the script.
 * @param failed what went wrong, and whether the script has ended because of it.
 */
internal class PluginScript(id: String, private val prelude: String, private val code: String, private val host: (String, Any?) -> Any?, private val started: (JSONObject) -> Unit, private val failed: (String, Boolean) -> Unit) : Closeable {
    private val work = LinkedBlockingQueue<() -> Unit>(100)
    @Volatile private var engine: QuickJs? = null
    /** True once nothing the script wants counts any more. */
    @Volatile var closed = false; private set
    /** What to call when the script is closed while it waits for the network. */
    @Volatile var waitingFor: (() -> Unit)? = null
    /** What the script has been asked to do and is doing at this moment. */
    @Volatile var now = ""; private set
    /** main.js has run to its end. */
    @Volatile var ready = false; private set
    private val waiting = HashSet<CompletableDeferred<Any?>>()

    // The time a script computes counts, not the time it waits for the network.
    private var left = 0L
    private var since = 0L
    private var alarm: ScheduledFuture<*>? = null
    @Volatile private var overdue = false

    init {
        work.add {
            val js = QuickJs.create(Dispatchers.Unconfined)
            engine = js
            js.memoryLimit = MOST_MEMORY
            js.maxStackSize = STACK / 4L
            js.defineBinding("__host", FunctionBinding { args -> serve(args[0] as String, args[1] as String) })
            run(prelude, "plugin-api.js")
            run(code, "main.js")
            started(call("describe", null) as JSONObject)
            ready = true
        }
    }

    private val thread = Thread(null, ::live, "plugin $id", STACK.toLong()).apply { isDaemon = true }
    /** Apart from the constructor, so that the owner knows this object before the script speaks. */
    fun begin() = thread.start()

    private fun live() {
        try { while (!closed) work.take()() } catch (e: Throwable) {
            // Only main.js itself, or a script that had to be stopped, gets here; see __dispatch.
            if (!closed) { close(); failed(if (overdue) t("脚本运行太久，已停止", "The script ran for too long and was stopped") else e.message ?: "$e", true) }
        } finally {
            val js = engine
            engine = null
            js?.close()
        }
    }

    private fun serve(name: String, json: String): String {
        pauseClock()
        try {
            val value = host(name, JSONObject("{\"value\":$json}").opt("value").takeIf { it != JSONObject.NULL })
            return JSONObject().put("value", value ?: JSONObject.NULL).toString()
        } catch (e: PluginException) { return JSONObject().put("error", e.message).toString() } finally { startClock() }
    }

    private fun startClock() {
        since = System.nanoTime()
        alarm = clock.schedule({ overdue = true; interrupt() }, left, TimeUnit.NANOSECONDS)
    }
    private fun pauseClock() { alarm?.cancel(false); left = maxOf(1, left - (System.nanoTime() - since)) }

    private fun interrupt() { try { engine?.interruptEvaluation() } catch (_: QuickJsException) { } } // ended just now

    private fun run(code: String, name: String): String? {
        left = LONGEST
        startClock()
        try { return runBlocking { engine!!.evaluate<Any?>(code, name) } as? String } finally { pauseClock() }
    }

    private fun call(name: String, data: Any?): Any? {
        now = name
        val answer = try {
            run("__dispatch(${JSONObject.quote(name)}, JSON.parse(${JSONObject.quote((data ?: JSONObject.NULL).toString())})); undefined", "call.js")
            JSONObject(run("__answer()", "call.js")!!)
        } finally { now = "" }
        if (answer.has("error")) { failed(answer.getString("error"), false); return null }
        return answer.opt("value").takeIf { it != JSONObject.NULL }
    }

    /** Forgets the call when the script has ended or is hopelessly behind. */
    fun tell(name: String, data: JSONObject) { if (!closed) work.offer { call(name, data) } }

    /** Null when the script has no answer, failed or ended. */
    suspend fun ask(name: String, data: JSONObject): Any? {
        val answer = CompletableDeferred<Any?>()
        synchronized(waiting) { if (closed) return null; waiting.add(answer) }
        try {
            if (!work.offer { if (answer.isActive) answer.complete(call(name, data)) }) return null
            return answer.await()
        } finally { answer.cancel(); synchronized(waiting) { waiting.remove(answer) } }
    }

    override fun close() {
        synchronized(waiting) { closed = true; waiting.toList() }.forEach { it.complete(null) }
        interrupt()
        waitingFor?.invoke()
        work.offer { } // wakes the thread if it has nothing to do
    }

    private companion object {
        const val STACK = 4 shl 20
        const val MOST_MEMORY = 48L shl 20
        const val LONGEST = 5_000_000_000L
        val clock = Executors.newSingleThreadScheduledExecutor { Thread(it, "plugin-clock").apply { isDaemon = true } }
    }
}

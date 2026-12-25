package com.oldplayer.app.skins

import android.view.HapticFeedbackConstants
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.core.t
import kotlinx.coroutines.launch

@Composable
fun SearchField(ui: Ui, text: Color, dim: Color, modifier: Modifier, size: TextUnit = 13.sp) {
    val focus = LocalFocusManager.current
    Row(modifier.padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Glyph(Icons.Search, dim, 14.dp)
        Box(Modifier.weight(1f).padding(start = 6.dp), Alignment.CenterStart) {
            if (ui.search.isEmpty()) Words(t("搜索", "Search"), dim, size)
            BasicTextField(ui.search, { ui.search = it }, Modifier.fillMaxWidth().semantics { contentDescription = t("搜索", "Search") }, textStyle = TextStyle(text, size), singleLine = true,
                cursorBrush = SolidColor(text), keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions { focus.clearFocus() })
        }
        if (ui.search.isNotEmpty()) Press(t("清除", "Clear"), { ui.search = "" }, Modifier.size(24.dp)) { Glyph(Icons.Close, dim, 12.dp) }
    }
}

/** Letters down the side, as on the old phone. Works on any list whose rows match the marks. */
@Composable
fun IndexStrip(marks: List<Mark>, list: LazyListState, ink: Color, modifier: Modifier = Modifier, offset: Int = 0) {
    val scope = rememberCoroutineScope()
    val view = LocalView.current
    var held by remember { mutableStateOf<Int?>(null) }
    Box(modifier.fillMaxHeight().width(26.dp).semantics { contentDescription = t("字母索引", "Index") }.pointerInput(marks) {
        awaitEachGesture {
            fun at(y: Float) {
                val i = (y / size.height * marks.size).toInt().coerceIn(0, marks.size - 1)
                if (i == held) return
                held = i
                view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK)
                scope.launch { list.scrollToItem(marks[i].at + offset) }
            }
            val d = awaitFirstDown()
            d.consume()
            at(d.position.y)
            drag(d.id) { at(it.position.y); it.consume() }
            held = null
        }
    }) {
        Column(Modifier.align(Alignment.CenterEnd).width(17.dp).fillMaxHeight().padding(vertical = 3.dp).background(if (held != null) Color(0x66808890) else Color.Transparent, RoundedCornerShape(8.dp)), Arrangement.SpaceEvenly) {
            for (m in marks) Words(m.label, ink, 10.sp, Modifier.fillMaxWidth(), bold = true, align = TextAlign.Center)
        }
    }
}

/** Nothing found yet: say why and offer the way out. */
@Composable
fun Empty(ink: Color) {
    val ui = LocalUi.current
    Column(Modifier.fillMaxSize().padding(30.dp), Arrangement.Center, Alignment.CenterHorizontally) {
        Glyph(Icons.Note, ink.copy(alpha = 0.5f), 56.dp)
        Words(ui.scanning ?: if (ui.mayRead) t("没有找到音乐", "No music found") else t("需要读取音乐的权限", "Permission to read music is needed"), ink, 18.sp, Modifier.padding(top = 14.dp), bold = true, align = TextAlign.Center, lines = 2)
        if (ui.scanning == null) {
            Button(if (ui.mayRead) t("重新扫描", "Scan again") else t("允许访问", "Allow access")) { if (ui.mayRead) ui.music.rescan(true) else ui.askToRead() }
            Button(t("选择音乐文件夹", "Choose a music folder")) { ui.askForFolder() }
        }
    }
}

@Composable
private fun Button(text: String, onClick: () -> Unit) = Press(null, onClick, Modifier.padding(top = 14.dp)) { down ->
    Box(Modifier.background(glass(if (down) 0x3A5A8A else 0x8EA4C1, 0x4A6C9B), RoundedCornerShape(6.dp)).padding(18.dp, 11.dp)) { Words(text, Color.White, 14.sp, bold = true) }
}

/** Tracks vertical dragging for reordering rows in a queue LazyColumn. */
class QueueReorderState(private val ui: Ui) {
    var draggingKey by mutableStateOf<Long?>(null)
    var offsetY by mutableFloatStateOf(0f)
    var rowHeight by mutableFloatStateOf(0f)

    fun start(key: Long) { draggingKey = key; offsetY = 0f }
    fun stop() { draggingKey = null; offsetY = 0f }
    fun dragBy(key: Long, delta: Float, haptic: () -> Unit) {
        if (draggingKey != key) return
        offsetY += delta
        val h = rowHeight
        if (h <= 1f) return
        val idx = ui.queue.indexOfFirst { it.key == key }
        if (idx < 0) return
        if (offsetY > h / 2f && idx < ui.queue.lastIndex) {
            ui.player.moveInQueue(idx, idx + 1)
            offsetY -= h
            haptic()
        } else if (offsetY < -h / 2f && idx > 0) {
            ui.player.moveInQueue(idx, idx - 1)
            offsetY += h
            haptic()
        }
    }
}

@Composable
fun DragHandle(key: Long, state: QueueReorderState, color: Color, modifier: Modifier = Modifier) {
    val view = LocalView.current
    Box(modifier.size(32.dp, 36.dp).semantics { contentDescription = t("拖动排序", "Drag to reorder") }
        .pointerInput(key) {
            detectVerticalDragGestures(
                onDragStart = { state.start(key); view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK) },
                onDragEnd = { state.stop() },
                onDragCancel = { state.stop() },
                onVerticalDrag = { change, dragAmount ->
                    change.consume()
                    state.dragBy(key, dragAmount) { view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK) }
                },
            )
        }, Alignment.Center) {
        Glyph(Icons.Drag, color, 16.dp)
    }
}

@Composable
fun StarRow(rating: Int, active: Color, dim: Color, size: Dp = 14.dp, onRate: ((Int) -> Unit)? = null) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        for (k in 1..5) {
            val fill = if (k <= rating) active else dim
            if (onRate != null) {
                Press(t("$k 星", "$k stars"), { onRate(if (k == rating) 0 else k) }, Modifier.size(size + 8.dp, size + 8.dp)) {
                    Glyph(Icons.Star, fill, size)
                }
            } else {
                Glyph(Icons.Star, fill, size, Modifier.padding(end = 1.dp))
            }
        }
    }
}

@Composable
fun SelectionBar(count: Int, onAll: () -> Unit, onActions: () -> Unit, onCancel: () -> Unit, back: Color, text: Color, accent: Color) {
    Row(Modifier.fillMaxWidth().background(back).padding(horizontal = 12.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        Words(t("已选 $count 首", "$count selected"), text, 13.sp, Modifier.weight(1f), bold = true)
        Press(null, onAll, Modifier.padding(end = 14.dp)) { Words(t("全选", "All"), accent, 13.sp) }
        Press(null, onActions, Modifier.padding(end = 14.dp)) { Words(t("操作…", "Actions…"), accent, 13.sp, bold = true) }
        Press(null, onCancel) { Words(t("取消", "Cancel"), text.copy(alpha = 0.75f), 13.sp) }
    }
}

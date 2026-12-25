package com.oldplayer.app.skins

import androidx.activity.compose.BackHandler
import androidx.compose.animation.*
import androidx.compose.animation.core.tween
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.core.t

/** A list of choices. The phone skins get the glossy action sheet, the desktop skins a plain window menu. */
@Composable
fun MenuSheet() {
    val ui = LocalUi.current
    var shown by remember { mutableStateOf<Menu?>(null) }
    ui.menu?.let { shown = it }
    BackHandler(ui.menu != null) { ui.menu = null }
    AnimatedVisibility(ui.menu != null, enter = fadeIn(tween(160)), exit = fadeOut(tween(200))) {
        Box(Modifier.fillMaxSize().background(45.dark).clickable(null, null, onClickLabel = t("关闭", "Close")) { ui.menu = null })
    }
    AnimatedVisibility(ui.menu != null, enter = slideInVertically(tween(260)) { it }, exit = slideOutVertically(tween(220)) { it }) {
        val menu = shown ?: return@AnimatedVisibility
        Box(Modifier.fillMaxSize().safeDrawingPadding(), Alignment.BottomCenter) {
            if (ui.skin == Skin.Iphone || ui.skin == Skin.Ipod) Glossy(menu) else Plain(menu)
        }
    }
}

private fun choose(ui: Ui, a: Action) { ui.menu = null; a.run() }

@Composable
private fun Glossy(menu: Menu) {
    val ui = LocalUi.current
    Column(Modifier.widthIn(max = 460.dp).fillMaxWidth().clickable(null, null) {}.fill(glass(0.0 to 0xE0707880, 0.03 to 0xE0343A42, 0.12 to 0xE0181C22, 1.0 to 0xE0101318)).padding(18.dp, 12.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        Words(menu.title, 85.light, 14.sp, Modifier.padding(bottom = 10.dp).semantics { heading() }, align = TextAlign.Center, lines = 2)
        LazyColumn(Modifier.weight(1f, false)) { items(menu.actions) { a -> SheetButton(a.text, if (a.danger) glass(0.0 to 0xE88A80, 0.5 to 0xC83024, 0.51 to 0xB01408, 1.0 to 0xC83428) else null, a.on) { choose(ui, a) } } }
        Spacer(Modifier.height(8.dp))
        SheetButton(t("取消", "Cancel"), glass(0.0 to 0x70767E, 0.5 to 0x3A3E44, 0.51 to 0x22252A, 1.0 to 0x33373D), false) { ui.menu = null }
    }
}

@Composable
private fun SheetButton(text: String, face: androidx.compose.ui.graphics.Brush?, on: Boolean, onClick: () -> Unit) = Press(null, onClick, Modifier.fillMaxWidth().padding(vertical = 4.dp), chosen = on.takeIf { it }) { down ->
    val shape = RoundedCornerShape(10.dp)
    val light = face == null && !down
    Row(Modifier.fillMaxWidth().height(46.dp).clip(shape).fill(if (down) glass(0.0 to 0x7FB0F0, 0.5 to 0x2F74DA, 0.51 to 0x135CC8, 1.0 to 0x2B72DC) else face ?: glass(0.0 to 0xFFFFFF, 0.5 to 0xE8EAED, 0.51 to 0xD4D8DD, 1.0 to 0xE4E7EB))
        .border(1.5.dp, 60.dark, shape).padding(horizontal = 14.dp), Arrangement.Center, Alignment.CenterVertically) {
        if (on) { Glyph(Icons.Play, if (light) color(0x2B6FC0) else Color.White, 12.dp); Spacer(Modifier.width(8.dp)) }
        Words(text, if (light) Color.Black else Color.White, 17.sp, bold = true)
    }
}

@Composable
private fun Plain(menu: Menu) {
    val ui = LocalUi.current
    val (bar, title) = when (ui.skin) {
        Skin.Wmp9 -> glass(0.0 to 0xEEF3FA, 0.5 to 0xC8D4E6, 1.0 to 0xA8B8D0) to color(0x1A2B48)
        Skin.Wmp10 -> glass(0.0 to 0x8FB4F0, 0.12 to 0x4F7ED0, 1.0 to 0x3560B0) to Color.White
        Skin.Wmp11 -> glass(0.0 to 0x4B5058, 0.5 to 0x23262B, 0.51 to 0x0E0F11, 1.0 to 0x1B1E22) to Color.White
        else -> glass(0xE8F2FB, 0xC4DCF2) to color(0x26435F)
    }
    Column(Modifier.padding(12.dp).widthIn(max = 420.dp).fillMaxWidth().clickable(null, null) {}.clip(RoundedCornerShape(6.dp)).background(color(0xFBFCFE)).border(1.dp, color(0x4A6080), RoundedCornerShape(6.dp))) {
        Row(Modifier.fillMaxWidth().fill(bar).padding(start = 12.dp), verticalAlignment = Alignment.CenterVertically) {
            Words(menu.title, title, 14.sp, Modifier.weight(1f).semantics { heading() }, bold = true)
            Press(t("关闭", "Close"), { ui.menu = null }, Modifier.size(44.dp, 38.dp)) { Glyph(Icons.Close, title, 14.dp) }
        }
        LazyColumn(Modifier.weight(1f, false).padding(vertical = 4.dp)) {
            items(menu.actions) { a ->
                Press(null, { choose(ui, a) }, Modifier.fillMaxWidth(), chosen = a.on.takeIf { it }) { down ->
                    Row(Modifier.fillMaxWidth().then(if (down) Modifier.fill(glass(0xD3EAF8, 0xA9D0EE)) else Modifier).padding(14.dp, 12.dp), verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.width(26.dp)) { if (a.on) Glyph(Icons.Play, color(0x2A6EBB), 12.dp) else a.icon?.let { Glyph(it, if (a.danger) color(0xC03020) else color(0x5A7088), 16.dp) } }
                        Words(a.text, if (a.danger) color(0xC03020) else color(0x1C2733), 15.sp, bold = a.on)
                    }
                }
            }
        }
    }
}

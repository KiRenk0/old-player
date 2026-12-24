package com.oldplayer.app.viz

import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.*
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import com.oldplayer.app.ui.*
import com.oldplayer.core.t

/** The visualiser. A tap brings the next effect, holding opens the list. Nothing is drawn while it is off the screen. */
@Composable
fun VizView(modifier: Modifier = Modifier, onTap: (() -> Unit)? = null) {
    val ui = LocalUi.current
    var problem by remember { mutableStateOf<String?>(null) }
    Press(ui.viz.fullName, onTap ?: { ui.nextViz(1) }, modifier.background(Color.Black), onLong = ui::vizMenu) {
        if (!LocalInspectionMode.current && problem == null) AndroidView({ VizSurface(it, ui) { why -> problem = why } }, Modifier.fillMaxSize())
        problem?.let { Words(t("此设备无法显示动效", "This device cannot show the effects") + "\n$it", Color.Gray, 13.sp, Modifier.padding(20.dp), lines = 6, align = TextAlign.Center) }
    }
}

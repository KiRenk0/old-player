package com.oldplayer.app.skins

import androidx.activity.compose.BackHandler
import androidx.compose.animation.*
import androidx.compose.animation.core.tween
import androidx.compose.foundation.*
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.*
import androidx.compose.runtime.saveable.rememberSaveableStateHolder
import androidx.compose.ui.*
import androidx.compose.ui.draw.*
import androidx.compose.ui.geometry.*
import androidx.compose.ui.graphics.*
import androidx.compose.ui.graphics.drawscope.*
import androidx.compose.ui.semantics.*
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.input.*
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.*
import com.oldplayer.app.ui.*
import com.oldplayer.app.ui.Window
import com.oldplayer.core.t

/** The clothes of the pages all skins share. */
class Dress(val phone: Boolean, val bar: Brush, val barText: Color, val back: Brush, val head: Color, val note: Color, val card: Color, val edge: Color, val round: Dp, val line: Color, val text: Color, val dim: Color, val value: Color,
    val pressed: Brush, val lit: Brush, val accent: Color, val field: Color) {
    companion object {
        private val phone by lazy { Dress(true, navBlue, Color.White, Textures.linen, Color.White, 75.light, color(0xF9FAFB), 50.dark, 9.dp, color(0xDDDFE2), Color.Black, color(0x7F858C), color(0x3F5C8A),
            glass(0x058CF5, 0x015DE6), glass(0.0 to 0x2F62B8, 0.5 to 0x4F8EE6, 0.51 to 0x5F9CF0, 1.0 to 0x8CC0FA), color(0x2B6FC0), color(0xF9FAFB)) }
        private fun of(l: WmpLook) = Dress(false, l.tabs, l.text, SolidColor(l.back), l.accent, l.paneDim, l.alt, l.line, 4.dp, l.line, l.paneText, l.paneDim, l.accent, l.rowOn, l.fill, l.accent, l.field)
        private val nine = of(WmpLook.Nine)
        private val ten = of(WmpLook.Ten)
        private val eleven = of(WmpLook.Eleven)
        private val twelve = of(WmpLook.Twelve)
        private val winamp = of(WmpLook.Winamp)
        private val zune = of(WmpLook.Zune)
        fun of(s: Skin) = when (s) { Skin.Wmp9 -> nine; Skin.Wmp10 -> ten; Skin.Wmp11 -> eleven; Skin.Wmp12 -> twelve; Skin.Winamp -> winamp; Skin.Zune -> zune; else -> phone }
    }
}
val LocalDress = staticCompositionLocalOf<Dress> { error("no Dress") }

/** Settings, editors and the like slide over whatever skin is worn, one on top of the other. */
@Composable
fun Windows() {
    val ui = LocalUi.current
    BackHandler(ui.windows.isNotEmpty() && ui.menu == null) { ui.back() }
    CompositionLocalProvider(LocalDress provides Dress.of(ui.skin)) {
        val stack = ui.windows.toList()
        // The settings stay where they were scrolled to while a page lies above them, until they are closed.
        val places = rememberSaveableStateHolder()
        LaunchedEffect(stack.isEmpty()) { if (stack.isEmpty()) { kotlinx.coroutines.delay(400); places.removeState("settings") } }
        AnimatedContent(stack, Modifier.fillMaxSize(), {
            val deeper = targetState.size > initialState.size
            ContentTransform(if (deeper) slideInHorizontally(tween(300)) { it } else EnterTransition.None, if (deeper) ExitTransition.KeepUntilTransitionsFinished else slideOutHorizontally(tween(260)) { it }, if (deeper) 1f else -1f, null)
        }, contentKey = { it.lastOrNull() ?: 0 }, label = "pages") { shown ->
            when (val w = shown.lastOrNull()) {
                null -> Box(Modifier)
                Window.Settings -> places.SaveableStateProvider("settings") { SettingsPage() }
                Window.Equalizer -> EqualizerPage()
                Window.Effects -> EffectsPage()
                Window.Playback -> PlaybackPage()
                Window.Bookmarks -> BookmarksPage()
                Window.AddSource -> AddSourcePage()
                Window.Licences -> LicencesPage()
                is Window.AboutPlugin -> PluginPage(w.id)
                is Window.InstallPlugin -> InstallPluginPage(w)
                is Window.Tags -> TagsPage(w)
                is DeleteWork -> DeletePage(w)
                is Window.Rename -> RenamePage(w.songs)
                is ConvertWork -> ConvertPage(w)
                is TagToolsWork -> TagToolsPage(w)
                is MoveWork -> MovePage(w)
                is CheckWork -> CheckPage(w)
                is CompareWork -> ComparePage(w)
                is LookupWork -> LookupPage(w)
                is Window.Name -> NamePage(w)
                is Window.SmartPlaylistEdit -> SmartPlaylistPage(w.id)
                Window.Duplicates -> DuplicatesPage()
                Window.Streaming -> StreamingPage()
                Window.ErrorLogView -> ErrorLogPage()
                Window.YearReport -> YearReportPage()
                Window.Cast -> CastPage()
                Window.WebDavSync -> WebDavSyncPage()
                Window.PluginCatalog -> PluginCatalogPage()
                Window.LastFm -> LastFmPage()
                Window.SelfieSing -> SelfieSingPage()
                Window.LyricLooks -> LyricLookPage()
                Window.Appearance -> AppearancePage()
                Window.WmpLayoutEdit -> WmpLayoutPage()
                Window.SongMenuEdit -> SongMenuPage()
                Window.HeadsetButtons -> HeadsetButtonsPage()
                Window.RadioPodcast -> RadioPodcastPage()
                Window.UpnpBrowse -> UpnpPage()
                Window.LanRemote -> LanRemotePage()
                Window.ListenBrainz -> ListenBrainzPage()
                Window.UsbDac -> UsbDacPage()
                is Window.LyricEdit -> LyricEditPage(w)
                is Window.LyricLineEdit -> LyricLinePage(w)
                is Window.LyricCard -> LyricCardPage(w)
                is Window.Info -> InfoPage(w.song)
                Window.Rules -> RulesPage()
            }
        }
    }
}

@Composable
fun PageFrame(title: String, done: Pair<String, () -> Unit>? = null, content: @Composable ColumnScope.() -> Unit) {
    val ui = LocalUi.current
    val d = LocalDress.current
    Column(Modifier.fillMaxSize().clickable(null, null) {}.drawBehind { drawRect(d.back) }) {
        Box(Modifier.fillMaxWidth().fill(d.bar).underline(45.dark).windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal)).height(46.dp).padding(horizontal = 6.dp)) {
            Words(title, d.barText, 18.sp, Modifier.align(Alignment.Center).padding(horizontal = 84.dp).semantics { heading() }, bold = d.phone, align = TextAlign.Center, shadow = if (d.phone) engraved else null)
            if (d.phone) BarButton(t("返回", "Back"), Modifier.align(Alignment.CenterStart), back = true, onClick = ui::back)
            else Press(t("返回", "Back"), ui::back, Modifier.align(Alignment.CenterStart).size(46.dp)) { down -> Glyph(Icons.Back, d.barText.copy(alpha = if (down) 0.5f else 1f), 24.dp) }
            if (done != null) {
                if (d.phone) BarButton(done.first, Modifier.align(Alignment.CenterEnd), onClick = done.second)
                else Press(null, done.second, Modifier.align(Alignment.CenterEnd).height(46.dp).padding(horizontal = 10.dp)) { down -> Words(done.first, d.barText.copy(alpha = if (down) 0.5f else 1f), 15.sp, bold = true) }
            }
        }
        Column(Modifier.weight(1f).fillMaxWidth().verticalScroll(rememberScrollState()).imePadding().windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal)).padding(12.dp, 14.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Column(Modifier.widthIn(max = 620.dp).fillMaxWidth(), content = content)
        }
    }
}

/** A titled card of rows, with small print below. */
@Composable
fun Block(title: String? = null, note: String? = null, rows: @Composable ColumnScope.() -> Unit) {
    val d = LocalDress.current
    if (title != null) Words(title, d.head, 15.sp, Modifier.padding(8.dp, 0.dp, 8.dp, 6.dp).semantics { heading() }, bold = true, shadow = if (d.phone) engraved else null)
    Column(Modifier.fillMaxWidth().clip(RoundedCornerShape(d.round)).background(d.card).border(1.dp, d.edge, RoundedCornerShape(d.round)), content = rows)
    Words(note ?: "", d.note, 12.sp, Modifier.padding(8.dp, 5.dp, 8.dp, if (note == null) 0.dp else 14.dp), lines = 6)
}

@Composable
private fun Line(onClick: (() -> Unit)?, role: androidx.compose.ui.semantics.Role = androidx.compose.ui.semantics.Role.Button, content: @Composable RowScope.(down: Boolean) -> Unit) {
    val d = LocalDress.current
    val inside: @Composable (Boolean) -> Unit = { down -> Row(Modifier.fillMaxWidth().then(if (down) Modifier.fill(d.pressed) else Modifier).underline(d.line).heightIn(min = 46.dp).padding(12.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) { content(down) } }
    if (onClick == null) inside(false) else Press(null, onClick, Modifier.fillMaxWidth(), role = role) { inside(it) }
}

/** Text on a pressed row turns white where the row turns blue. */
@Composable private fun ink(down: Boolean, c: Color) = if (down && LocalDress.current.phone) Color.White else c

@Composable
fun GoRow(text: String, value: String = "", danger: Boolean = false, onClick: (() -> Unit)?) = Line(onClick) { down ->
    val d = LocalDress.current
    Words(text, ink(down, if (danger) color(0xC8372A) else d.text), 15.5.sp, if (value.isEmpty()) Modifier.weight(1f) else Modifier.widthIn(max = 230.dp), bold = d.phone, lines = 2)
    if (value.isNotEmpty()) Words(value, ink(down, d.value), 14.sp, Modifier.weight(1f).padding(start = 12.dp), align = TextAlign.End, lines = 2)
    if (onClick != null) Glyph(Icons.Chevron, ink(down, d.dim), 14.dp, Modifier.padding(start = 6.dp))
}

/** Opens the menu of the skin with one line for each choice. */
@Composable
fun <T> PickRow(text: String, now: T, choices: List<Pair<T, String>>, pick: (T) -> Unit) {
    val ui = LocalUi.current
    GoRow(text, choices.firstOrNull { it.first == now }?.second ?: "") { ui.menu = Menu(text, choices.map { (v, name) -> Action(name, on = v == now) { pick(v) } }) }
}

@Composable
fun SwitchRow(text: String, on: Boolean, change: (Boolean) -> Unit) = Press(null, { change(!on) }, Modifier.fillMaxWidth().semantics { toggleableState = androidx.compose.ui.state.ToggleableState(on) }, role = androidx.compose.ui.semantics.Role.Switch) {
    val d = LocalDress.current
    Row(Modifier.fillMaxWidth().underline(d.line).heightIn(min = 46.dp).padding(12.dp, 6.dp), verticalAlignment = Alignment.CenterVertically) {
        if (!d.phone) { Tick(on); Spacer(Modifier.width(10.dp)) }
        Words(text, d.text, 15.5.sp, Modifier.weight(1f), bold = d.phone, lines = 3)
        if (d.phone) Toggle(on, Modifier.padding(start = 10.dp))
    }
}

/** The sliding switch with words on its track. */
@Composable
private fun Toggle(on: Boolean, modifier: Modifier) {
    val at by androidx.compose.animation.core.animateFloatAsState(if (on) 1f else 0f, tween(180), label = "switch")
    val d = LocalDress.current
    Box(modifier.size(79.dp, 27.dp)) {
        Canvas(Modifier.fillMaxSize()) {
            val r = CornerRadius(size.height / 2)
            val knob = size.height
            val x = (size.width - knob) * at
            val track = Path().apply { addRoundRect(RoundRect(Rect(Offset.Zero, size), r)) }
            clipPath(track) { drawRect(glass(0xD8DADD, 0xFFFFFF)); clipRect(right = x + knob / 2) { drawRect(d.lit) } }
            drawPath(track, 45.dark, style = Stroke(1.dp.toPx()))
            drawCircle(glass(0xE0E2E5, 0xFFFFFF), knob / 2 - 0.5.dp.toPx(), Offset(x + knob / 2, size.height / 2))
            drawCircle(50.dark, knob / 2 - 0.5.dp.toPx(), Offset(x + knob / 2, size.height / 2), style = Stroke(1.dp.toPx()))
        }
        if (at > 0.5f) Words(t("开", "ON"), Color.White, 14.sp, Modifier.align(Alignment.CenterStart).padding(start = 18.dp).clearAndSetSemantics { }, bold = true)
        else Words(t("关", "OFF"), color(0x7F858C), 14.sp, Modifier.align(Alignment.CenterEnd).padding(end = 16.dp).clearAndSetSemantics { }, bold = true)
    }
}

@Composable
private fun Tick(on: Boolean) {
    val d = LocalDress.current
    Canvas(Modifier.size(18.dp)) {
        drawRoundRect(d.field, cornerRadius = CornerRadius(3.dp.toPx()))
        drawRoundRect(d.edge, cornerRadius = CornerRadius(3.dp.toPx()), style = Stroke(1.5.dp.toPx()))
        if (on) glyph(Icons.Check, SolidColor(d.accent), size.width * 0.86f)
    }
}

@Composable
fun FieldRow(label: String, text: String, hint: String = "", secret: Boolean = false, tall: Boolean = false, keys: KeyboardType = KeyboardType.Text, change: (String) -> Unit) {
    val d = LocalDress.current
    Row(Modifier.fillMaxWidth().underline(d.line).heightIn(min = 46.dp).padding(12.dp, 8.dp), verticalAlignment = if (tall) Alignment.Top else Alignment.CenterVertically) {
        if (label.isNotEmpty()) Words(label, d.text, 15.sp, Modifier.width(92.dp), bold = d.phone, lines = 2)
        Box(Modifier.weight(1f).then(if (tall) Modifier.heightIn(min = 120.dp) else Modifier), if (tall) Alignment.TopStart else Alignment.CenterStart) {
            if (text.isEmpty() && hint.isNotEmpty()) Words(hint, d.dim.copy(alpha = 0.75f), 14.sp, lines = 2)
            BasicTextField(text, change, Modifier.fillMaxWidth().semantics { contentDescription = label }, textStyle = TextStyle(d.value, 15.sp), singleLine = !tall, cursorBrush = SolidColor(d.accent),
                visualTransformation = if (secret) PasswordVisualTransformation() else VisualTransformation.None, keyboardOptions = KeyboardOptions(keyboardType = if (secret) KeyboardType.Password else keys, autoCorrectEnabled = false.takeIf { secret || keys == KeyboardType.Uri }))
        }
    }
}

@Composable
fun BigButton(text: String, enabled: Boolean = true, danger: Boolean = false, onClick: () -> Unit) = Press(null, { if (enabled) onClick() }, Modifier.fillMaxWidth().padding(vertical = 4.dp).alpha(if (enabled) 1f else 0.5f)) { down ->
    val d = LocalDress.current
    val shape = RoundedCornerShape(if (d.phone) 10.dp else 4.dp)
    val face = if (danger) glass(0.0 to 0xE88A80, 0.5 to 0xC83024, 0.51 to 0xB01408, 1.0 to 0xC83428) else glass(0.0 to 0x9CBDE8, 0.5 to 0x4A7FC8, 0.51 to 0x2F66B4, 1.0 to 0x4A80C8)
    Box(Modifier.fillMaxWidth().height(44.dp).clip(shape).fill(face).drawWithContent { drawContent(); if (down) drawRect(25.dark) }.border(1.dp, 55.dark, shape), Alignment.Center) { Words(text, Color.White, 16.sp, bold = true, shadow = engraved) }
}

package com.oldplayer.app

import com.oldplayer.app.ui.*
import com.oldplayer.core.Lang
import com.oldplayer.core.SoundBook
import com.oldplayer.core.audio.*
import org.junit.Assert.*
import org.junit.Test
import org.robolectric.annotation.Config

/** The pages about sound, and that a device brings its preset. */
abstract class SoundPages : SkinShots() {
    protected fun page(name: String, skin: Skin, w: Window) = shot(name, skin) { rule.runOnUiThread { ui.windows.add(w) } }
    protected val chain = listOf(EffectSpec(EffectKind.Crossfeed), EffectSpec(EffectKind.Equalizer), EffectSpec(EffectKind.Parametric), EffectSpec(EffectKind.Channels).with("balance", -20.0), EffectSpec(EffectKind.Convolution, file = "room.wav"), EffectSpec(EffectKind.Reverb, on = false))
}

@Config(qualifiers = "zh-w411dp-h891dp-xhdpi")
class SoundPhoneShots : SoundPages() {
    @Test fun all() {
        val sound = ui.music.sound
        // A preset belongs to a device, and only a change of device brings it.
        val (phone, buds) = SoundBook.Device("speaker", "手机扬声器") to SoundBook.Device("bluetooth:Buds", "Buds")
        sound.arrived(phone)
        sound.keep("外放")
        sound.setEffects(chain)
        sound.keep("耳机")
        sound.arrived(buds)
        sound.usePresetFor(buds, "耳机")
        sound.usePresetFor(phone, "外放")
        assertEquals(EffectBook.usual, sound.effects)
        sound.arrived(buds)
        assertEquals("the same device again changes nothing", EffectBook.usual, sound.effects)
        sound.arrived(phone)
        sound.arrived(buds)
        assertEquals(chain, sound.effects)
        assertTrue(sound.now().matches(sound.presets.first { it.name == "耳机" }))
        sound.delete("外放")
        assertNull(sound.presetFor(phone))

        ui.music.db.addBookmark(ui.tracks[3].id, 83_000, "副歌")
        ui.music.db.addBookmark(ui.tracks[3].id, 12_000, "")
        ui.music.changes.value++
        for ((id, skin) in listOf("ip" to Skin.Iphone, "w9" to Skin.Wmp9, "w10" to Skin.Wmp10, "w11" to Skin.Wmp11, "w12" to Skin.Wmp12, "wa" to Skin.Winamp, "zu" to Skin.Zune)) page("fx-$id", skin, Window.Effects)
        for ((id, skin) in listOf("ip" to Skin.Iphone, "zu" to Skin.Zune)) { page("play-$id", skin, Window.Playback); page("marks-$id", skin, Window.Bookmarks) }
        page("sound-set-ip", Skin.Iphone, Window.Settings)
        shot("loop-ip", Skin.Iphone) { rule.runOnUiThread { ui.loopMenu() } }
    }
}

@Config(qualifiers = "en-w1280dp-h800dp-land-mdpi")
class SoundTabletShots : SoundPages() {
    @Test fun all() {
        rule.runOnUiThread { ui.speak("en") }
        ui.music.sound.setEffects(chain)
        page("fx-tablet-en", Skin.Wmp11, Window.Effects)
        page("play-tablet-en", Skin.Iphone, Window.Playback)
        Lang.choose("")
    }
}

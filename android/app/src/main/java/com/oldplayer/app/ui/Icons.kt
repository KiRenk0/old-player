package com.oldplayer.app.ui

import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathFillType
import androidx.compose.ui.graphics.vector.PathParser

/** The same drawings as windows/OldPlayer.App/Themes/Icons.xaml, all made for this project on a 24-unit grid. */
object Icons {
    private fun icon(data: String) = lazy(LazyThreadSafetyMode.NONE) { PathParser().parsePathString(data).toPath().apply { fillType = PathFillType.EvenOdd } }
    val Play: Path by icon("M7,4 L20,12 L7,20 Z")
    val Pause: Path by icon("M6,4 H10.5 V20 H6 Z M13.5,4 H18 V20 H13.5 Z")
    val Stop: Path by icon("M5.5,5.5 H18.5 V18.5 H5.5 Z")
    val Previous: Path by icon("M4,5 H6.5 V19 H4 Z M20,5 V19 L7.5,12 Z")
    val Next: Path by icon("M17.5,5 H20 V19 H17.5 Z M4,5 V19 L16.5,12 Z")
    val Rewind: Path by icon("M12,5 V19 L2,12 Z M22,5 V19 L12,12 Z")
    val Forward: Path by icon("M12,5 V19 L22,12 Z M2,5 V19 L12,12 Z")
    val Shuffle: Path by icon("M2,6 H7 L15,16 H18 V13 L23,17 L18,21 V18 H14 L6,8 H2 Z M2,16 H6 L8.3,13.2 L9.6,14.8 L7,18 H2 Z M12,8.6 L14,6 H18 V3 L23,7 L18,11 V8 H15 L13.3,10.2 Z")
    val Repeat: Path by icon("M4,11 V8.5 A3.5,3.5 0 0 1 7.5,5 H16 V2 L21,6 L16,10 V7 H7.5 A1.5,1.5 0 0 0 6,8.5 V11 Z M20,13 V15.5 A3.5,3.5 0 0 1 16.5,19 H8 V22 L3,18 L8,14 V17 H16.5 A1.5,1.5 0 0 0 18,15.5 V13 Z")
    val One: Path by icon("M11,8.5 L13,8.5 V15.5 H11.4 V10.4 L10,10.9 V9.4 Z")
    val RepeatOne: Path by icon("M4,11 V8.5 A3.5,3.5 0 0 1 7.5,5 H16 V2 L21,6 L16,10 V7 H7.5 A1.5,1.5 0 0 0 6,8.5 V11 Z M20,13 V15.5 A3.5,3.5 0 0 1 16.5,19 H8 V22 L3,18 L8,14 V17 H16.5 A1.5,1.5 0 0 0 18,15.5 V13 Z M11,8.5 L13,8.5 V15.5 H11.4 V10.4 L10,10.9 V9.4 Z")
    val Volume: Path by icon("M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z M14.5,8.5 A5,5 0 0 1 14.5,15.5 L13.6,14.4 A3.6,3.6 0 0 0 13.6,9.6 Z M17,5.8 A9,9 0 0 1 17,18.2 L16,17.1 A7.4,7.4 0 0 0 16,6.9 Z")
    val Mute: Path by icon("M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z M14.5,9.6 L15.6,8.5 L18,10.9 L20.4,8.5 L21.5,9.6 L19.1,12 L21.5,14.4 L20.4,15.5 L18,13.1 L15.6,15.5 L14.5,14.4 L16.9,12 Z")
    val Back: Path by icon("M14.5,4.5 L16.6,6.6 L11.2,12 L16.6,17.4 L14.5,19.5 L7,12 Z")
    val Ahead: Path by icon("M9.5,4.5 L7.4,6.6 L12.8,12 L7.4,17.4 L9.5,19.5 L17,12 Z")
    val Down: Path by icon("M5,8.5 H19 L12,16.5 Z")
    val Search: Path by icon("M10,3 A7,7 0 1 0 14.2,15.6 L19.6,21 L21,19.6 L15.6,14.2 A7,7 0 0 0 10,3 Z M10,5 A5,5 0 1 1 10,15 A5,5 0 1 1 10,5 Z")
    val Note: Path by icon("M9,3 L20,1 V15.5 A3.4,2.8 0 1 1 18,12.9 V5.4 L11,6.7 V18.5 A3.4,2.8 0 1 1 9,15.9 Z")
    val Person: Path by icon("M12,3 A4.5,4.5 0 1 1 12,12 A4.5,4.5 0 1 1 12,3 Z M3.5,21 A8.5,7.5 0 0 1 20.5,21 Z")
    val Disc: Path by icon("M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 Z M12,9 A3,3 0 1 0 12,15 A3,3 0 1 0 12,9 Z")
    val List: Path by icon("M3,5 H6 V8 H3 Z M8.5,5.5 H21 V7.5 H8.5 Z M3,10.5 H6 V13.5 H3 Z M8.5,11 H21 V13 H8.5 Z M3,16 H6 V19 H3 Z M8.5,16.5 H21 V18.5 H8.5 Z")
    val Tag: Path by icon("M3,3 H12 L21,12 L12,21 L3,12 Z M7.5,5.8 A1.7,1.7 0 1 0 7.5,9.2 A1.7,1.7 0 1 0 7.5,5.8 Z")
    val Clock: Path by icon("M12,2 A10,10 0 1 1 12,22 A10,10 0 1 1 12,2 Z M11,6 V13 L16,16 L17,14.4 L12.8,12 V6 Z")
    val Chart: Path by icon("M3,20 V12 H7 V20 Z M10,20 V4 H14 V20 Z M17,20 V9 H21 V20 Z")
    val Close: Path by icon("M5,6.4 L6.4,5 L12,10.6 L17.6,5 L19,6.4 L13.4,12 L19,17.6 L17.6,19 L12,13.4 L6.4,19 L5,17.6 L10.6,12 Z")
    val Minimize: Path by icon("M5,15 H19 V17.5 H5 Z")
    val Maximize: Path by icon("M4,5 H20 V19 H4 Z M6,8.5 V17 H18 V8.5 Z")
    val Menu: Path by icon("M3,5 H21 V7.5 H3 Z M3,10.8 H21 V13.2 H3 Z M3,16.5 H21 V19 H3 Z")
    val Full: Path by icon("M3,3 H10 V5.5 H5.5 V10 H3 Z M14,3 H21 V10 H18.5 V5.5 H14 Z M3,14 H5.5 V18.5 H10 V21 H3 Z M18.5,14 H21 V21 H14 V18.5 H18.5 Z")
    val Tune: Path by icon("M3,6 H9 V4 H12 V10 H9 V8 H3 Z M14,6 H21 V8 H14 Z M3,16 H12 V18 H3 Z M14,14 H17 V16 H21 V18 H17 V20 H14 Z")
    val Plus: Path by icon("M10.6,4 H13.4 V10.6 H20 V13.4 H13.4 V20 H10.6 V13.4 H4 V10.6 H10.6 Z")
    val Lyrics: Path by icon("M3,4 H21 V6.2 H3 Z M6,8.6 H18 V10.8 H6 Z M3,13.2 H21 V15.4 H3 Z M7.5,17.8 H16.5 V20 H7.5 Z")
    val Dots: Path by icon("M5,9.5 A2.5,2.5 0 1 1 5,14.5 A2.5,2.5 0 1 1 5,9.5 Z M12,9.5 A2.5,2.5 0 1 1 12,14.5 A2.5,2.5 0 1 1 12,9.5 Z M19,9.5 A2.5,2.5 0 1 1 19,14.5 A2.5,2.5 0 1 1 19,9.5 Z")
    val Flow: Path by icon("M7,4 H17 V20 H7 Z M1,6 L5,7.4 V16.6 L1,18 Z M23,6 L19,7.4 V16.6 L23,18 Z")
    val Speaker: Path by icon("M3,9 H7 L12,4.5 V19.5 L7,15 H3 Z")
    val Chevron: Path by icon("M8,5 L10.2,5 L17,12 L10.2,19 L8,19 L14.6,12 Z")
    val Lock: Path by icon("M6,10 V7.5 A6,6 0 0 1 18,7.5 V10 H20 V21 H4 V10 Z M8.6,10 H15.4 V7.5 A3.4,3.4 0 0 0 8.6,7.5 Z")
    val Check: Path by icon("M3.5,12.5 L6,10 L10,14 L18.5,5 L21,7.5 L10,19 Z")
    val Drag: Path by icon("M4,7 H20 V9 H4 Z M4,11 H20 V13 H4 Z M4,15 H20 V17 H4 Z")
    val Moon: Path by icon("M12.5,3 A9,9 0 1 0 21,15.5 A7,7 0 1 1 12.5,3 Z")
    val Star: Path by icon("M12,2.5 L14.9,8.6 L21.5,9.5 L16.7,14.1 L17.9,20.7 L12,17.5 L6.1,20.7 L7.3,14.1 L2.5,9.5 L9.1,8.6 Z")
    val Sort: Path by icon("M3,6 H21 V8.2 H3 Z M3,11 H15 V13.2 H3 Z M3,16 H9 V18.2 H3 Z")
    val Mic: Path by icon("M12,3 A3,3 0 0 1 15,6 V12 A3,3 0 0 1 9,12 V6 A3,3 0 0 1 12,3 Z M6,11.5 H7.8 A4.2,4.2 0 0 0 16.2,11.5 H18 A6,6 0 0 1 12.9,17.4 V20 H15.5 V21.6 H8.5 V20 H11.1 V17.4 A6,6 0 0 1 6,11.5 Z")
    val Camera: Path by icon("M4,7 H8 L9.6,5 H14.4 L16,7 H20 A2,2 0 0 1 22,9 V18 A2,2 0 0 1 20,20 H4 A2,2 0 0 1 2,18 V9 A2,2 0 0 1 4,7 Z M12,9.5 A4,4 0 1 0 12,17.5 A4,4 0 1 0 12,9.5 Z M12,11.3 A2.2,2.2 0 1 1 12,15.7 A2.2,2.2 0 1 1 12,11.3 Z")
}

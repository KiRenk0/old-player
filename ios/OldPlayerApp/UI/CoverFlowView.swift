import OldPlayerCore
import SwiftUI

/// Authentic 3D Cover Flow with native double-sided Y-axis flip (0° -> 180°) to the classic tracklist back card.
struct CoverFlowView: View {
    @EnvironmentObject private var store: PlayerStore
    let albums: [AlbumGroup]
    @Binding var selectedIndex: Int
    @Binding var isFlipped: Bool
    var showBottomLabel: Bool = true
    var backCardCompact: Bool = false

    @State private var dragOffset: CGFloat = 0
    @State private var flipDegrees: Double = 0

    private var flipFraction: Double {
        min(1.0, max(0.0, flipDegrees / 180.0))
    }

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            let cardSide = min(h * (showBottomLabel ? 0.56 : 0.68), w * 0.48)
            let spacing = cardSide * 0.42

            ZStack {
                Color.black
                    .contentShape(Rectangle())
                    .onTapGesture {
                        if isFlipped {
                            setFlipped(false)
                        }
                    }

                if albums.isEmpty {
                    Text(Tr("暂无专辑", "No albums"))
                        .foregroundColor(.white.opacity(0.6))
                        .font(.system(size: 16))
                } else {
                    ZStack {
                        let clampedIndex = min(max(0, selectedIndex), albums.count - 1)
                        let virtualPos = Double(clampedIndex) - Double(dragOffset / max(cardSide * 0.85, 1))
                        let rangeStart = max(0, clampedIndex - 6)
                        let rangeEnd = min(albums.count - 1, clampedIndex + 6)

                        ForEach(rangeStart...rangeEnd, id: \.self) { idx in
                            let diff = Double(idx) - virtualPos
                            let absDiff = abs(diff)
                            let isCenter = idx == clampedIndex

                            if isCenter {
                                centerCard(
                                    album: albums[idx],
                                    side: cardSide,
                                    diff: diff,
                                    spacing: spacing
                                )
                                .zIndex(100)
                            } else {
                                sideCard(
                                    album: albums[idx],
                                    side: cardSide,
                                    diff: diff,
                                    absDiff: absDiff,
                                    spacing: spacing
                                )
                                .zIndex(Double(50 - Int(absDiff * 5)))
                                .onTapGesture {
                                    if isFlipped {
                                        setFlipped(false)
                                    } else {
                                        withAnimation(.spring(response: 0.36, dampingFraction: 0.84)) {
                                            selectedIndex = idx
                                        }
                                    }
                                }
                            }
                        }
                    }
                    .frame(width: w, height: h)
                    .contentShape(Rectangle())
                    .gesture(
                        DragGesture(minimumDistance: 12)
                            .onChanged { value in
                                guard !isFlipped else { return }
                                dragOffset = value.translation.width
                            }
                            .onEnded { value in
                                guard !isFlipped else { return }
                                let step = -Int((value.predictedEndTranslation.width / max(cardSide * 0.72, 1)).rounded())
                                let clamped = min(max(0, selectedIndex + step), max(0, albums.count - 1))
                                withAnimation(.spring(response: 0.38, dampingFraction: 0.82)) {
                                    selectedIndex = clamped
                                    dragOffset = 0
                                }
                            }
                    )

                    if showBottomLabel, let cur = albums[safe: min(max(0, selectedIndex), albums.count - 1)] {
                        VStack(spacing: 2) {
                            Spacer()
                            Text(cur.title)
                                .font(.system(size: 16, weight: .bold))
                                .foregroundColor(.white)
                                .lineLimit(1)
                            Text(cur.subtitle)
                                .font(.system(size: 13))
                                .foregroundColor(Color(hex: 0xA8AEB6))
                                .lineLimit(1)
                        }
                        .padding(.horizontal, 68)
                        .padding(.bottom, 12)
                        .opacity(max(0.0, 1.0 - flipFraction * 2.2))
                        .allowsHitTesting(false)
                    }
                }
            }
        }
        .onChange(of: isFlipped) { _, newValue in
            withAnimation(.timingCurve(0.25, 0.1, 0.25, 1.0, duration: 0.56)) {
                flipDegrees = newValue ? 180.0 : 0.0
            }
        }
        .onAppear {
            flipDegrees = isFlipped ? 180.0 : 0.0
        }
    }

    private func setFlipped(_ value: Bool) {
        isFlipped = value
    }

    @ViewBuilder
    private func centerCard(album: AlbumGroup, side: CGFloat, diff: Double, spacing: CGFloat) -> some View {
        let baseAngle = max(-62.0, min(62.0, -diff * 58.0))
        let angle = baseAngle + flipDegrees
        let showBack = flipDegrees >= 90.0
        let liftArc = sin(flipFraction * .pi) * 26.0
        let backScale = backCardCompact ? 1.18 : 1.06
        let currentScale = 1.0 + (backScale - 1.0) * flipFraction
        let xShift = diff * spacing * 1.6

        ZStack {
            if !showBack {
                VStack(spacing: 2) {
                    TrackArtworkView(track: album.coverTrack)
                        .frame(width: side, height: side)
                        .overlay(Rectangle().stroke(Color.white.opacity(0.18), lineWidth: 0.5))
                        .shadow(color: .black.opacity(0.75), radius: 14, y: 6)
                    TrackArtworkView(track: album.coverTrack)
                        .frame(width: side, height: side)
                        .scaleEffect(y: -1)
                        .frame(width: side, height: side * 0.26, alignment: .top)
                        .clipped()
                        .mask(LinearGradient(colors: [.white.opacity(0.35), .clear], startPoint: .top, endPoint: .bottom))
                }
                .offset(y: side * 0.13)
            } else {
                backCard(album: album, width: backCardCompact ? side * 1.38 : side * 1.08, height: side * 1.08)
                    .scaleEffect(x: -1) // Counter-mirror because container is rotated 180° around Y.
                    .shadow(color: .black.opacity(0.8), radius: 18, y: 8)
            }
        }
        .scaleEffect(currentScale)
        .offset(x: xShift, y: -liftArc)
        .rotation3DEffect(.degrees(angle), axis: (x: 0, y: 1, z: 0), perspective: 0.45)
        .onTapGesture {
            if !showBack {
                setFlipped(true)
            }
        }
    }

    @ViewBuilder
    private func sideCard(album: AlbumGroup, side: CGFloat, diff: Double, absDiff: Double, spacing: CGFloat) -> some View {
        let sign: Double = diff >= 0 ? 1.0 : -1.0
        let angle = -sign * min(64.0, 50.0 + absDiff * 4.0)
        let retreatX = sign * flipFraction * side * 0.34
        let xOffset = sign * (side * 0.56 + (absDiff - 0.1) * spacing) + retreatX
        let scale = max(0.68, 0.88 - absDiff * 0.04)
        let dimOpacity = max(0.18, 1.0 - flipFraction * 0.65 - absDiff * 0.09)

        VStack(spacing: 2) {
            TrackArtworkView(track: album.coverTrack)
                .frame(width: side, height: side)
                .overlay(Rectangle().stroke(Color.white.opacity(0.1), lineWidth: 0.5))
            TrackArtworkView(track: album.coverTrack)
                .frame(width: side, height: side)
                .scaleEffect(y: -1)
                .frame(width: side, height: side * 0.24, alignment: .top)
                .clipped()
                .mask(LinearGradient(colors: [.white.opacity(0.28), .clear], startPoint: .top, endPoint: .bottom))
        }
        .offset(y: side * 0.12)
        .scaleEffect(scale)
        .rotation3DEffect(.degrees(angle), axis: (x: 0, y: 1, z: 0), perspective: 0.48)
        .offset(x: xOffset)
        .opacity(dimOpacity)
    }

    private func backCard(album: AlbumGroup, width: CGFloat, height: CGFloat) -> some View {
        VStack(spacing: 0) {
            // Glossy silver-white top bar with circular 'i' flip-back button
            Button {
                setFlipped(false)
            } label: {
                HStack(spacing: 10) {
                    TrackArtworkView(track: album.coverTrack)
                        .frame(width: 34, height: 34)
                        .border(Color.black.opacity(0.35), width: 1)
                    VStack(alignment: .leading, spacing: 1) {
                        Text(album.title)
                            .font(.system(size: 13.5, weight: .bold))
                            .foregroundColor(Color(hex: 0x14181E))
                            .lineLimit(1)
                        Text(album.subtitle)
                            .font(.system(size: 11.5))
                            .foregroundColor(Color(hex: 0x555D67))
                            .lineLimit(1)
                    }
                    Spacer()
                    ZStack {
                        Circle()
                            .fill(Color.white.opacity(0.35))
                            .frame(width: 22, height: 22)
                            .overlay(Circle().stroke(Color(hex: 0x586372), lineWidth: 1.3))
                        Text("i")
                            .font(.system(size: 12, weight: .bold, design: .serif))
                            .foregroundColor(Color(hex: 0x4E5866))
                    }
                }
                .padding(.horizontal, 10)
                .padding(.vertical, 7)
                .background(vGrad((0.0, 0xFFFFFF), (0.45, 0xE8ECF1), (0.5, 0xD5DBE3), (1.0, 0xDFE4EB)))
                .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0xAEB6C0)), alignment: .bottom)
            }
            .buttonStyle(.plain)

            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(Array(album.tracks.enumerated()), id: \.element.id) { idx, t in
                        let isCurrent = t.id == store.currentTrack?.id
                        Button {
                            store.play(tracks: album.tracks, startIndex: idx)
                        } label: {
                            HStack(spacing: 0) {
                                Text(t.trackNo > 0 ? "\(t.trackNo)" : "")
                                    .font(.system(size: 12))
                                    .foregroundColor(Color(hex: 0x7F858C))
                                    .frame(width: 30, alignment: .trailing)
                                    .padding(.trailing, 6)
                                Rectangle()
                                    .fill(Color(hex: 0xE2E6EC))
                                    .frame(width: 1)
                                HStack(spacing: 5) {
                                    if isCurrent {
                                        Image(systemName: "speaker.wave.2.fill")
                                            .font(.system(size: 11))
                                            .foregroundColor(Color(hex: 0x1D64D0))
                                    }
                                    Text(t.displayTitle)
                                        .font(.system(size: 13, weight: .semibold))
                                        .foregroundColor(isCurrent ? Color(hex: 0x1D64D0) : Color(hex: 0x1C2026))
                                        .lineLimit(1)
                                }
                                .padding(.horizontal, 8)
                                Spacer()
                                Rectangle()
                                    .fill(Color(hex: 0xE2E6EC))
                                    .frame(width: 1)
                                Text(t.durationText)
                                    .font(.system(size: 11.5))
                                    .foregroundColor(Color(hex: 0x7F858C))
                                    .frame(width: 46, alignment: .trailing)
                                    .padding(.trailing, 7)
                            }
                            .frame(height: 34)
                            .background(idx % 2 == 1 ? Color(hex: 0xF1F3F6) : Color.white)
                            .overlay(Rectangle().frame(height: 1).foregroundColor(Color(hex: 0xDCE0E6)), alignment: .bottom)
                        }
                        .buttonStyle(.plain)
                    }
                }
            }
            .background(Color.white)
        }
        .frame(width: width, height: height)
        .border(Color(hex: 0x666E78), width: 1)
    }
}

private extension Array {
    subscript(safe index: Int) -> Element? {
        indices.contains(index) ? self[index] : nil
    }
}

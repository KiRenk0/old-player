import OldPlayerCore
import QuartzCore
import SwiftUI
import UIKit

/// Weak bridge so `CADisplayLink` never retains `CoverFlowPhysics`.
private final class DisplayLinkProxy: NSObject {
    weak var owner: CoverFlowPhysics?

    init(owner: CoverFlowPhysics) {
        self.owner = owner
    }

    @objc func tick(_ link: CADisplayLink) {
        let ts = link.timestamp
        MainActor.assumeIsolated {
            owner?.step(timestamp: ts)
        }
    }
}

/// Frame-synchronized Cover Flow spring physics & flip controller.
/// Drives a continuous `Double` scroll position and flip progress via `CADisplayLink`
/// (60–120 Hz ProMotion) and pauses automatically when idle.
@MainActor
private final class CoverFlowPhysics: ObservableObject {
    @Published private(set) var position: Double = 0
    @Published private(set) var flipProgress: Double = 0

    private(set) var targetIndex: Int = 0
    private(set) var flippedIndex: Int = 0
    private(set) var isDragging: Bool = false

    var onLiveIndexChange: ((Int) -> Void)?

    private var count: Int = 0
    private var velocity: Double = 0
    private var flipTarget: Double = 0
    private var lastTimestamp: CFTimeInterval?
    private var dragStartPosition: Double = 0
    private var lastReportedIndex: Int = 0
    private var displayLink: CADisplayLink?

    private static let springOmega: Double = 10.5
    private static let flipOpenDuration: Double = 0.56
    private static let flipCloseDuration: Double = 0.50

    deinit {
        displayLink?.invalidate()
    }

    func configure(count: Int) {
        self.count = max(0, count)
        let maxIdx = Double(max(0, self.count - 1))
        position = min(max(0, position), maxIdx)
        targetIndex = min(max(0, targetIndex), max(0, self.count - 1))
        flippedIndex = min(max(0, flippedIndex), max(0, self.count - 1))
        lastReportedIndex = targetIndex
        if self.count == 0 {
            stopDisplayLink()
        }
    }

    func snapTo(_ index: Int) {
        let clamped = clampIndex(index)
        targetIndex = clamped
        position = Double(clamped)
        velocity = 0
        lastReportedIndex = clamped
        stopIfIdle()
    }

    func animateTo(_ index: Int) {
        guard count > 0 else { return }
        let clamped = clampIndex(index)
        targetIndex = clamped
        lastReportedIndex = clamped
        startDisplayLink()
    }

    func setFlipped(_ open: Bool, animated: Bool) {
        if open && count > 0 {
            position = Double(targetIndex)
            velocity = 0
            flippedIndex = targetIndex
        }
        flipTarget = open ? 1.0 : 0.0
        if animated {
            startDisplayLink()
        } else {
            flipProgress = flipTarget
            stopIfIdle()
        }
    }

    func beginDrag() {
        guard !isDragging else { return }
        stopDisplayLink()
        isDragging = true
        velocity = 0
        dragStartPosition = position
        lastReportedIndex = clampIndex(Int(position.rounded()))
    }

    func updateDrag(translationX: CGFloat, dragUnit: CGFloat) {
        guard count > 0 else { return }
        let unit = Double(max(dragUnit, 1))
        let raw = dragStartPosition - Double(translationX) / unit
        let maxIdx = Double(count - 1)
        if raw < 0 {
            position = max(-0.42, raw * 0.32)
        } else if raw > maxIdx {
            position = min(maxIdx + 0.42, maxIdx + (raw - maxIdx) * 0.32)
        } else {
            position = raw
        }
        let nearest = clampIndex(Int(position.rounded()))
        if nearest != lastReportedIndex {
            lastReportedIndex = nearest
            targetIndex = nearest
            onLiveIndexChange?(nearest)
        }
    }

    func endDrag(translationX: CGFloat, velocityX: CGFloat, dragUnit: CGFloat) {
        isDragging = false
        guard count > 0 else { return }
        let unit = Double(max(dragUnit, 1))
        let v = max(-28.0, min(28.0, -Double(velocityX) / unit))
        let projected = position + v * 0.24
        var target = clampIndex(Int(projected.rounded()))
        let startIdx = clampIndex(Int(dragStartPosition.rounded()))

        // Assist short deliberate swipes across a single cover.
        if target == startIdx && abs(Double(translationX)) > unit * 0.24 && abs(v) < 1.5 {
            target = clampIndex(startIdx + (translationX < 0 ? 1 : -1))
        }

        velocity = v
        targetIndex = target
        if target != lastReportedIndex {
            lastReportedIndex = target
            onLiveIndexChange?(target)
        }
        startDisplayLink()
    }

    func stop() {
        stopDisplayLink()
    }

    func step(timestamp: CFTimeInterval) {
        let dt: Double
        if let last = lastTimestamp {
            dt = min(0.05, max(0.001, timestamp - last))
        } else {
            dt = 1.0 / 60.0
        }
        lastTimestamp = timestamp

        var scrollActive = false
        if !isDragging && count > 0 {
            let target = Double(targetIndex)
            let dist = target - position
            if abs(dist) < 0.0005 && abs(velocity) < 0.002 {
                if position != target {
                    position = target
                }
                velocity = 0
            } else {
                let omega = Self.springOmega
                let accel = omega * omega * dist - 2.0 * omega * velocity
                velocity += accel * dt
                let maxIdx = Double(max(0, count - 1))
                position = min(maxIdx + 0.55, max(-0.55, position + velocity * dt))
                scrollActive = true
            }
        }

        var flipActive = false
        if flipProgress != flipTarget {
            let duration = flipTarget > flipProgress ? Self.flipOpenDuration : Self.flipCloseDuration
            if flipTarget > flipProgress {
                flipProgress = min(flipTarget, flipProgress + dt / duration)
            } else {
                flipProgress = max(flipTarget, flipProgress - dt / duration)
            }
            flipActive = flipProgress != flipTarget
        }

        if !scrollActive && !flipActive {
            stopDisplayLink()
        }
    }

    private func clampIndex(_ index: Int) -> Int {
        guard count > 0 else { return 0 }
        return min(max(0, index), count - 1)
    }

    private func startDisplayLink() {
        guard displayLink == nil else { return }
        lastTimestamp = nil
        let proxy = DisplayLinkProxy(owner: self)
        let link = CADisplayLink(target: proxy, selector: #selector(DisplayLinkProxy.tick(_:)))
        link.preferredFrameRateRange = CAFrameRateRange(minimum: 60, maximum: 120, preferred: 120)
        link.add(to: .main, forMode: .common)
        displayLink = link
    }

    private func stopIfIdle() {
        let scrollIdle = isDragging || (abs(Double(targetIndex) - position) < 0.0005 && abs(velocity) < 0.002)
        let flipIdle = flipProgress == flipTarget
        if scrollIdle && flipIdle {
            stopDisplayLink()
        }
    }

    private func stopDisplayLink() {
        displayLink?.invalidate()
        displayLink = nil
        lastTimestamp = nil
    }
}

private func easeInOutCubic(_ t: Double) -> Double {
    t < 0.5 ? 4.0 * t * t * t : 1.0 - pow(-2.0 * t + 2.0, 3.0) / 2.0
}

/// Authentic 3D Cover Flow with unified continuous scroll physics, smoothstep Y-axis rotation,
/// floating-point z-ordering, far-edge enter/exit fade, and double-sided Y-axis flip (0° -> 180°)
/// to the classic tracklist back card.
struct CoverFlowView: View {
    @EnvironmentObject private var store: PlayerStore
    let albums: [AlbumGroup]
    @Binding var selectedIndex: Int
    @Binding var isFlipped: Bool
    var showBottomLabel: Bool = true
    var backCardCompact: Bool = false

    @StateObject private var physics = CoverFlowPhysics()

    var body: some View {
        let flipFraction = easeInOutCubic(min(1.0, max(0.0, physics.flipProgress)))

        GeometryReader { geo in
            let w = geo.size.width
            let h = geo.size.height
            let cardSide = min(h * (showBottomLabel ? 0.56 : 0.68), w * 0.48)
            let dragUnit = max(cardSide * 0.55, 60)

            ZStack {
                Color.black
                    .contentShape(Rectangle())
                    .onTapGesture {
                        if isFlipped {
                            isFlipped = false
                        }
                    }

                if albums.isEmpty {
                    Text(Tr("暂无专辑", "No albums"))
                        .foregroundColor(.white.opacity(0.6))
                        .font(.system(size: 16))
                } else {
                    let maxIdx = albums.count - 1
                    let centerIdx = min(max(0, Int(physics.position.rounded())), maxIdx)
                    let rangeStart = max(0, centerIdx - 7)
                    let rangeEnd = min(maxIdx, centerIdx + 7)

                    ZStack {
                        ForEach(rangeStart...rangeEnd, id: \.self) { idx in
                            let d = Double(idx) - physics.position
                            coverCard(
                                album: albums[idx],
                                idx: idx,
                                side: cardSide,
                                d: d,
                                flipFraction: flipFraction
                            )
                        }
                    }
                    .frame(width: w, height: h)
                    .contentShape(Rectangle())
                    .simultaneousGesture(
                        DragGesture(minimumDistance: isFlipped ? 10_000 : 8)
                            .onChanged { value in
                                guard !isFlipped else { return }
                                if !physics.isDragging {
                                    physics.beginDrag()
                                }
                                physics.updateDrag(translationX: value.translation.width, dragUnit: dragUnit)
                            }
                            .onEnded { value in
                                guard !isFlipped else { return }
                                physics.endDrag(
                                    translationX: value.translation.width,
                                    velocityX: value.velocity.width,
                                    dragUnit: dragUnit
                                )
                            }
                    )

                    if showBottomLabel, let cur = albums[safe: centerIdx] {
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
        .clipped()
        .onAppear {
            physics.onLiveIndexChange = { liveIdx in
                if selectedIndex != liveIdx {
                    selectedIndex = liveIdx
                }
            }
            physics.configure(count: albums.count)
            let clamped = albums.isEmpty ? 0 : min(max(0, selectedIndex), albums.count - 1)
            physics.snapTo(clamped)
            physics.setFlipped(isFlipped, animated: false)
        }
        .onDisappear {
            physics.stop()
        }
        .onChange(of: albums.count) { _, newCount in
            physics.configure(count: newCount)
            if newCount > 0 {
                let clamped = min(max(0, selectedIndex), newCount - 1)
                if selectedIndex != clamped {
                    selectedIndex = clamped
                }
            } else if selectedIndex != 0 {
                selectedIndex = 0
            }
        }
        .onChange(of: selectedIndex) { _, newValue in
            guard !physics.isDragging, newValue != physics.targetIndex else { return }
            if isFlipped {
                isFlipped = false
            }
            physics.animateTo(newValue)
        }
        .onChange(of: isFlipped) { _, newValue in
            physics.setFlipped(newValue, animated: true)
        }
    }

    @ViewBuilder
    private func coverCard(
        album: AlbumGroup,
        idx: Int,
        side: CGFloat,
        d: Double,
        flipFraction: Double
    ) -> some View {
        let absD = abs(d)
        let sign: Double = d >= 0 ? 1.0 : -1.0
        let t = min(1.0, absD)
        let beyond = max(0.0, absD - 1.0)
        // Smoothstep gives C1 continuity at d = 0 and |d| = 1.
        let u = t * t * (3.0 - 2.0 * t)

        let isFlippedCard = flipFraction > 0.001 && idx == physics.flippedIndex

        let centerGap = 0.84
        let stackStep = 0.25
        let xUnit = (centerGap - stackStep) * (2.0 * t - t * t) + stackStep * t + beyond * stackStep
        let retreatX = isFlippedCard ? 0.0 : sign * flipFraction * side * 0.34
        let xOffset = isFlippedCard ? 0.0 : sign * xUnit * side + retreatX

        let baseAngle = -sign * 68.0 * u
        let flipDegrees = flipFraction * 180.0
        let totalAngle = isFlippedCard ? flipDegrees : baseAngle
        let showBack = isFlippedCard && flipDegrees >= 90.0

        let baseScale = 1.0 - 0.20 * u
        let backScale = backCardCompact ? 1.18 : 1.06
        let currentScale = isFlippedCard
            ? (1.0 + (backScale - 1.0) * flipFraction)
            : baseScale * (1.0 - 0.08 * flipFraction)

        let liftArc = isFlippedCard ? sin(flipFraction * .pi) * 22.0 : 0.0
        let shade = isFlippedCard
            ? (1.0 - abs(cos(flipDegrees * .pi / 180.0))) * 0.22
            : min(0.85, 0.22 * u + flipFraction * 0.62)
        let edgeAlpha = isFlippedCard ? 1.0 : max(0.0, min(1.0, (6.8 - absD) / 2.0))
        let zOrder = isFlippedCard ? 200.0 : 100.0 - absD * 10.0

        ZStack {
            if !showBack {
                VStack(spacing: 2) {
                    TrackArtworkView(track: album.coverTrack)
                        .frame(width: side, height: side)
                        .overlay(Rectangle().stroke(Color.white.opacity(0.16), lineWidth: 0.5))
                        .shadow(color: .black.opacity(0.75 * (1.0 - 0.5 * u)), radius: 14, y: 6)
                    TrackArtworkView(track: album.coverTrack)
                        .frame(width: side, height: side)
                        .scaleEffect(y: -1)
                        .frame(width: side, height: side * 0.26, alignment: .top)
                        .clipped()
                        .mask(
                            LinearGradient(
                                colors: [.white.opacity(0.34 - 0.06 * u), .clear],
                                startPoint: .top,
                                endPoint: .bottom
                            )
                        )
                }
                .overlay(
                    Color.black
                        .opacity(shade)
                        .allowsHitTesting(false)
                )
                .offset(y: side * 0.13)
            } else {
                backCard(
                    album: album,
                    width: backCardCompact ? side * 1.38 : side * 1.08,
                    height: side * 1.08
                )
                .overlay(
                    Color.black
                        .opacity(shade)
                        .allowsHitTesting(false)
                )
                .scaleEffect(x: -1) // Counter-mirror because container is rotated 180° around Y.
                .shadow(color: .black.opacity(0.8), radius: 18, y: 8)
            }
        }
        .scaleEffect(currentScale)
        .rotation3DEffect(.degrees(totalAngle), axis: (x: 0, y: 1, z: 0), perspective: 0.42)
        .offset(x: xOffset, y: -liftArc)
        .opacity(edgeAlpha)
        .zIndex(zOrder)
        .onTapGesture {
            if isFlipped {
                if !isFlippedCard {
                    isFlipped = false
                }
            } else if idx == physics.targetIndex && absD < 0.25 {
                isFlipped = true
            } else {
                physics.animateTo(idx)
                selectedIndex = idx
            }
        }
    }

    private func backCard(album: AlbumGroup, width: CGFloat, height: CGFloat) -> some View {
        VStack(spacing: 0) {
            // Glossy silver-white top bar with circular 'i' flip-back button
            Button {
                isFlipped = false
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

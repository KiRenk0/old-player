import OldPlayerCore
import SwiftUI

struct WaveformSeekBar: View {
    let progress: Double
    let peaks: [Float]?
    let accent: Color
    let trackColor: Color
    let onSeek: (Double) -> Void

    var body: some View {
        GeometryReader { geo in
            Canvas { ctx, size in
                let count = (peaks?.count ?? 0) > 8 ? peaks!.count : 96
                let step = size.width / CGFloat(count)
                let barW = max(1.5, step * 0.66)
                let midY = size.height * 0.5
                let maxHalf = size.height * 0.44
                let cut = CGFloat(min(1, max(0, progress))) * size.width
                for i in 0..<count {
                    let m: CGFloat = (peaks?.count ?? 0) > 8
                        ? CGFloat(min(1, max(0.08, peaks![i])))
                        : CGFloat(0.22 + 0.18 * abs(sin(Double(i) * 0.37)))
                    let half = m * maxHalf
                    let x = CGFloat(i) * step + (step - barW) * 0.5
                    let played = x + barW * 0.5 <= cut
                    let rect = CGRect(x: x, y: midY - half, width: barW, height: half * 2)
                    ctx.fill(Path(roundedRect: rect, cornerRadius: 1.5), with: .color(played ? accent : trackColor))
                }
                let headX = min(max(0, size.width - 2), max(0, cut - 1))
                ctx.fill(Path(CGRect(x: headX, y: 0, width: 2, height: size.height)), with: .color(.white))
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in
                        guard geo.size.width > 0 else { return }
                        onSeek(min(1, max(0, Double(value.location.x / geo.size.width))))
                    }
            )
        }
        .frame(height: 28)
        .accessibilityLabel(Tr("波形进度条", "Waveform seek bar"))
    }
}

struct MeterPanelView: View {
    let mode: MeterMode
    let accent: Color
    let background: Color
    let lowSpec: Bool
    @EnvironmentObject private var store: PlayerStore
    @State private var analyser = MeterAnalyser()
    @State private var frame: MeterFrame = MeterAnalyser().snapshot()
    @State private var leftBuf = [Float](repeating: 0, count: 1024)
    @State private var rightBuf = [Float](repeating: 0, count: 1024)

    var body: some View {
        let interval = lowSpec ? 0.066 : 0.033
        let shown: MeterMode = mode == .off ? .all : mode
        VStack(alignment: .leading, spacing: 3) {
            Text(label(shown))
                .font(.system(size: 9.5, weight: .semibold))
                .foregroundColor(.secondary)
            TimelineView(.periodic(from: .now, by: interval)) { _ in
                Canvas { ctx, size in
                    switch shown {
                    case .vuPeak:
                        drawVu(ctx: ctx, size: size, x0: 0, w: size.width, h: size.height)
                    case .spectrum:
                        drawSpectrum(ctx: ctx, x0: 0, w: size.width, h: size.height)
                    case .spectrogram:
                        drawSpectrogram(ctx: ctx, x0: 0, w: size.width, h: size.height, stepY: lowSpec ? 2 : 1)
                    default:
                        let third = (size.width - 16) / 3
                        drawVu(ctx: ctx, size: size, x0: 0, w: third, h: size.height)
                        drawSpectrum(ctx: ctx, x0: third + 8, w: third, h: size.height)
                        drawSpectrogram(ctx: ctx, x0: (third + 8) * 2, w: third, h: size.height, stepY: lowSpec ? 2 : 1)
                    }
                }
            }
        }
        .padding(.horizontal, 8)
        .padding(.vertical, 5)
        .frame(height: 84)
        .background(background)
        .cornerRadius(4)
        .onReceive(Timer.publish(every: interval, on: .main, in: .common).autoconnect()) { _ in
            guard store.playbackState != .paused else { return }
            let ok = store.audio.audioTap.read(into: &leftBuf, outRight: &rightBuf)
            if !ok {
                for i in leftBuf.indices { leftBuf[i] = 0 }
                for i in rightBuf.indices { rightBuf[i] = 0 }
            }
            frame = analyser.step(left: leftBuf, right: rightBuf, sampleRate: store.audio.audioTap.sampleRate, dt: interval)
        }
    }

    private func label(_ m: MeterMode) -> String {
        switch m {
        case .vuPeak: return "VU / PEAK"
        case .spectrum: return Tr("频谱", "SPECTRUM")
        case .spectrogram: return Tr("声谱图", "SPECTROGRAM")
        default: return Tr("仪表板", "METERS")
        }
    }

    private func drawVu(ctx: GraphicsContext, size: CGSize, x0: CGFloat, w: CGFloat, h: CGFloat) {
        guard w >= 20, h >= 12 else { return }
        let barH = max(4, (h - 6) / 2)
        func channel(y: CGFloat, vu: Float, pk: Float, hold: Float, clip: Bool) {
            let bw = max(10, w - 10)
            ctx.fill(Path(CGRect(x: x0, y: y, width: bw, height: barH)), with: .color(.gray.opacity(0.25)))
            let segs = max(8, Int(bw / 7))
            let sw = bw / CGFloat(segs)
            for i in 0..<segs {
                let frac = Float(i + 1) / Float(segs)
                if frac > pk && frac > vu { continue }
                let col: Color = frac > 0.9 ? Color(hex: 0xE84343) : (frac > 0.72 ? Color(hex: 0xF0B429) : accent)
                ctx.fill(Path(CGRect(x: x0 + CGFloat(i) * sw + 0.5, y: y + 1, width: max(1, sw - 1.5), height: barH - 2)), with: .color(col.opacity(frac <= vu ? 0.95 : 0.6)))
            }
            let hx = x0 + CGFloat(min(1, max(0, hold))) * bw
            ctx.fill(Path(CGRect(x: min(x0 + bw - 2, max(x0, hx)), y: y, width: 2, height: barH)), with: .color(.white))
            ctx.fill(Path(ellipseIn: CGRect(x: x0 + w - 7, y: y + barH * 0.5 - 3.5, width: 7, height: 7)), with: .color(clip ? Color(hex: 0xFF3B3B) : .gray.opacity(0.3)))
        }
        channel(y: 0, vu: frame.vuLeft, pk: frame.peakLeft, hold: frame.holdLeft, clip: frame.clipLeft)
        channel(y: barH + 6, vu: frame.vuRight, pk: frame.peakRight, hold: frame.holdRight, clip: frame.clipRight)
    }

    private func drawSpectrum(ctx: GraphicsContext, x0: CGFloat, w: CGFloat, h: CGFloat) {
        guard w >= 20, h >= 8 else { return }
        let bands = frame.spectrum.count
        let step = w / CGFloat(bands)
        let bw = max(1, step * 0.72)
        for i in 0..<bands {
            let x = x0 + CGFloat(i) * step
            let bh = CGFloat(min(1, max(0, frame.spectrum[i]))) * h
            ctx.fill(Path(CGRect(x: x, y: h - bh, width: bw, height: bh)), with: .color(accent))
            let py = h - CGFloat(min(1, max(0, frame.spectrumPeaks[i]))) * h
            ctx.fill(Path(CGRect(x: x, y: min(h - 1.5, max(0, py)), width: bw, height: 1.5)), with: .color(.white))
        }
    }

    private func drawSpectrogram(ctx: GraphicsContext, x0: CGFloat, w: CGFloat, h: CGFloat, stepY: Int) {
        guard w >= 20, h >= 8 else { return }
        let cols = MeterAnalyser.spectrogramColumns
        let bands = MeterAnalyser.spectrumBands
        let cw = w / CGFloat(cols)
        let ch = h / CGFloat(bands)
        for c in 0..<cols {
            let idx = ((frame.spectrogramHead + c) % cols) * bands
            let x = x0 + CGFloat(c) * cw
            var b = 0
            while b < bands {
                let v = frame.spectrogram[idx + b]
                if v >= 0.08 {
                    let col: Color = v > 0.78 ? Color(hex: 0xFFF0B8).opacity(Double(v)) : accent.opacity(Double(v) * 0.92)
                    ctx.fill(Path(CGRect(x: x, y: h - CGFloat(b + stepY) * ch, width: cw + 0.5, height: ch * CGFloat(stepY) + 0.5)), with: .color(col))
                }
                b += stepY
            }
        }
    }
}

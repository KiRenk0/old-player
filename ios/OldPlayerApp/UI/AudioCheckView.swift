import AVFoundation
import OldPlayerCore
import SwiftUI
import os

struct AudioCheckView: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    @State private var lines = [String]()
    var body: some View {
        List {
            ToolStatus(desk: desk)
            Text(Tr("完整解码每个文件。对于有校验和的 FLAC，还会核对音频内容。", "Decode each file to the end and verify embedded FLAC checksums when available."))
            Button(Tr("开始检查", "Check Files")) {
                lines = []
                let access = desk.access
                desk.run {
                    var seen = Set<String>()
                    var bad = 0
                    for song in songs where seen.insert(song.uri).inserted {
                        try Task.checkCancellation()
                        do {
                            let result = try await FileDesk.background {
                                try access.use([song]) {
                                    guard let url = URL(string: song.uri) else { throw CocoaError(.fileReadNoPermission) }
                                    return try AudioJobs.check(url)
                                }
                            }
                            lines.append(song.fileName + " · " + result)
                        } catch { bad += 1; lines.append(song.fileName + " · " + error.localizedDescription) }
                    }
                    return Tr("已检查 \(seen.count) 个，有问题 \(bad) 个", "Checked \(seen.count), problems in \(bad)")
                }
            }.disabled(desk.busy)
            ForEach(lines.indices, id: \.self) { i in Text(lines[i]) }
        }.navigationTitle(Tr("完整性检查", "Check Files"))
    }
}

/// Both sources advance together. Ramp between them over 5 ms, without restarting playback or revealing X.
private final class BlindPlayer {
    private let engine = AVAudioEngine()
    private let playsB = OSAllocatedUnfairLock(initialState: false)
    private final class Loop: @unchecked Sendable {
        let a: [Float], b: [Float]
        var pos = 0, mix: Float = 0
        init(_ a: [Float], _ b: [Float]) { self.a = a; self.b = b }
    }
    static func passage(_ song: Track, start: Double) throws -> [Float] {
        let reader = try SongReader(song, rate: 48000, channels: 2, skip: start)
        var x = [Float](repeating: 0, count: 20 * 96000)
        let n = try reader.read(&x)
        guard n > 0 else { throw CocoaError(.fileReadCorruptFile) }
        return Array(x.prefix(n))
    }
    init(_ clips: [[Float]], even: Bool, b: Bool, volume: Float) throws {
        var x = clips[0], y = clips[1]
        let count = min(x.count, y.count)
        func level(_ data: [Float]) -> Double? {
            let m = LoudnessMeter(rate: 48000, channels: 2)
            m.add(data, size: count)
            return LoudnessMeter.integrated([m])
        }
        if even, let l = level(x), let r = level(y) {
            let gain = Float(pow(10.0, -abs(l - r) / 20))
            if l > r { for i in x.indices { x[i] *= gain } }
            else { for i in y.indices { y[i] *= gain } }
        }
        let loop = Loop(x, y), choice = playsB
        choose(b)
        loop.mix = b ? 1 : 0
        let format = AVAudioFormat(standardFormatWithSampleRate: 48000, channels: 2)!
        let node = AVAudioSourceNode(format: format) { _, _, frames, output in
            let buffers = UnsafeMutableAudioBufferListPointer(output)
            guard buffers.count == 2, let left = buffers[0].mData?.assumingMemoryBound(to: Float.self),
                  let right = buffers[1].mData?.assumingMemoryBound(to: Float.self) else { return kAudio_ParamError }
            let target = choice.withLockIfAvailable { $0 } ?? (loop.mix > 0.5)
            for i in 0..<Int(frames) {
                loop.mix = min(1, max(0, loop.mix + (target ? 1 : -1) / Float(240)))
                let p = loop.pos, v = loop.mix
                left[i] = loop.a[p] * (1 - v) + loop.b[p] * v
                right[i] = loop.a[p + 1] * (1 - v) + loop.b[p + 1] * v
                loop.pos = p + 2 >= count ? 0 : p + 2
            }
            return noErr
        }
        engine.attach(node)
        engine.connect(node, to: engine.mainMixerNode, format: format)
        engine.mainMixerNode.outputVolume = volume
        try engine.start()
    }
    func choose(_ b: Bool) { playsB.withLock { $0 = b } }
    func stop() { engine.stop() }
}

struct ListeningView: View {
    let songs: [Track]
    @ObservedObject var desk: FileDesk
    @EnvironmentObject private var store: PlayerStore
    @Environment(\.scenePhase) private var phase
    @State private var test = AbxTest()
    @State private var player: BlindPlayer?
    @State private var rounds = 0
    @State private var selected = ""
    @State private var start = 0.0
    @State private var even = true
    @State private var show = false
    @State private var heardX = false
    @State private var visible = false
    private func stop() { player?.stop(); player = nil; selected = ""; heardX = false }
    private func hear(_ source: String) {
        let b = source == "B" || (source == "X" && !test.xIsA)
        if let player { player.choose(b); selected = source; heardX = heardX || source == "X"; return }
        if store.playbackState == .playing { store.togglePlayPause() }
        let access = desk.access, pair = songs, at = start
        desk.run {
            let clips = try await FileDesk.background { try access.use(pair) { try pair.map { try BlindPlayer.passage($0, start: at) } } }
            try Task.checkCancellation()
            guard visible, phase == .active else { return "" }
            player = try BlindPlayer(clips, even: even, b: b, volume: store.loudness)
            selected = source; heardX = source == "X"
            return ""
        }
    }
    var body: some View {
        Form {
            ToolStatus(desk: desk)
            Section {
                ForEach(0..<2, id: \.self) { i in Text((i == 0 ? "A · " : "B · ") + songs[i].displayTitle) }
                Button(Tr("逐位比较", "Compare Samples")) {
                    stop()
                    let access = desk.access, pair = songs
                    desk.run {
                        let r = try await FileDesk.background { try access.use(pair) { try AudioJobs.compare(pair[0], pair[1]) } }
                        if r.identical { return Tr("\(r.samples) 个采样全部相同", "All \(r.samples) samples match") }
                        let at = String(format: "%.4f s", r.first ?? 0)
                        return Tr("\(r.different) 个采样不同，首次在 \(at)", "\(r.different) different samples, first at \(at)")
                    }
                }.disabled(desk.busy)
            }
            Section("ABX") {
                Text(Tr("听 A、B 和随机选出的 X，再判断 X 是哪一首。每轮重新抽取。", "Listen to A, B and X, then identify X. Each round draws a fresh X."))
                let end = max(1, Double(min(songs[0].durationMs, songs[1].durationMs)) / 1000 - 1)
                Slider(value: $start, in: 0...end, step: 1).onChange(of: start) { _, _ in stop() }
                Text(Track.formatTime(ms: Int64(start * 1000)))
                Toggle(Tr("匹配响度", "Match loudness"), isOn: $even).onChange(of: even) { _, _ in stop() }
                HStack {
                    ForEach(["A", "B", "X"], id: \.self) { name in Button((selected == name ? "▶ " : "") + name) { hear(name) } }
                    Button(Tr("停止", "Stop")) { stop() }
                }.buttonStyle(.bordered)
                HStack {
                    ForEach(["A", "B"], id: \.self) { answer in
                        Button("X = " + answer) { test.answer(answer == "A"); rounds = test.rounds; stop() }
                    }
                }.buttonStyle(.borderedProminent).disabled(!heardX)
                Toggle(Tr("显示成绩 · \(rounds) 轮", "Show score · \(rounds) trials"), isOn: $show)
                if show { Text("\(test.right) / \(rounds) · p = \(test.chance, specifier: "%.4g")") }
                Button(Tr("重新开始", "Start Over")) { stop(); test = AbxTest(); rounds = 0 }
            }.disabled(desk.busy)
        }.navigationTitle(Tr("比较歌曲", "Compare Tracks"))
            .onAppear { visible = true }.onDisappear { visible = false; stop() }
            .onChange(of: phase) { _, new in if new != .active { stop() } }
    }
}

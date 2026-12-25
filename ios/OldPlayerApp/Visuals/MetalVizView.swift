import Metal
import MetalKit
import OldPlayerCore
import SwiftUI

private struct CommonUniformsGPU {
    var uRes: SIMD2<Float>
    var uTime: Float
    var uStep: Float
    var uBand: SIMD4<Float>
    var uBeat: SIMD4<Float>
    var uPal0: SIMD4<Float>
    var uPal1: SIMD4<Float>
    var uPal2: SIMD4<Float>
    var uPal3: SIMD4<Float>
}

private struct BarsUniformsGPU {
    var uBars: SIMD4<Float>
}

private struct MistUniformsGPU {
    var uBars: SIMD4<Float>
    var uFade: SIMD4<Float>
}

private struct WarpUniformsGPU {
    var uWarpA: SIMD4<Float>
    var uWarpB: SIMD4<Float>
    var uWarpC: SIMD4<Float>
    var uFade: SIMD4<Float>
    var uBack: SIMD4<Float>
    var uPlace: SIMD4<Float>
}

private struct RibbonUniformsGPU {
    var uLineA: SIMD4<Float>
    var uLineB: SIMD4<Float>
    var uAnchor: SIMD4<Float>
    var uInk: SIMD4<Float>
    var uPoints: SIMD4<Float>
}

private struct PresentUniformsGPU {
    var uLook: SIMD4<Float>
}

/// Real-time Metal renderer for all 14 Old Player presets.
/// Supports HD / Low-res (`VizQuality.renderSize`), 30fps feedback commit, and instant pause freeze.
struct MetalVizView: UIViewRepresentable {
    let audioTap: AudioTap
    let vizBook: VizBook
    let preset: VizPreset?
    let lowRes: Bool
    let playbackState: PlaybackState

    func makeCoordinator() -> Renderer {
        Renderer(audioTap: audioTap, vizBook: vizBook)
    }

    func makeUIView(context: Context) -> MTKView {
        let view = MTKView()
        view.device = context.coordinator.device
        view.colorPixelFormat = .bgra8Unorm
        view.clearColor = MTLClearColor(red: 0, green: 0, blue: 0, alpha: 1)
        view.preferredFramesPerSecond = 60
        view.framebufferOnly = true
        view.enableSetNeedsDisplay = false
        view.isOpaque = true
        view.delegate = context.coordinator
        context.coordinator.attach(view)
        context.coordinator.updateConfig(preset: preset, lowRes: lowRes, playbackState: playbackState, view: view)
        return view
    }

    func updateUIView(_ uiView: MTKView, context: Context) {
        context.coordinator.updateConfig(preset: preset, lowRes: lowRes, playbackState: playbackState, view: uiView)
    }

    final class Renderer: NSObject, MTKViewDelegate {
        let device: MTLDevice?
        private let commandQueue: MTLCommandQueue?
        private let linearSampler: MTLSamplerState?

        private var barsPipeline: MTLRenderPipelineState?
        private var mistPipeline: MTLRenderPipelineState?
        private var warpPipeline: MTLRenderPipelineState?
        private var ribbonOverPipeline: MTLRenderPipelineState?
        private var ribbonMaxPipeline: MTLRenderPipelineState?
        private var presentPipeline: MTLRenderPipelineState?

        private var audioTexture: MTLTexture?
        private var texA: MTLTexture?
        private var texB: MTLTexture?
        private var texWidth = 0
        private var texHeight = 0
        private var readA = true

        private let audioTap: AudioTap
        private let vizBook: VizBook
        private let analyzer = AudioAnalyzer()
        private let director: AlchemyDirector
        private var halfUploadBuffer = [UInt16](repeating: 0, count: AudioAnalyzer.points * 2 * 4)

        private var preset: VizPreset?
        private var lowRes: Bool = false
        private var playbackState: PlaybackState = .stopped
        private weak var mtkView: MTKView?

        private var time: Double = 0
        private var lastFrameDate: CFTimeInterval = CACurrentMediaTime()
        private var sinceCommit: Double = 0
        private var activeFrame: VizFrame?
        private var clearPending = true
        private var pendingStaticDraw = false

        init(audioTap: AudioTap, vizBook: VizBook) {
            self.audioTap = audioTap
            self.vizBook = vizBook
            self.director = AlchemyDirector(book: vizBook.alchemy, seed: UInt64.random(in: 1...UInt64.max))
            self.device = MTLCreateSystemDefaultDevice()
            self.commandQueue = device?.makeCommandQueue()

            let sd = MTLSamplerDescriptor()
            sd.minFilter = .linear
            sd.magFilter = .linear
            sd.sAddressMode = .clampToEdge
            sd.tAddressMode = .clampToEdge
            self.linearSampler = device?.makeSamplerState(descriptor: sd)

            super.init()
            buildPipelines()
            buildAudioTexture()
        }

        func attach(_ view: MTKView) {
            self.mtkView = view
        }

        func updateConfig(preset: VizPreset?, lowRes: Bool, playbackState: PlaybackState, view: MTKView) {
            let presetChanged = (self.preset?.id != preset?.id)
            let qualityChanged = (self.lowRes != lowRes)
            let stateChanged = (self.playbackState != playbackState)

            self.preset = preset
            self.lowRes = lowRes
            self.playbackState = playbackState

            if presetChanged {
                clearPending = true
                activeFrame = preset.map { VizFrame(preset: $0) }
                sinceCommit = 0
            }
            if qualityChanged {
                texWidth = 0
                texHeight = 0
                clearPending = true
            }

            if playbackState == .paused {
                // Freeze immediately when paused; redraw exactly 1 static frame if user changes preset/quality.
                view.isPaused = true
                if presetChanged || qualityChanged {
                    pendingStaticDraw = true
                    view.draw()
                }
            } else if playbackState == .playing {
                lastFrameDate = CACurrentMediaTime()
                view.isPaused = false
            } else {
                // Stopped: keep running until trails fade out and analyzer reports idle (~4s).
                if stateChanged {
                    lastFrameDate = CACurrentMediaTime()
                }
                view.isPaused = analyzer.idle && !presetChanged && !qualityChanged
                if presetChanged || qualityChanged {
                    pendingStaticDraw = true
                    view.draw()
                }
            }
        }

        private func buildPipelines() {
            guard let device, let lib = device.makeDefaultLibrary() else { return }
            let quadVert = lib.makeFunction(name: "quadVertex")

            func make(_ fragName: String, format: MTLPixelFormat, vert: MTLFunction? = quadVert, blend: String = "none") -> MTLRenderPipelineState? {
                guard let v = vert, let f = lib.makeFunction(name: fragName) else { return nil }
                let desc = MTLRenderPipelineDescriptor()
                desc.vertexFunction = v
                desc.fragmentFunction = f
                desc.colorAttachments[0].pixelFormat = format
                if blend == "over" {
                    let a = desc.colorAttachments[0]!
                    a.isBlendingEnabled = true
                    a.sourceRGBBlendFactor = .one
                    a.destinationRGBBlendFactor = .oneMinusSourceAlpha
                    a.rgbBlendOperation = .add
                    a.sourceAlphaBlendFactor = .one
                    a.destinationAlphaBlendFactor = .oneMinusSourceAlpha
                    a.alphaBlendOperation = .add
                } else if blend == "max" {
                    let a = desc.colorAttachments[0]!
                    a.isBlendingEnabled = true
                    a.sourceRGBBlendFactor = .one
                    a.destinationRGBBlendFactor = .one
                    a.rgbBlendOperation = .max
                    a.sourceAlphaBlendFactor = .one
                    a.destinationAlphaBlendFactor = .one
                    a.alphaBlendOperation = .max
                }
                return try? device.makeRenderPipelineState(descriptor: desc)
            }

            barsPipeline = make("barsFragment", format: .bgra8Unorm)
            mistPipeline = make("mistFragment", format: .rgba16Float)
            warpPipeline = make("warpFragment", format: .rgba16Float)
            ribbonOverPipeline = make("ribbonFragment", format: .rgba16Float, vert: lib.makeFunction(name: "ribbonVertex"), blend: "over")
            ribbonMaxPipeline = make("ribbonFragment", format: .rgba16Float, vert: lib.makeFunction(name: "ribbonVertex"), blend: "max")
            presentPipeline = make("presentFragment", format: .bgra8Unorm)
        }

        private func buildAudioTexture() {
            guard let device else { return }
            let desc = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba16Float, width: AudioAnalyzer.points, height: 2, mipmapped: false)
            desc.usage = [.shaderRead]
            desc.storageMode = .shared
            audioTexture = device.makeTexture(descriptor: desc)
        }

        private func ensureFeedbackTextures(width: Int, height: Int) {
            guard let device else { return }
            let target = VizQuality.renderSize(width: max(2, width), height: max(2, height), lowRes: lowRes)
            if texA != nil && texB != nil && texWidth == target.width && texHeight == target.height { return }
            texWidth = target.width
            texHeight = target.height
            let desc = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .rgba16Float, width: texWidth, height: texHeight, mipmapped: false)
            desc.usage = [.shaderRead, .renderTarget]
            desc.storageMode = .private
            texA = device.makeTexture(descriptor: desc)
            texB = device.makeTexture(descriptor: desc)
            readA = true
            clearPending = true
        }

        private func uploadAudioTexture() {
            guard let audioTexture else { return }
            let src = analyzer.texture
            for i in 0..<src.count {
                halfUploadBuffer[i] = Float16(src[i]).bitPattern
            }
            let bytesPerRow = AudioAnalyzer.points * 4 * MemoryLayout<UInt16>.stride
            halfUploadBuffer.withUnsafeBytes { raw in
                guard let base = raw.baseAddress else { return }
                audioTexture.replace(
                    region: MTLRegionMake2D(0, 0, AudioAnalyzer.points, 2),
                    mipmapLevel: 0,
                    withBytes: base,
                    bytesPerRow: bytesPerRow
                )
            }
        }

        func mtkView(_ view: MTKView, drawableSizeWillChange size: CGSize) {
            texWidth = 0
            texHeight = 0
            clearPending = true
            if playbackState == .paused {
                pendingStaticDraw = true
                view.draw()
            }
        }

        func draw(in view: MTKView) {
            guard let commandQueue,
                  let drawable = view.currentDrawable,
                  let screenPass = view.currentRenderPassDescriptor,
                  let preset = self.preset,
                  let cmdBuf = commandQueue.makeCommandBuffer(),
                  let linearSampler,
                  let audioTexture else { return }

            let now = CACurrentMediaTime()
            let isFrozenStatic = (playbackState == .paused) && pendingStaticDraw
            pendingStaticDraw = false
            let dt = isFrozenStatic ? 0.0 : min(0.1, max(0.001, now - lastFrameDate))
            if !isFrozenStatic {
                lastFrameDate = now
                time += dt
                let barCount = preset.barCount > 0 ? preset.barCount : 64
                analyzer.update(
                    source: { l, r in self.audioTap.read(into: &l, outRight: &r) },
                    sampleRate: audioTap.sampleRate,
                    barCount: barCount,
                    elapsed: dt
                )
                uploadAudioTexture()
            } else {
                uploadAudioTexture()
            }

            let dw = max(2, Int(view.drawableSize.width))
            let dh = max(2, Int(view.drawableSize.height))

            let frame: VizFrame
            if preset.kind == "alchemy" {
                if !isFrozenStatic || activeFrame == nil {
                    frame = director.next(dt: max(0.016, dt), beat: analyzer.beat)
                    activeFrame = frame
                } else {
                    frame = activeFrame!
                }
            } else {
                frame = VizFrame(preset: preset)
                activeFrame = frame
            }

            var common = CommonUniformsGPU(
                uRes: SIMD2(Float(dw), Float(dh)),
                uTime: Float(time),
                uStep: Float(max(0.001, dt * 60.0)),
                uBand: SIMD4(analyzer.bass, analyzer.mid, analyzer.treble, analyzer.level),
                uBeat: SIMD4(analyzer.beat, 0, 0, 0),
                uPal0: SIMD4(frame.palette[0], 1),
                uPal1: SIMD4(frame.palette[1], 1),
                uPal2: SIMD4(frame.palette[2], 1),
                uPal3: SIMD4(frame.palette[3], 1)
            )

            if preset.kind == "bars", let barsPipeline {
                // Draw bars straight to screen (crisp LEDs at native resolution, matching Windows/Android behavior).
                common.uRes = SIMD2(Float(dw), Float(dh))
                screenPass.colorAttachments[0].clearColor = MTLClearColor(red: 0, green: 0, blue: 0, alpha: 1)
                if let enc = cmdBuf.makeRenderCommandEncoder(descriptor: screenPass) {
                    var bu = BarsUniformsGPU(uBars: preset.bars)
                    enc.setRenderPipelineState(barsPipeline)
                    enc.setFragmentBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                    enc.setFragmentBytes(&bu, length: MemoryLayout<BarsUniformsGPU>.stride, index: 1)
                    enc.setFragmentTexture(audioTexture, index: 0)
                    enc.setFragmentSamplerState(linearSampler, index: 0)
                    enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6)
                    enc.endEncoding()
                }
            } else {
                // Feedback / Alchemy / Mist ping-pong at VizQuality.renderSize resolution
                ensureFeedbackTextures(width: dw, height: dh)
                guard let texA, let texB, let presentPipeline else { return }

                if clearPending {
                    clearPending = false
                    for t in [texA, texB] {
                        let cpd = MTLRenderPassDescriptor()
                        cpd.colorAttachments[0].texture = t
                        cpd.colorAttachments[0].loadAction = .clear
                        cpd.colorAttachments[0].clearColor = MTLClearColor(red: 0, green: 0, blue: 0, alpha: 1)
                        cpd.colorAttachments[0].storeAction = .store
                        cmdBuf.makeRenderCommandEncoder(descriptor: cpd)?.endEncoding()
                    }
                }

                let prevTex = readA ? texA : texB
                let nextTex = readA ? texB : texA

                sinceCommit += dt
                let commit = !isFrozenStatic && (sinceCommit >= (1.0 / 30.0))
                if commit { sinceCommit = 0 }

                common.uRes = SIMD2(Float(texWidth), Float(texHeight))
                let pass = MTLRenderPassDescriptor()
                pass.colorAttachments[0].texture = nextTex
                pass.colorAttachments[0].loadAction = .dontCare
                pass.colorAttachments[0].storeAction = .store

                if !isFrozenStatic, let enc = cmdBuf.makeRenderCommandEncoder(descriptor: pass) {
                    if preset.kind == "mist", let mistPipeline {
                        var mu = MistUniformsGPU(uBars: preset.bars, uFade: preset.fade)
                        enc.setRenderPipelineState(mistPipeline)
                        enc.setFragmentBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                        enc.setFragmentBytes(&mu, length: MemoryLayout<MistUniformsGPU>.stride, index: 1)
                        enc.setFragmentTexture(audioTexture, index: 0)
                        enc.setFragmentTexture(prevTex, index: 1)
                        enc.setFragmentSamplerState(linearSampler, index: 0)
                        enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6)
                    } else if let warpPipeline {
                        var wu = WarpUniformsGPU(
                            uWarpA: frame.warpA,
                            uWarpB: frame.warpB,
                            uWarpC: frame.warpC,
                            uFade: frame.fade,
                            uBack: SIMD4(frame.back, frame.sink),
                            uPlace: frame.place
                        )
                        enc.setRenderPipelineState(warpPipeline)
                        enc.setFragmentBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                        enc.setFragmentBytes(&wu, length: MemoryLayout<WarpUniformsGPU>.stride, index: 1)
                        enc.setFragmentTexture(prevTex, index: 1)
                        enc.setFragmentSamplerState(linearSampler, index: 0)
                        enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6)

                        let ribbonPipe = frame.maxBlend ? ribbonMaxPipeline : ribbonOverPipeline
                        if let ribbonPipe {
                            enc.setRenderPipelineState(ribbonPipe)
                            let segs = 128
                            for line in frame.lines {
                                let copies = max(1, Int(line.a.y + 0.5))
                                var ru = RibbonUniformsGPU(
                                    uLineA: line.a,
                                    uLineB: line.b,
                                    uAnchor: frame.anchor,
                                    uInk: line.ink,
                                    uPoints: SIMD4(Float(segs), 0, 0, 0)
                                )
                                enc.setVertexBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                                enc.setVertexBytes(&ru, length: MemoryLayout<RibbonUniformsGPU>.stride, index: 1)
                                enc.setVertexTexture(audioTexture, index: 0)
                                enc.setVertexSamplerState(linearSampler, index: 0)
                                enc.setFragmentBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                                enc.setFragmentBytes(&ru, length: MemoryLayout<RibbonUniformsGPU>.stride, index: 1)
                                enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: segs * 6, instanceCount: copies)
                            }
                        }
                    }
                    enc.endEncoding()
                }

                let shownTex = isFrozenStatic ? prevTex : nextTex
                common.uRes = SIMD2(Float(dw), Float(dh))
                if let enc = cmdBuf.makeRenderCommandEncoder(descriptor: screenPass) {
                    var pu = PresentUniformsGPU(uLook: frame.look)
                    enc.setRenderPipelineState(presentPipeline)
                    enc.setFragmentBytes(&common, length: MemoryLayout<CommonUniformsGPU>.stride, index: 0)
                    enc.setFragmentBytes(&pu, length: MemoryLayout<PresentUniformsGPU>.stride, index: 1)
                    enc.setFragmentTexture(shownTex, index: 1)
                    enc.setFragmentSamplerState(linearSampler, index: 0)
                    enc.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6)
                    enc.endEncoding()
                }

                if commit {
                    readA.toggle()
                }
            }

            cmdBuf.present(drawable)
            cmdBuf.commit()

            if playbackState == .stopped && analyzer.idle {
                view.isPaused = true
            }
        }
    }
}

/// Interactive wrapper showing the Metal visualizer plus a tap-to-toggle HUD (preset switcher & HD/Low-res toggle).
struct VizStageView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var showHud = true

    var body: some View {
        ZStack {
            Color.black
            MetalVizView(
                audioTap: store.audio.audioTap,
                vizBook: store.vizBook,
                preset: store.currentVizPreset,
                lowRes: store.settings.vizLowRes,
                playbackState: store.playbackState
            )
            .contentShape(Rectangle())
            .onTapGesture {
                withAnimation(.easeInOut(duration: 0.2)) { showHud.toggle() }
            }

            if showHud {
                VStack {
                    HStack(spacing: 8) {
                        Button {
                            store.stepVizPreset(by: -1)
                        } label: {
                            Image(systemName: "chevron.left")
                                .font(.system(size: 13, weight: .bold))
                                .foregroundColor(.white)
                                .frame(width: 30, height: 30)
                                .background(Color.black.opacity(0.55), in: Circle())
                        }
                        Text(store.currentVizPreset?.fullName ?? Tr("可视化", "Visuals"))
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundColor(.white)
                            .lineLimit(1)
                            .padding(.horizontal, 10)
                            .padding(.vertical, 5)
                            .background(Color.black.opacity(0.55), in: Capsule())
                        Button {
                            store.stepVizPreset(by: 1)
                        } label: {
                            Image(systemName: "chevron.right")
                                .font(.system(size: 13, weight: .bold))
                                .foregroundColor(.white)
                                .frame(width: 30, height: 30)
                                .background(Color.black.opacity(0.55), in: Circle())
                        }
                        Spacer()
                        Button {
                            store.settings.vizLowRes.toggle()
                        } label: {
                            Text(store.settings.vizLowRes ? Tr("低清", "Low") : Tr("高清", "HD"))
                                .font(.system(size: 11, weight: .bold))
                                .foregroundColor(store.settings.vizLowRes ? Color(red: 0.62, green: 1.0, blue: 0.48) : .white)
                                .padding(.horizontal, 9)
                                .padding(.vertical, 5)
                                .background(Color.black.opacity(0.6), in: Capsule())
                                .overlay(Capsule().stroke(Color.white.opacity(0.35), lineWidth: 1))
                        }
                    }
                    .padding(10)
                    Spacer()
                    if store.playbackState == .paused {
                        Text(Tr("已暂停 · 画面冻结", "Paused · Frame Frozen"))
                            .font(.system(size: 11, weight: .medium))
                            .foregroundColor(.white.opacity(0.85))
                            .padding(.horizontal, 10)
                            .padding(.vertical, 4)
                            .background(Color.black.opacity(0.55), in: Capsule())
                            .padding(.bottom, 10)
                    }
                }
            }
        }
    }
}

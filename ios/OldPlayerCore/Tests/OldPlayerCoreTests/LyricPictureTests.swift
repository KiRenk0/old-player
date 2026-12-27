import SwiftUI
import XCTest
@testable import OldPlayerCore

/// Draws lyrics without a phone. With `OP_SHOTS` set, the pictures are kept there to be looked at.
final class LyricPictureTests: XCTestCase {
    static let song = """
    [00:05.00]<00:05.00>夜<00:05.26>色<00:05.52>慢<00:05.78>慢<00:06.04>落<00:06.30>在<00:06.56>窗<00:06.82>台<00:07.72>
    Night comes slowly to the window
    [00:08.20]<00:08.20>We <00:08.48>keep <00:08.76>a <00:09.04>little <00:09.32>light <00:09.60>inside<00:11.40>
    我们心里留着一点光
    [00:12.60]v2:<00:12.60>你<00:12.83>的<00:13.06>声<00:13.29>音<00:13.52>像<00:13.75>远<00:13.98>处<00:14.21>的<00:14.44>海<00:15.84>
    Your voice is like the distant sea
    [00:16.30]<00:16.30>And <00:16.60>every <00:16.90>wave <00:17.20>is <00:17.50>calling <00:17.80>me <00:18.10>home<00:20.10>
    [bg:<00:18.10>(calling <00:18.70>home)<00:19.90>]
    每一道浪都在唤我回家
    [00:26.00]<00:26.00>风<00:26.30>停<00:26.60>了 <00:26.90>歌<00:27.20>还<00:27.50>在<00:27.80>唱<00:29.30>
    [00:30.20]a line without word times
    """

    private func painter(at ms: Double, width: Double, height: Double, em: Double, plain: Bool, look: LyricLook = LyricLook()) -> LyricPainter {
        let p = LyricPainter(LyricParser.parse(Self.song), width: width, em: em, side: 16, plain: plain, look: look)
        for _ in 0..<120 { p.motion.step(1 / 60, ms: ms, speed: 0, view: height, em: em, browsing: false) }
        return p
    }

    private func keep(_ image: CGImage, _ name: String) throws {
        guard let folder = ProcessInfo.processInfo.environment["OP_SHOTS"] else { return }
        let url = URL(fileURLWithPath: folder).appendingPathComponent("\(name).png")
        let out = try XCTUnwrap(CGImageDestinationCreateWithURL(url as CFURL, "public.png" as CFString, 1, nil))
        CGImageDestinationAddImage(out, image, nil)
        XCTAssertTrue(CGImageDestinationFinalize(out))
    }

    /// How bright a picture is in a part of it, 0...255.
    private func light(_ image: CGImage, _ part: CGRect) throws -> Double {
        let cut = try XCTUnwrap(image.cropping(to: part))
        var bytes = [UInt8](repeating: 0, count: cut.width * cut.height)
        let c = try XCTUnwrap(CGContext(data: &bytes, width: cut.width, height: cut.height, bitsPerComponent: 8, bytesPerRow: cut.width, space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue))
        c.draw(cut, in: CGRect(x: 0, y: 0, width: cut.width, height: cut.height))
        return Double(bytes.max() ?? 0)
    }

    func testRecordedPicture() throws {
        for (name, ms) in [("take-line", 9900.0), ("take-duet", 13500), ("take-held", 18900), ("take-rest", 23000)] {
            let c = try XCTUnwrap(CGContext(data: nil, width: 720, height: 560, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue))
            c.setFillColor(CGColor(srgbRed: 0.1, green: 0.12, blue: 0.2, alpha: 1))
            c.fill(CGRect(x: 0, y: 0, width: 720, height: 560))
            c.translateBy(x: 0, y: 560)
            c.scaleBy(x: 1, y: -1)
            var ink = PictureInk(c)
            painter(at: ms, width: 720, height: 560, em: 50, plain: true).draw(&ink, height: 560, byWord: false)
            let image = try XCTUnwrap(c.makeImage())
            try keep(image, name)
            // Nothing but letters: beside them the background stays as it was.
            XCTAssertLessThan(try light(image, CGRect(x: 0, y: 0, width: 10, height: 560)), 60, name)
            // The line being sung stands at three tenths of the height and is the brightest.
            if ms == 9900 { XCTAssertGreaterThan(try light(image, CGRect(x: 0, y: 168, width: 300, height: 64)), 240) }
        }
    }

    func testCentredPicture() throws {
        var look = LyricLook()
        look.centered = true
        look.font = "Helvetica"
        let c = try XCTUnwrap(CGContext(data: nil, width: 720, height: 560, bitsPerComponent: 8, bytesPerRow: 0, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue))
        c.translateBy(x: 0, y: 560)
        c.scaleBy(x: 1, y: -1)
        var ink = PictureInk(c)
        painter(at: 9900, width: 720, height: 560, em: 50, plain: true, look: look).draw(&ink, height: 560, byWord: false)
        let image = try XCTUnwrap(c.makeImage())
        try keep(image, "take-centred")
        // As dark at the left end as at the right one, and bright in the middle.
        for x in [0, 700] { XCTAssertLessThan(try light(image, CGRect(x: x, y: 168, width: 20, height: 64)), 60) }
        XCTAssertGreaterThan(try light(image, CGRect(x: 260, y: 168, width: 200, height: 64)), 240)
    }

    @MainActor func testScreenPicture() throws {
        // Blur needs a graphics chip; without one the system ends the whole test run.
        try XCTSkipIf(ProcessInfo.processInfo.environment["OP_SHOTS"] == nil, "only where there is a graphics chip")
        for (name, ms) in [("screen-line", 9900.0), ("screen-duet", 13500), ("screen-held", 18900), ("screen-rest", 23000)] {
            let p = painter(at: ms, width: 390, height: 560, em: 29, plain: false)
            let view = Canvas { context, size in
                var ink = ScreenInk(context, color: .white)
                p.draw(&ink, height: size.height, byWord: false)
            }
            .frame(width: 390, height: 560)
            .background(Color.black)
            let renderer = ImageRenderer(content: view)
            renderer.scale = 2
            let image = try XCTUnwrap(renderer.cgImage)
            try keep(image, name)
            if ms == 9900 { XCTAssertGreaterThan(try light(image, CGRect(x: 0, y: 336, width: 300, height: 74)), 240) }
        }
    }
}

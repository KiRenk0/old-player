import ActivityKit
import Foundation
import OldPlayerCore
import UIKit

/// How lyrics look, where else they are shown, and lyrics the listener edits.
@MainActor
final class LyricDesk: ObservableObject {
    /// A page about the lyrics of one song.
    enum Sheet: Identifiable {
        case edit(Track, LyricDocument), card(Track, LyricDocument, Int), look

        var id: String {
            switch self {
            case .edit(let t, _): return "edit \(t.id)"
            case .card(let t, _, _): return "card \(t.id)"
            case .look: return "look"
            }
        }
    }

    private unowned let store: PlayerStore
    @Published var sheet: Sheet?
    @Published private var own: LyricLook
    /// The two lines under each line have switches of their own, which other pages turn as well.
    var look: LyricLook {
        var now = own
        now.translation = store.settings.showTranslation
        now.roman = store.settings.showReading
        return now
    }
    private var told = ""
    private var says = false
    private var activity: Activity<LyricActivity>?

    init(store: PlayerStore) {
        self.store = store
        own = store.settings.lyricLook
    }

    func setLook(_ to: LyricLook) {
        own = to
        store.settings.lyricLook = to
    }

    private var offset: Int { store.currentTrack?.lyricOffsetMs ?? 0 }
    var nowMs: Int { Int(store.audio.currentPrecisePositionMs()) + offset }

    // MARK: - Lines outside the app

    /// Called a few times a second while a song plays, and when it stops or changes.
    func tell() {
        guard store.settings.sessionWords != .off || says || store.settings.liveLyrics || activity != nil else { return }
        let doc = store.lyrics
        let index = doc.synced ? doc.indexAt(ms: nowMs) : -1
        let line = doc.lines.indices.contains(index) ? doc.lines[index] : nil
        // Every time, for a jump in the song makes the system forget; it is only passed on when it differs.
        if let t = store.currentTrack { store.audio.tellWords(store.settings.sessionWords.about(t, line: line?.text ?? "")) }
        says = store.settings.sessionWords != .off
        let next = doc.lines.indices.contains(index + 1) ? doc.lines[index + 1].text : ""
        let key = "\(store.currentTrack?.uri ?? "") \(index) \(store.playbackState) \(store.settings.liveLyrics) \(doc.lines.count)"
        guard key != told else { return }
        told = key
        updateActivity(line: line?.text ?? "", under: line.flatMap { look.under($0) } ?? next)
    }

    /// The activity is begun while the app is open, for iOS allows it only then. Later lines may come from behind.
    private func updateActivity(line: String, under: String) {
        guard store.settings.liveLyrics, let t = store.currentTrack, store.playbackState != .stopped, ActivityAuthorizationInfo().areActivitiesEnabled else {
            if let old = activity {
                activity = nil
                Task { await old.end(nil, dismissalPolicy: .immediate) }
            }
            return
        }
        let state = LyricActivity.ContentState(title: t.displayTitle, artist: t.displayArtist, line: line.isEmpty ? t.displayTitle : line, under: under, playing: store.playbackState == .playing)
        let content = ActivityContent(state: state, staleDate: Date().addingTimeInterval(15 * 60))
        if let now = activity, now.activityState == .active || now.activityState == .stale {
            Task { await now.update(content) }
        } else if UIApplication.shared.applicationState != .background {
            do { activity = try Activity.request(attributes: LyricActivity(), content: content) } catch { ErrorLog.shared.record("LiveActivity", error.localizedDescription) }
        }
    }

    /// Ones left over from a run that was ended by the system.
    func clearOldActivities() {
        for old in Activity<LyricActivity>.activities { Task { await old.end(nil, dismissalPolicy: .immediate) } }
    }

    // MARK: - Editing

    func edit() {
        guard let t = store.currentTrack else { return }
        // The listener's shift is worked into the times.
        var e = LyricEditor(store.lyrics)
        if store.lyrics.synced, offset != 0 { e.moveAll(by: -offset) }
        sheet = .edit(t, e.document())
    }

    func card() {
        guard let t = store.currentTrack, !store.lyrics.lines.isEmpty else { return }
        sheet = .card(t, store.lyrics, store.lyrics.synced ? max(0, store.lyrics.indexAt(ms: nowMs)) : 0)
    }

    static func lrc(_ d: LyricDocument, of t: Track) -> String { LyricWriter.lrc(d, words: true, head: [("ti", t.title), ("ar", t.artist), ("al", t.album)]) }

    func hasOwn(_ t: Track) -> Bool { t.id > 0 && ((try? store.db?.ownLyrics(trackId: t.id)) ?? nil) != nil }

    /// Keeps them in the library. No file is touched. `nil` brings the original ones back.
    func keep(_ d: LyricDocument?, for t: Track) {
        guard t.id > 0, let db = store.db else { return }
        do {
            if let d { try db.setOwnLyrics(trackId: t.id, text: Self.lrc(d, of: t)) } else { try db.deleteOwnLyrics(trackId: t.id) }
            try db.setLyricOffset(id: t.id, offsetMs: 0)
            store.lyricsChanged(of: t)
            store.toast(d == nil ? Tr("已恢复原来的歌词", "Back to the original lyrics") : Tr("歌词已保存在曲库里", "Lyrics saved in the library"))
        } catch {
            ErrorLog.shared.record("Lyrics", error.localizedDescription)
            store.toast(error.localizedDescription)
        }
    }

    /// A file for the share sheet, from where it can go anywhere.
    static func file(_ d: LyricDocument, of t: Track) -> URL? {
        let name = (t.fileName as NSString).deletingPathExtension
        let clean = (name.isEmpty ? t.displayTitle : name).components(separatedBy: CharacterSet(charactersIn: "/\\:")).joined(separator: "_")
        let url = FileManager.default.temporaryDirectory.appendingPathComponent(clean).appendingPathExtension("lrc")
        do { try lrc(d, of: t).write(to: url, atomically: true, encoding: .utf8) } catch { return nil }
        return url
    }
}

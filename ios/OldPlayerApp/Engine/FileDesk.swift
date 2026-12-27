import Foundation
import OldPlayerCore
import SwiftUI

struct ToolSelection: Identifiable {
    let id = UUID()
    let songs: [Track]
}

/// A bookmark can refer to one file. It does not authorise changing other files in its folder.
struct FolderAccess {
    let roots: [URL]
    init(_ bookmarks: [Data]) {
        roots = bookmarks.compactMap { data in
            var stale = false
            return try? URL(resolvingBookmarkData: data, options: [], relativeTo: nil, bookmarkDataIsStale: &stale)
        }
    }

    func use<T>(_ songs: [Track], extra: [URL] = [], _ body: () throws -> T) throws -> T {
        let granted = (roots + extra).filter { $0.startAccessingSecurityScopedResource() }
        defer { granted.forEach { $0.stopAccessingSecurityScopedResource() } }
        let docs = LibraryScanner.documentsDirectory()
        for song in songs {
            guard let url = URL(string: song.uri), url.isFileURL,
                  LibraryScanner.audioExtensions.contains(url.pathExtension.lowercased()),
                  FileBatch.contains(url, in: docs) || granted.contains(where: { FileBatch.contains(url, in: $0) }),
                  try url.resourceValues(forKeys: [.isRegularFileKey]).isRegularFile == true else {
                throw AudioJobError(Tr("请先授权歌曲所在的文件夹", "Grant access to the song’s folder first"))
            }
        }
        return try body()
    }
}

@MainActor
final class FileDesk: ObservableObject {
    private unowned let store: PlayerStore
    init(_ store: PlayerStore) { self.store = store }
    @Published var message = ""
    @Published private(set) var busy = false
    @Published private(set) var history: [FileBatch.Undo] = []
    private var work: Task<Void, Never>?
    var access: FolderAccess { FolderAccess(store.settings.importedBookmarks) }
    func cancel() { work?.cancel() }

    func run(_ action: @escaping @MainActor () async throws -> String) {
        guard !busy else { return }
        busy = true
        message = Tr("正在处理…", "Working…")
        work = Task {
            defer { self.busy = false; self.work = nil }
            do { self.message = try await action() }
            catch is CancellationError { self.message = Tr("已停止", "Stopped") }
            catch { self.message = error.localizedDescription }
        }
    }

    func apply(_ steps: [FileBatch.Step], preset: ConvertPreset) {
        let access = self.access, sound = store.sound.now(), db = store.db
        run {
            var completed = 0, failures = [String]()
            for step in steps where step.problem == nil {
                if Task.isCancelled { break }
                self.message = step.to.lastPathComponent
                do {
                    let token = try await Self.background {
                        try access.use(step.songs, extra: [step.root]) {
                            try FileBatch.apply(step, db: db, preset: preset, sound: sound, impulse: { AudioEngineController.impulse($0, rate: $1) })
                        }
                    }
                    if let token { self.history.append(token) }
                    completed += 1
                } catch { failures.append("\(step.from.lastPathComponent) · \(error.localizedDescription)") }
            }
            if completed > 0 { await self.store.rescan(force: false) }
            return Self.summary(completed, failures)
        }
    }

    func undo() {
        guard let token = history.last else { return }
        let access = self.access, db = store.db
        run {
            try await Self.background {
                try access.use([], extra: [token.step.root]) { try FileBatch.undo(token, db: db) }
            }
            self.history.removeLast()
            await self.store.rescan(force: false)
            return Tr("已撤销", "Undone")
        }
    }

    func write(_ edits: [(Track, [String: String])], cover: Data? = nil, savedLyrics: String? = nil) {
        let access = self.access
        run {
            var done = 0, failures = [String]()
            for (song, fields) in edits where !song.isCue && (!fields.isEmpty || cover != nil) {
                if Task.isCancelled { break }
                self.message = song.displayTitle
                do {
                    try await Self.background {
                        try access.use([song]) {
                            guard let url = URL(string: song.uri) else { throw CocoaError(.fileReadNoPermission) }
                            try MediaFile.write(url, fields: fields, cover: cover)
                        }
                    }
                    done += 1
                    if let savedLyrics, song.id > 0 {
                        try self.store.db?.setOwnLyrics(trackId: song.id, text: savedLyrics)
                        try self.store.db?.setLyricOffset(id: song.id, offsetMs: 0)
                        self.store.lyricsChanged(of: song)
                    }
                } catch { failures.append("\(song.displayTitle) · \(error.localizedDescription)") }
            }
            if done > 0 { await self.store.rescan(force: true) }
            return Self.summary(done, failures)
        }
    }

    private static func summary(_ done: Int, _ failures: [String]) -> String {
        let s = Tr("完成 \(done) 项，失败 \(failures.count) 项", "Completed \(done), failed \(failures.count)")
        return ([Task.isCancelled ? Tr("已停止", "Stopped") : s] + failures.prefix(3)).joined(separator: "\n")
    }

    nonisolated static func background<T>(_ job: @escaping @Sendable () throws -> T) async throws -> T {
        let task = Task.detached(priority: .utility, operation: job)
        return try await withTaskCancellationHandler(operation: { try await task.value }, onCancel: { task.cancel() })
    }
}

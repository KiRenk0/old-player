import Foundation

public struct QueueEntry: Identifiable, Equatable, Sendable {
    public let key: UInt64
    public let track: Track

    public var id: UInt64 { key }

    public init(key: UInt64, track: Track) {
        self.key = key
        self.track = track
    }
}

/// Pure-logic playback queue with unique entry keys, shuffle order, repeat modes, and sleep stop-after-track.
public final class PlaybackQueue {
    private var nextKey: UInt64 = 1
    public private(set) var items: [QueueEntry] = []
    public private(set) var currentIndex: Int? = nil
    public var shuffle: Bool = false {
        didSet { rebuildShuffleOrder() }
    }
    public var repeatMode: RepeatMode = .off
    public var sleepStopAfterTrack: Bool = false

    private var shuffleOrder: [Int] = []
    /// The entry to come next whatever the order says, once.
    private var marked: UInt64?

    public init() {}

    public var current: QueueEntry? {
        guard let idx = currentIndex, idx >= 0, idx < items.count else { return nil }
        return items[idx]
    }

    public func setQueue(_ tracks: [Track], startIndex: Int = 0) {
        items = tracks.map { t in
            defer { nextKey &+= 1 }
            return QueueEntry(key: nextKey, track: t)
        }
        currentIndex = items.isEmpty ? nil : min(max(0, startIndex), items.count - 1)
        rebuildShuffleOrder()
    }

    public func playIndex(_ index: Int) -> QueueEntry? {
        guard index >= 0, index < items.count else { return nil }
        currentIndex = index
        rebuildShuffleOrder()
        return items[index]
    }

    public func playEntry(key: UInt64) -> QueueEntry? {
        guard let idx = items.firstIndex(where: { $0.key == key }) else { return nil }
        return playIndex(idx)
    }

    public func append(_ tracks: [Track]) {
        guard !tracks.isEmpty else { return }
        for t in tracks {
            items.append(QueueEntry(key: nextKey, track: t))
            nextKey &+= 1
        }
        if currentIndex == nil {
            currentIndex = 0
        }
        rebuildShuffleOrder()
    }

    public func addNext(_ track: Track) {
        let entry = QueueEntry(key: nextKey, track: track)
        nextKey &+= 1
        if let idx = currentIndex {
            items.insert(entry, at: min(idx + 1, items.count))
        } else {
            items.append(entry)
            currentIndex = 0
        }
        rebuildShuffleOrder()
    }

    /// Makes a song the next one. It gets a place right after the current one when it is not in the queue.
    public func mark(_ track: Track) {
        if let there = items.first(where: { $0.track.id == track.id && $0.track.uri == track.uri }) {
            marked = there.key
            return
        }
        marked = nextKey
        addNext(track)
    }

    public func move(from source: Int, to destination: Int) {
        guard source >= 0, source < items.count, destination >= 0, destination < items.count, source != destination else { return }
        let moving = items.remove(at: source)
        items.insert(moving, at: destination)
        if let cur = currentIndex {
            if cur == source {
                currentIndex = destination
            } else if source < cur && destination >= cur {
                currentIndex = cur - 1
            } else if source > cur && destination <= cur {
                currentIndex = cur + 1
            }
        }
        rebuildShuffleOrder()
    }

    public func remove(at index: Int) {
        guard index >= 0, index < items.count else { return }
        items.remove(at: index)
        if items.isEmpty {
            currentIndex = nil
        } else if let cur = currentIndex {
            if index < cur {
                currentIndex = cur - 1
            } else if index == cur {
                currentIndex = min(cur, items.count - 1)
            }
        }
        rebuildShuffleOrder()
    }

    public func clear() {
        items.removeAll()
        shuffleOrder.removeAll()
        currentIndex = nil
        sleepStopAfterTrack = false
    }

    /// Returns the index that should follow the current track without mutating state.
    public func peekNextIndex(manual: Bool = false) -> Int? {
        guard !items.isEmpty, let cur = currentIndex else { return nil }
        if !manual && sleepStopAfterTrack { return nil }
        if !manual && repeatMode == .one { return cur }
        if let marked, let at = items.firstIndex(where: { $0.key == marked }), at != cur { return at }

        if shuffle && items.count > 1 {
            if let pos = shuffleOrder.firstIndex(of: cur) {
                if pos + 1 < shuffleOrder.count {
                    return shuffleOrder[pos + 1]
                }
                return (repeatMode == .all || manual) ? shuffleOrder.first : nil
            }
        }

        if cur + 1 < items.count {
            return cur + 1
        }
        return (repeatMode == .all || manual) ? 0 : nil
    }

    public func advance(manual: Bool = false) -> QueueEntry? {
        if !manual && sleepStopAfterTrack {
            sleepStopAfterTrack = false
            return nil
        }
        guard let next = peekNextIndex(manual: manual) else { return nil }
        currentIndex = next
        if items[next].key == marked { marked = nil }
        return items[next]
    }

    public func previousIndex() -> Int? {
        guard !items.isEmpty, let cur = currentIndex else { return nil }
        if shuffle && items.count > 1, let pos = shuffleOrder.firstIndex(of: cur) {
            if pos > 0 { return shuffleOrder[pos - 1] }
            return repeatMode == .all ? shuffleOrder.last : cur
        }
        if cur > 0 { return cur - 1 }
        return repeatMode == .all ? items.count - 1 : 0
    }

    public func stepBack() -> QueueEntry? {
        guard let prev = previousIndex() else { return nil }
        currentIndex = prev
        return items[prev]
    }

    public func refreshTracks(_ tracks: [Int64: Track]) {
        items = items.map { QueueEntry(key: $0.key, track: tracks[$0.track.id] ?? $0.track) }
    }

    public func serializedUris() -> [String] {
        items.map(\.track.uri)
    }

    public func restore(uris: [String], currentIndex: Int?, tracksByUri: [String: Track]) {
        let restored = uris.compactMap { tracksByUri[$0] }
        setQueue(restored, startIndex: currentIndex ?? 0)
    }

    private func rebuildShuffleOrder() {
        guard shuffle, !items.isEmpty else {
            shuffleOrder.removeAll()
            return
        }
        var pool = Array(0..<items.count)
        if let cur = currentIndex, let idx = pool.firstIndex(of: cur) {
            pool.remove(at: idx)
            pool.shuffle()
            shuffleOrder = [cur] + pool
        } else {
            pool.shuffle()
            shuffleOrder = pool
        }
    }
}

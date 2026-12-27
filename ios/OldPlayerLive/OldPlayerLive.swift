import ActivityKit
import SwiftUI
import WidgetKit

@main
struct OldPlayerLive: WidgetBundle {
    var body: some Widget { LyricLive() }
}

/// Lyrics on the lock screen and in the Dynamic Island. The app sends each line as it comes; nothing is worked out here.
struct LyricLive: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: LyricActivity.self) { context in
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 6) {
                    Image(systemName: context.state.playing ? "music.note" : "pause.fill")
                    Text("\(context.state.title) · \(context.state.artist)").lineLimit(1)
                }
                .font(.caption).foregroundStyle(.white.opacity(0.65))
                Text(context.state.line).font(.title3.bold()).lineLimit(2).minimumScaleFactor(0.7)
                if !context.state.under.isEmpty {
                    Text(context.state.under).font(.subheadline.weight(.semibold)).foregroundStyle(.white.opacity(0.65)).lineLimit(1)
                }
            }
            .foregroundStyle(.white)
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(14)
            .activityBackgroundTint(.black.opacity(0.55))
            .activitySystemActionForegroundColor(.white)
        } dynamicIsland: { context in
            DynamicIsland {
                DynamicIslandExpandedRegion(.leading) { Image(systemName: "music.note").foregroundStyle(.blue) }
                DynamicIslandExpandedRegion(.center) {
                    Text("\(context.state.title) · \(context.state.artist)").font(.caption).foregroundStyle(.secondary).lineLimit(1)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    VStack(spacing: 2) {
                        Text(context.state.line).font(.headline).lineLimit(2).minimumScaleFactor(0.7)
                        if !context.state.under.isEmpty { Text(context.state.under).font(.caption).foregroundStyle(.secondary).lineLimit(1) }
                    }
                }
            } compactLeading: {
                Image(systemName: "music.note").foregroundStyle(.blue)
            } compactTrailing: {
                Text(context.state.line).font(.caption2.bold()).lineLimit(1).frame(maxWidth: 90)
            } minimal: {
                Image(systemName: "music.note").foregroundStyle(.blue)
            }
        }
    }
}

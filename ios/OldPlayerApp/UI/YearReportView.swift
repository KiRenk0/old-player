import OldPlayerCore
import SwiftUI

/// Visual Year-in-Review card with monthly bar chart, top lists, and PNG export via `ImageRenderer`.
struct YearReportView: View {
    @EnvironmentObject private var store: PlayerStore
    @State private var selectedYear: Int = Calendar.current.component(.year, from: Date())
    @State private var renderedImage: Image?

    var body: some View {
        let report = store.buildYearReport(year: selectedYear)
        ScrollView {
            VStack(spacing: 16) {
                if report.availableYears.count > 1 {
                    Picker(Tr("年份", "Year"), selection: $selectedYear) {
                        ForEach(report.availableYears, id: \.self) { y in
                            Text("\(y)").tag(y)
                        }
                    }
                    .pickerStyle(.segmented)
                    .padding(.horizontal)
                }

                reportCard(report)
                    .padding(.horizontal)

                if let renderedImage {
                    ShareLink(item: renderedImage, preview: SharePreview("Old Player \(report.year)")) {
                        Label(Tr("分享年度报告图片", "Share Year Report Image"), systemImage: "square.and.arrow.up")
                            .font(.system(size: 14, weight: .semibold))
                            .frame(maxWidth: .infinity)
                    }
                    .buttonStyle(.borderedProminent)
                    .padding(.horizontal)
                }
            }
            .padding(.vertical)
        }
        .navigationTitle(Tr("听歌年报", "Year Report"))
        .task(id: selectedYear) {
            renderShareImage(report)
        }
    }

    private func reportCard(_ r: YearReportData) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text("OLD PLAYER")
                        .font(.system(size: 11, weight: .bold))
                        .foregroundColor(Color(hex: 0x62E2FF))
                    Text(Tr("\(r.year) 听歌年报", "\(r.year) Year in Music"))
                        .font(.system(size: 22, weight: .bold))
                        .foregroundColor(.white)
                }
                Spacer()
                if !r.topGenre.isEmpty {
                    Text(r.topGenre)
                        .font(.system(size: 11, weight: .bold))
                        .foregroundColor(Color(hex: 0x101826))
                        .padding(.horizontal, 9)
                        .padding(.vertical, 4)
                        .background(Color(hex: 0x9EFF7A), in: Capsule())
                }
            }

            HStack(spacing: 12) {
                statBox(label: Tr("播放次数", "Plays"), value: "\(r.totalPlays)")
                statBox(label: Tr("聆听时长", "Hours"), value: String(format: "%.1fh", Double(r.totalMs) / 3_600_000.0))
                statBox(label: Tr("曲目", "Tracks"), value: "\(r.uniqueTracks)")
                statBox(label: Tr("艺术家", "Artists"), value: "\(r.uniqueArtists)")
            }

            // 12-month bar chart
            VStack(alignment: .leading, spacing: 6) {
                Text(Tr("月度播放分布", "Monthly Plays"))
                    .font(.system(size: 12, weight: .semibold))
                    .foregroundColor(.white.opacity(0.75))
                let maxVal = max(1, r.monthlyPlays.max() ?? 1)
                HStack(alignment: .bottom, spacing: 5) {
                    ForEach(0..<12, id: \.self) { m in
                        let ratio = CGFloat(r.monthlyPlays[m]) / CGFloat(maxVal)
                        VStack(spacing: 3) {
                            RoundedRectangle(cornerRadius: 3)
                                .fill(vGrad(0x62E2FF, 0x1C6078))
                                .frame(height: max(4, 68 * ratio))
                            Text("\(m + 1)")
                                .font(.system(size: 9))
                                .foregroundColor(.white.opacity(0.6))
                        }
                        .frame(maxWidth: .infinity)
                    }
                }
                .frame(height: 88, alignment: .bottom)
            }

            if !r.topSongs.isEmpty {
                topSection(title: Tr("年度热门歌曲", "Top Songs"), items: r.topSongs)
            }
            if !r.topArtists.isEmpty {
                topSection(title: Tr("年度热门艺术家", "Top Artists"), items: r.topArtists)
            }
            if !r.topAlbums.isEmpty {
                topSection(title: Tr("年度热门专辑", "Top Albums"), items: r.topAlbums)
            }
        }
        .padding(18)
        .background(vGrad(0x16243D, 0x0A101D), in: RoundedRectangle(cornerRadius: 16))
        .overlay(RoundedRectangle(cornerRadius: 16).stroke(Color.white.opacity(0.16), lineWidth: 1))
    }

    private func statBox(label: String, value: String) -> some View {
        VStack(spacing: 2) {
            Text(value)
                .font(.system(size: 17, weight: .bold).monospacedDigit())
                .foregroundColor(.white)
            Text(label)
                .font(.system(size: 10))
                .foregroundColor(.white.opacity(0.65))
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 8)
        .background(Color.white.opacity(0.08), in: RoundedRectangle(cornerRadius: 8))
    }

    private func topSection(title: String, items: [PlayStat]) -> some View {
        VStack(alignment: .leading, spacing: 4) {
            Text(title)
                .font(.system(size: 12, weight: .semibold))
                .foregroundColor(Color(hex: 0x62E2FF))
            ForEach(Array(items.enumerated()), id: \.offset) { idx, item in
                HStack {
                    Text("\(idx + 1).")
                        .font(.system(size: 12, weight: .bold).monospacedDigit())
                        .foregroundColor(.white.opacity(0.55))
                        .frame(width: 18, alignment: .leading)
                    Text(item.name)
                        .font(.system(size: 13))
                        .foregroundColor(.white)
                        .lineLimit(1)
                    Spacer()
                    Text("\(item.plays)")
                        .font(.system(size: 12).monospacedDigit())
                        .foregroundColor(.white.opacity(0.7))
                }
            }
        }
    }

    @MainActor
    private func renderShareImage(_ r: YearReportData) {
        let renderer = ImageRenderer(content: reportCard(r).frame(width: 380).environmentObject(store))
        renderer.scale = 2.0
        if let uiImage = renderer.uiImage {
            renderedImage = Image(uiImage: uiImage)
        }
    }
}

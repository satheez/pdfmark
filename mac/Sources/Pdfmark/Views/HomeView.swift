import PdfmarkKit
import SwiftUI

/// The start: a drop zone, a tile for each tool, and recent files.
struct HomeView: View {
    @EnvironmentObject var model: AppModel
    var dropping: Bool

    private let columns = [GridItem(.adaptive(minimum: 190, maximum: 260), spacing: 14)]

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 22) {
                header
                dropZone
                Text(model.t("home.title")).font(.title2.weight(.semibold))
                LazyVGrid(columns: columns, spacing: 14) {
                    ForEach(model.files.tools) { tool in
                        ToolTile(tool: tool) { model.go(.tool(tool.id)) }
                    }
                }
                recent
                footer
            }
            .padding(.horizontal, 26)
            .padding(.vertical, 18)
            .frame(maxWidth: 1180)
            .frame(maxWidth: .infinity)
        }
    }

    private var header: some View {
        HStack(alignment: .center, spacing: 14) {
            Image(nsImage: NSApp.applicationIconImage ?? NSImage())
                .resizable()
                .frame(width: 56, height: 56)
            VStack(alignment: .leading, spacing: 3) {
                Text("Pdfmark").font(.system(size: 30, weight: .bold, design: .rounded))
                Text(model.t("app.tagline")).foregroundStyle(.secondary)
            }
            Spacer()
            Label(model.t("app.privacy"), systemImage: "lock.shield")
                .font(.callout)
                .foregroundStyle(.secondary)
        }
    }

    private var dropZone: some View {
        VStack(spacing: 10) {
            Image(systemName: "arrow.down.doc")
                .font(.system(size: 38, weight: .light))
                .foregroundStyle(Brand.gradient)
            Text(model.t("home.drop")).font(.title3.weight(.semibold))
            Text(model.t("home.dropHint")).font(.callout).foregroundStyle(.secondary)
            Button(model.t("home.open")) {
                let urls = model.choose(pdf: true, images: false, multiple: false)
                if !urls.isEmpty { model.open(urls) }
            }
            .buttonStyle(GradientButtonStyle())
            .padding(.top, 4)
        }
        .frame(maxWidth: .infinity)
        .padding(.vertical, 28)
        .background(RoundedRectangle(cornerRadius: 18, style: .continuous)
            .fill(dropping ? Brand.pink.opacity(0.1) : Color.primary.opacity(0.03)))
        .overlay(RoundedRectangle(cornerRadius: 18, style: .continuous)
            .strokeBorder(style: StrokeStyle(lineWidth: 2, dash: [8, 6]))
            .foregroundStyle(dropping ? Brand.pink : Color.primary.opacity(0.15)))
    }

    private var recent: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(model.t("home.recent")).font(.headline)
                Spacer()
                if !model.recents.isEmpty {
                    Button(model.t("home.clearRecent")) { model.clearRecents() }
                        .buttonStyle(.link)
                }
            }
            if model.recents.isEmpty {
                Text(model.t("home.noRecent")).foregroundStyle(.secondary).font(.callout)
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(spacing: 12) {
                        ForEach(model.recents, id: \.self) { url in
                            RecentFile(url: url)
                        }
                    }
                }
            }
        }
        .card()
    }

    private var footer: some View {
        HStack {
            Button(model.t("home.makeDefault")) { model.makeDefault() }
                .buttonStyle(SoftButtonStyle(height: 30))
            Spacer()
            Text(model.t("common.version", ["version": Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? Engine.version]))
                .font(.caption)
                .foregroundStyle(.secondary)
        }
    }
}

struct ToolTile: View {
    @EnvironmentObject var model: AppModel
    let tool: Tool
    let action: () -> Void
    @State private var hover = false

    var body: some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 10) {
                Image(systemName: ToolIcon.symbol(tool.id))
                    .font(.system(size: 20, weight: .semibold))
                    .foregroundStyle(.white)
                    .frame(width: 40, height: 40)
                    .background(RoundedRectangle(cornerRadius: 11, style: .continuous).fill(ToolIcon.color(tool.color).gradient))
                Text(model.t("tool.\(tool.id).title")).font(.headline)
                Text(model.t("tool.\(tool.id).about"))
                    .font(.callout)
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
                    .fixedSize(horizontal: false, vertical: true)
                Spacer(minLength: 0)
            }
            .frame(maxWidth: .infinity, minHeight: 128, alignment: .topLeading)
            .card(padding: 16, radius: 14)
            .scaleEffect(hover ? 1.02 : 1)
            .animation(.snappy(duration: 0.15), value: hover)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { hover = $0 }
    }
}

struct RecentFile: View {
    @EnvironmentObject var model: AppModel
    let url: URL
    @State private var thumb: NSImage?

    var body: some View {
        Button { model.open([url]) } label: {
            VStack(spacing: 6) {
                ZStack {
                    RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.05))
                    if let thumb {
                        Image(nsImage: thumb).resizable().scaledToFit()
                    } else {
                        Image(systemName: "doc.richtext").font(.title).foregroundStyle(.secondary)
                    }
                }
                .frame(width: 96, height: 124)
                .shadow(color: .black.opacity(0.12), radius: 3, y: 1)
                Text(url.lastPathComponent).font(.caption).lineLimit(1).truncationMode(.middle).frame(width: 110)
            }
        }
        .buttonStyle(.plain)
        .help(url.path)
        .task {
            let u = url
            let password = model.knownPassword(u)
            thumb = await Task.detached { Rendering.preview(u, width: 96, password: password) }.value
        }
    }
}

import AppKit
import PdfmarkKit
import SwiftUI
import UniformTypeIdentifiers

/// Makes a new signature: drawn with the mouse or trackpad, typed in a handwriting font, or from a
/// picture of a signature on paper.
struct SignatureMaker: View {
    @EnvironmentObject var model: AppModel
    @Environment(\.dismiss) private var dismiss
    let done: (Data) -> Void

    @State private var tab = "draw"
    @State private var strokes: [[CGPoint]] = []
    @State private var name = ""
    @State private var font = "Snell Roundhand"
    @State private var picture: CGImage?
    @State private var removeWhite = true
    @State private var ink = Color(red: 0.05, green: 0.1, blue: 0.45)

    private let pad = CGSize(width: 520, height: 190)
    private let fonts = ["Snell Roundhand", "Bradley Hand", "Noteworthy", "Savoye LET"]

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(model.t("sign.new")).font(.title3.weight(.semibold))
            PillPicker(options: [
                PillOption(value: "draw", title: model.t("sign.draw"), icon: "scribble"),
                PillOption(value: "type", title: model.t("sign.type"), icon: "keyboard"),
                PillOption(value: "picture", title: model.t("sign.import"), icon: "photo"),
            ], selection: $tab)
            ZStack {
                RoundedRectangle(cornerRadius: 12).fill(Color.white)
                RoundedRectangle(cornerRadius: 12).strokeBorder(Color.primary.opacity(0.15))
                switch tab {
                case "type": typed
                case "picture": imported
                default: drawing
                }
            }
            .frame(width: pad.width, height: pad.height)
            HStack {
                ColorPicker(model.t("sign.color"), selection: $ink).disabled(tab == "picture")
                if tab == "type" {
                    Picker("", selection: $font) { ForEach(fonts, id: \.self) { Text($0).tag($0) } }.labelsHidden().frame(width: 180)
                }
                if tab == "picture" { Toggle(model.t("sign.removeWhite"), isOn: $removeWhite) }
                Spacer()
            }
            HStack {
                if tab == "draw" { Button(model.t("sign.clear")) { strokes = [] } }
                if tab == "picture" {
                    Button(model.t("sign.importChoose")) {
                        let urls = model.choose(pdf: false, images: true, multiple: false)
                        if let url = urls.first, let src = CGImageSourceCreateWithURL(url as CFURL, nil) {
                            picture = CGImageSourceCreateImageAtIndex(src, 0, nil)
                        }
                    }
                }
                Spacer()
                Button(model.t("common.cancel")) { dismiss() }.keyboardShortcut(.cancelAction)
                Button(model.t("sign.keep")) {
                    if let png = makePng() {
                        done(png)
                        dismiss()
                    }
                }
                .keyboardShortcut(.defaultAction)
                .disabled(!ready)
            }
        }
        .padding(22)
    }

    private var ready: Bool {
        switch tab {
        case "type": return !name.trimmingCharacters(in: .whitespaces).isEmpty
        case "picture": return picture != nil
        default: return strokes.contains { $0.count > 1 }
        }
    }

    private var drawing: some View {
        ZStack {
            if strokes.isEmpty { Text(model.t("sign.drawHint")).foregroundStyle(.secondary) }
            InkPath(strokes: strokes).stroke(ink, style: StrokeStyle(lineWidth: 3, lineCap: .round, lineJoin: .round))
        }
        .frame(width: pad.width, height: pad.height)
        .contentShape(Rectangle())
        .gesture(DragGesture(minimumDistance: 0).onChanged { v in
            if v.translation == .zero || strokes.isEmpty { strokes.append([v.location]) } else { strokes[strokes.count - 1].append(v.location) }
        }.onEnded { _ in strokes.append([]) })
    }

    private var typed: some View {
        VStack {
            TextField(model.t("sign.typeHere"), text: $name).textFieldStyle(.roundedBorder).frame(width: 300)
            Text(name.isEmpty ? " " : name).font(.custom(font, size: 54)).foregroundStyle(ink).lineLimit(1).minimumScaleFactor(0.3)
                .padding(.horizontal, 20)
        }
    }

    @ViewBuilder private var imported: some View {
        if let picture {
            let shown = removeWhite ? (Ink.removeWhite(picture) ?? picture) : picture
            Image(decorative: shown, scale: 1).resizable().scaledToFit().padding(10)
        } else {
            Image(systemName: "photo").font(.largeTitle).foregroundStyle(.secondary)
        }
    }

    @MainActor private func makePng() -> Data? {
        var image: CGImage?
        switch tab {
        case "type":
            let r = ImageRenderer(content: Text(name).font(.custom(font, size: 72)).foregroundStyle(ink).fixedSize().padding(8))
            r.scale = 3
            r.isOpaque = false
            image = r.cgImage
        case "picture":
            guard let picture else { return nil }
            image = removeWhite ? Ink.removeWhite(picture) : picture
        default:
            let r = ImageRenderer(content: InkPath(strokes: strokes)
                .stroke(ink, style: StrokeStyle(lineWidth: 3, lineCap: .round, lineJoin: .round))
                .frame(width: pad.width, height: pad.height))
            r.scale = 3
            r.isOpaque = false
            image = r.cgImage
        }
        guard let image else { return nil }
        return Rendering.png(Ink.trim(image))
    }
}

struct InkPath: Shape {
    let strokes: [[CGPoint]]

    func path(in rect: CGRect) -> Path {
        var p = Path()
        for s in strokes where !s.isEmpty {
            p.move(to: s[0])
            if s.count == 1 { p.addLine(to: CGPoint(x: s[0].x + 0.5, y: s[0].y + 0.5)) }
            for pt in s.dropFirst() { p.addLine(to: pt) }
        }
        return p
    }
}

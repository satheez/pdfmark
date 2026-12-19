import SwiftUI

/// Colours from the logo, and small views the pages share.
enum Brand {
    // Crimson, coral and amber, from the icon.
    static let violet = Color(red: 190 / 255, green: 18 / 255, blue: 60 / 255)
    static let pink = Color(red: 239 / 255, green: 68 / 255, blue: 68 / 255)
    static let orange = Color(red: 245 / 255, green: 158 / 255, blue: 11 / 255)
    static let gradient = LinearGradient(colors: [violet, pink, orange], startPoint: .topLeading, endPoint: .bottomTrailing)
}

/// A frosted rounded panel that follows light and dark mode.
struct CardBackground: ViewModifier {
    var padding: CGFloat = 18
    var radius: CGFloat = 16
    @Environment(\.colorScheme) private var scheme

    func body(content: Content) -> some View {
        content
            .padding(padding)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: radius, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous)
                .strokeBorder(scheme == .dark ? Color.white.opacity(0.08) : Color.black.opacity(0.06)))
            .shadow(color: .black.opacity(scheme == .dark ? 0.3 : 0.07), radius: 14, y: 6)
    }
}

extension View {
    func card(padding: CGFloat = 18, radius: CGFloat = 16) -> some View { modifier(CardBackground(padding: padding, radius: radius)) }
}

/// Soft coloured light behind every page, from the logo's colours.
struct AmbientBackground: View {
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        GeometryReader { geo in
            ZStack {
                Color(nsColor: .windowBackgroundColor)
                glow(Brand.violet, 560, x: -0.28, y: -0.52, geo.size, light: 0.20, dark: 0.42)
                glow(Brand.pink, 480, x: 0.18, y: -0.58, geo.size, light: 0.16, dark: 0.32)
                glow(Brand.orange, 420, x: 0.48, y: -0.30, geo.size, light: 0.11, dark: 0.22)
            }
            .frame(width: geo.size.width, height: geo.size.height)
        }
        .ignoresSafeArea()
        .allowsHitTesting(false)
    }

    private func glow(_ color: Color, _ size: CGFloat, x: CGFloat, y: CGFloat, _ area: CGSize, light: Double, dark: Double) -> some View {
        Circle()
            .fill(color)
            .frame(width: size, height: size)
            .blur(radius: 150)
            .offset(x: area.width * x, y: area.height * y)
            .opacity(scheme == .dark ? dark : light)
    }
}

/// The main action: a capsule filled with the logo's gradient.
struct GradientButtonStyle: ButtonStyle {
    var height: CGFloat = 38

    func makeBody(configuration: Configuration) -> some View {
        GradientButtonBody(configuration: configuration, height: height)
    }

    private struct GradientButtonBody: View {
        let configuration: ButtonStyleConfiguration
        let height: CGFloat
        @Environment(\.isEnabled) private var enabled

        var body: some View {
            configuration.label
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(.white)
                .padding(.horizontal, 20)
                .frame(height: height)
                .background(Capsule().fill(Brand.gradient))
                .overlay(Capsule().strokeBorder(.white.opacity(0.22), lineWidth: 1))
                .shadow(color: Brand.pink.opacity(enabled ? 0.35 : 0), radius: 10, y: 4)
                .opacity(enabled ? (configuration.isPressed ? 0.85 : 1) : 0.4)
                .scaleEffect(configuration.isPressed ? 0.98 : 1)
                .contentShape(Capsule())
        }
    }
}

/// A quiet button: a light capsule that darkens a little on hover.
struct SoftButtonStyle: ButtonStyle {
    var height: CGFloat = 38

    func makeBody(configuration: Configuration) -> some View {
        SoftButtonBody(configuration: configuration, height: height)
    }

    private struct SoftButtonBody: View {
        let configuration: ButtonStyleConfiguration
        let height: CGFloat
        @State private var hover = false

        var body: some View {
            configuration.label
                .font(.system(size: 13, weight: .medium))
                .foregroundStyle(.primary)
                .padding(.horizontal, 14)
                .frame(height: height)
                .background(Capsule().fill(Color.primary.opacity(configuration.isPressed ? 0.14 : hover ? 0.1 : 0.06)))
                .contentShape(Capsule())
                .onHover { hover = $0 }
        }
    }
}

/// A round button with just a symbol, for rows of actions.
struct IconButtonStyle: ButtonStyle {
    var tint: Color = .primary
    var filled = false

    func makeBody(configuration: Configuration) -> some View {
        IconButtonBody(configuration: configuration, tint: tint, filled: filled)
    }

    private struct IconButtonBody: View {
        let configuration: ButtonStyleConfiguration
        let tint: Color
        let filled: Bool
        @State private var hover = false

        var body: some View {
            configuration.label
                .labelStyle(.iconOnly)
                .font(.system(size: 13, weight: .semibold))
                .foregroundStyle(filled ? Color.white : tint)
                .frame(width: 32, height: 32)
                .background {
                    if filled { Circle().fill(Brand.gradient) }
                    else { Circle().fill(Color.primary.opacity(configuration.isPressed ? 0.16 : hover ? 0.11 : 0.06)) }
                }
                .contentShape(Circle())
                .onHover { hover = $0 }
        }
    }
}

struct PillOption<Value: Hashable>: Identifiable {
    let value: Value
    let title: String
    let icon: String
    var id: Value { value }
}

/// Two or three choices in a capsule; the chosen one slides under a gradient.
struct PillPicker<Value: Hashable>: View {
    let options: [PillOption<Value>]
    @Binding var selection: Value
    @Namespace private var ns

    var body: some View {
        HStack(spacing: 2) {
            ForEach(options) { option in
                Button {
                    withAnimation(.snappy(duration: 0.25)) { selection = option.value }
                } label: {
                    Label(option.title, systemImage: option.icon)
                        .font(.system(size: 13, weight: .semibold))
                        .lineLimit(1)
                        .foregroundStyle(option.value == selection ? Color.white : Color.primary.opacity(0.7))
                        .padding(.horizontal, 14)
                        .frame(height: 30)
                        .background {
                            if option.value == selection {
                                Capsule().fill(Brand.gradient).matchedGeometryEffect(id: "pill", in: ns)
                            }
                        }
                        .contentShape(Capsule())
                }
                .buttonStyle(.plain)
            }
        }
        .padding(3)
        .background(Capsule().fill(Color.primary.opacity(0.07)))
        .fixedSize()
    }
}

/// A dropdown drawn as a rounded field: a symbol, the chosen value and a chevron.
struct FieldMenu<Content: View>: View {
    let icon: String
    let title: String
    var width: CGFloat = 220
    @ViewBuilder let content: () -> Content
    @State private var hover = false

    var body: some View {
        Menu {
            content()
        } label: {
            HStack(spacing: 8) {
                Image(systemName: icon).foregroundStyle(Brand.pink).frame(width: 16)
                Text(title).lineLimit(1).truncationMode(.tail).foregroundStyle(.primary)
                Spacer(minLength: 4)
                Image(systemName: "chevron.up.chevron.down").font(.system(size: 10, weight: .bold)).foregroundStyle(.secondary)
            }
            .font(.system(size: 13, weight: .medium))
            .padding(.horizontal, 12)
            .frame(width: width, height: 36)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(hover ? 0.09 : 0.055)))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(Color.primary.opacity(0.09)))
            .contentShape(Rectangle())
        }
        .menuStyle(.button)
        .buttonStyle(.plain)
        .menuIndicator(.hidden)
        .fixedSize()
        .onHover { hover = $0 }
    }
}

/// A slim progress bar in the logo's colours. With no fraction it shows a moving stripe, unless idle.
struct GradientProgress: View {
    var fraction: Double?
    var busy = true
    @State private var phase: CGFloat = -0.35

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.primary.opacity(0.08))
                if let fraction {
                    Capsule().fill(Brand.gradient)
                        .frame(width: max(6, geo.size.width * min(max(fraction, 0), 1)))
                        .animation(.easeOut(duration: 0.3), value: fraction)
                } else if busy {
                    Capsule().fill(Brand.gradient)
                        .frame(width: geo.size.width * 0.35)
                        .offset(x: geo.size.width * phase)
                        .onAppear {
                            withAnimation(.easeInOut(duration: 1.2).repeatForever(autoreverses: true)) { phase = 0.65 }
                        }
                }
            }
            .clipShape(Capsule())
        }
        .frame(height: 6)
    }
}

/// A small heading over a group of controls.
struct FieldTitle: View {
    let text: String
    var body: some View {
        Text(text.uppercased())
            .font(.system(size: 10.5, weight: .semibold))
            .kerning(0.6)
            .foregroundStyle(.secondary)
    }
}

/// A choice shown as a tile: a title, an optional note, and a check when picked.
struct ChoiceTile: View {
    let title: String
    let note: String?
    let selected: Bool
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            VStack(alignment: .leading, spacing: 3) {
                HStack(alignment: .firstTextBaseline, spacing: 6) {
                    Text(title).font(.headline).lineLimit(1).minimumScaleFactor(0.8)
                    Spacer(minLength: 0)
                    Image(systemName: selected ? "checkmark.circle.fill" : "circle")
                        .foregroundStyle(selected ? Brand.pink : Color.secondary.opacity(0.5))
                }
                if let note {
                    Text(note).font(.caption).foregroundStyle(.secondary).lineLimit(2).fixedSize(horizontal: false, vertical: true)
                }
            }
            .padding(.horizontal, 12)
            .padding(.vertical, 10)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .frame(minHeight: note == nil ? 40 : 62)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(selected ? Brand.pink.opacity(0.12) : Color.primary.opacity(0.04)))
            .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(selected ? Brand.pink : Color.primary.opacity(0.1), lineWidth: selected ? 1.5 : 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// A small rounded label.
struct Pill: View {
    let text: String
    var systemImage: String?
    var tint: Color = .secondary

    var body: some View {
        HStack(spacing: 4) {
            if let systemImage { Image(systemName: systemImage) }
            Text(text)
        }
        .font(.caption.weight(.medium))
        .padding(.horizontal, 8)
        .padding(.vertical, 3)
        .foregroundStyle(tint)
        .background(Capsule().fill(tint.opacity(0.13)))
    }
}

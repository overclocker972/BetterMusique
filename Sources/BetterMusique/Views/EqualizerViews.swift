import SwiftUI

/// Curseur vertical en verre (-12…+12 dB). Double-clic = 0 dB. Flèches ↑↓ au clavier.
struct GlassVerticalSlider: View {
    @Binding var value: Double
    var range: ClosedRange<Double> = -12...12
    var label: String
    var enabled = true
    var height: CGFloat = 180
    @State private var dragging = false
    @State private var hovering = false
    @FocusState private var focused: Bool

    var body: some View {
        let span = range.upperBound - range.lowerBound
        VStack(spacing: 6) {
            Text(format(value))
                .font(.system(size: 10, weight: .semibold).monospacedDigit())
                .foregroundStyle(dragging ? .primary : .secondary)
                .frame(height: 12)
            GeometryReader { geo in
                let h = geo.size.height
                let knob: CGFloat = 22
                let travel = h - knob
                let frac = (value - range.lowerBound) / span
                let y = travel * (1 - frac)
                let zeroY = travel * (1 - (0 - range.lowerBound) / span) + knob / 2
                ZStack(alignment: .top) {
                    // Rail
                    Capsule()
                        .fill(Color.primary.opacity(0.08))
                        .frame(width: 8)
                        .glassSurface(in: Capsule())
                        .frame(maxWidth: .infinity)
                    // Remplissage depuis 0 dB
                    let top = min(zeroY, y + knob / 2), bottom = max(zeroY, y + knob / 2)
                    Capsule()
                        .fill(Color.accentColor.opacity(enabled ? 0.85 : 0.3))
                        .frame(width: 4, height: max(0, bottom - top))
                        .offset(y: top)
                        .frame(maxWidth: .infinity, alignment: .center)
                    // Repère 0 dB
                    Rectangle().fill(Color.primary.opacity(0.25)).frame(width: 14, height: 1)
                        .offset(y: zeroY)
                    // Bouton
                    Circle()
                        .fill(.clear)
                        .frame(width: knob, height: knob)
                        .glassSurface(in: Circle(), interactive: true, tint: enabled ? Color.accentColor.opacity(dragging ? 0.45 : 0.25) : nil)
                        .overlay(Circle().strokeBorder(Color.white.opacity(focused ? 0.7 : 0.25), lineWidth: focused ? 1.5 : 0.5))
                        .scaleEffect(dragging ? 1.15 : (hovering ? 1.06 : 1))
                        .shadow(color: .black.opacity(0.25), radius: 3, y: 1)
                        .offset(y: y)
                }
                .contentShape(Rectangle())
                .gesture(
                    DragGesture(minimumDistance: 0)
                        .onChanged { g in
                            dragging = true
                            let f = 1 - min(1, max(0, (g.location.y - knob / 2) / max(1, travel)))
                            value = snap(range.lowerBound + f * span)
                        }
                        .onEnded { _ in dragging = false }
                )
                .onTapGesture(count: 2) { value = 0 }
            }
            .frame(width: 34, height: height)
            .onHover { h in withAnimation(.easeOut(duration: 0.12)) { hovering = h } }
            Text(label)
                .font(.system(size: 10, weight: .medium))
                .foregroundStyle(.secondary)
                .lineLimit(1)
                .fixedSize()
        }
        .opacity(enabled ? 1 : 0.55)
        .animation(.spring(response: 0.25, dampingFraction: 0.8), value: dragging)
        .focusable()
        .focused($focused)
        .onKeyPress(.upArrow) { value = snap(min(range.upperBound, value + 0.5)); return .handled }
        .onKeyPress(.downArrow) { value = snap(max(range.lowerBound, value - 0.5)); return .handled }
        .accessibilityElement()
        .accessibilityLabel("\(label) hertz")
        .accessibilityValue(format(value))
        .accessibilityAdjustableAction { dir in
            value = snap(dir == .increment ? min(range.upperBound, value + 1) : max(range.lowerBound, value - 1))
        }
        .help("\(label) Hz · double-clic pour 0 dB")
    }

    private func snap(_ v: Double) -> Double { (v * 2).rounded() / 2 }
    private func format(_ v: Double) -> String {
        v == 0 ? "0" : (v > 0 ? "+" : "−") + String(format: v.truncatingRemainder(dividingBy: 1) == 0 ? "%.0f" : "%.1f", abs(v))
    }
}

/// Égaliseur complet (Réglages ▸ Audio) ou compact (lecteur plein écran).
struct EqualizerPanel: View {
    @Environment(AppModel.self) private var model
    var compact = false
    @State private var naming = false
    @State private var newName = ""
    @State private var renamingID: String?
    @State private var renameText = ""
    @State private var confirmDelete: EQPreset?

    var body: some View {
        let settings = model.settings
        let d = settings.data
        VStack(alignment: .leading, spacing: compact ? 12 : 16) {
            HStack(spacing: 12) {
                Toggle(isOn: Binding(get: { d.eqEnabled }, set: { settings.data.eqEnabled = $0 })) {
                    Text("Égaliseur").font(.system(size: compact ? 14 : 15, weight: .semibold))
                }
                .toggleStyle(.switch)
                Spacer()
                presetMenu(d)
                if !compact {
                    Button {
                        newName = d.allPresets.first { $0.id == d.eqPresetID && !$0.isBuiltIn }?.name ?? ""
                        naming = true
                    } label: { Label("Enregistrer…", systemImage: "square.and.arrow.down") }
                        .glassButton()
                        .help("Enregistrer ces réglages comme préréglage personnel")
                }
            }
            HStack(alignment: .bottom, spacing: compact ? 4 : 8) {
                GlassVerticalSlider(value: Binding(get: { d.eqPreamp }, set: { settings.setPreamp($0) }),
                                    label: "Préampli", enabled: d.eqEnabled, height: compact ? 130 : 180)
                Divider().frame(height: compact ? 120 : 170).padding(.horizontal, compact ? 2 : 6)
                ForEach(0..<10, id: \.self) { i in
                    GlassVerticalSlider(value: Binding(get: { d.eqBands[i] }, set: { settings.setBand(i, $0) }),
                                        label: EQPreset.frequencyLabels[i], enabled: d.eqEnabled, height: compact ? 130 : 180)
                }
            }
            .frame(maxWidth: .infinity)
            .padding(.vertical, compact ? 8 : 12)
            .padding(.horizontal, 10)
            .glassSurface(in: RoundedRectangle(cornerRadius: 20, style: .continuous))
            if !compact {
                HStack(spacing: 6) {
                    Image(systemName: "info.circle").foregroundStyle(.secondary)
                    Text("Changement immédiat, sans coupure. Un limiteur évite la saturation quand vous montez des bandes. Double-clic sur un curseur : 0 dB.")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                if !d.customPresets.isEmpty {
                    Text("Mes préréglages").font(.system(size: 13, weight: .semibold)).padding(.top, 4)
                    VStack(spacing: 4) {
                        ForEach(d.customPresets) { p in customRow(p, active: d.eqPresetID == p.id) }
                    }
                }
            }
        }
        .alert("Nouveau préréglage", isPresented: $naming) {
            TextField("Nom", text: $newName)
            Button("Enregistrer") { model.settings.saveCustomPreset(named: newName) }.keyboardShortcut(.defaultAction)
            Button("Annuler", role: .cancel) {}
        } message: {
            Text("Les 10 bandes et le préampli actuels seront mémorisés. Un nom déjà utilisé met à jour ce préréglage.")
        }
        .alert("Renommer le préréglage", isPresented: Binding(get: { renamingID != nil }, set: { if !$0 { renamingID = nil } })) {
            TextField("Nom", text: $renameText)
            Button("Renommer") { if let id = renamingID { model.settings.renameCustomPreset(id, to: renameText) }; renamingID = nil }
                .keyboardShortcut(.defaultAction)
            Button("Annuler", role: .cancel) { renamingID = nil }
        }
        .confirmationDialog("Supprimer « \(confirmDelete?.name ?? "") » ?",
                            isPresented: Binding(get: { confirmDelete != nil }, set: { if !$0 { confirmDelete = nil } }),
                            titleVisibility: .visible) {
            Button("Supprimer", role: .destructive) { if let p = confirmDelete { model.settings.deleteCustomPreset(p.id) }; confirmDelete = nil }
            Button("Annuler", role: .cancel) { confirmDelete = nil }
        }
    }

    private func presetMenu(_ d: SettingsData) -> some View {
        let current = d.allPresets.first { $0.id == d.eqPresetID }
        return Menu {
            Section("Préréglages") {
                ForEach(EQPreset.builtIn) { p in presetButton(p, active: d.eqPresetID == p.id) }
            }
            if !d.customPresets.isEmpty {
                Section("Mes préréglages") {
                    ForEach(d.customPresets) { p in presetButton(p, active: d.eqPresetID == p.id) }
                }
            }
        } label: {
            Label(current?.name ?? "Personnalisé", systemImage: "slider.vertical.3")
                .frame(minWidth: compact ? 120 : 150, alignment: .leading)
        }
        .menuStyle(.button)
        .glassButton()
        .fixedSize()
        .help("Choisir un préréglage")
    }

    private func presetButton(_ p: EQPreset, active: Bool) -> some View {
        Button {
            model.settings.applyPreset(p)
        } label: {
            if active { Label(p.name, systemImage: "checkmark") } else { Text(p.name) }
        }
    }

    private func customRow(_ p: EQPreset, active: Bool) -> some View {
        HStack(spacing: 10) {
            Image(systemName: active ? "checkmark.circle.fill" : "circle")
                .foregroundStyle(active ? Color.accentColor : Color.secondary)
            Text(p.name).lineLimit(1)
            Spacer()
            Button("Appliquer") { model.settings.applyPreset(p) }.glassButton().controlSize(.small)
            Button { renameText = p.name; renamingID = p.id } label: { Image(systemName: "pencil") }
                .glassButton().controlSize(.small).help("Renommer")
            Button { confirmDelete = p } label: { Image(systemName: "trash") }
                .glassButton().controlSize(.small).help("Supprimer")
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 5)
        .glassSurface(in: RoundedRectangle(cornerRadius: 12, style: .continuous))
    }
}

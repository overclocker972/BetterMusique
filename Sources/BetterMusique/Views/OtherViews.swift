import AppKit
import SwiftUI

// MARK: - ⌘P : choix rapide de playlist avec recherche

struct PlaylistPickerView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dismiss) private var dismiss
    @State private var query = ""
    @State private var highlighted = 0
    @FocusState private var focused: Bool

    private var filtered: [Playlist] {
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return model.playlists.playlists }
        return model.playlists.playlists.filter { $0.name.localizedStandardContains(q) }
    }

    private var rowCount: Int { filtered.count + 1 }

    var body: some View {
        let targets = model.pickerTargets
        let items = filtered
        let trimmed = query.trimmingCharacters(in: .whitespaces)
        VStack(alignment: .leading, spacing: 14) {
            HStack(spacing: 12) {
                MosaicArtwork(tracks: targets.compactMap { model.library.tracksByPath[$0] }, cornerRadius: 8)
                    .frame(width: 44, height: 44)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Ajouter à une playlist").font(.headline)
                    Text(subtitle(targets))
                        .font(.subheadline)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
            }

            TextField("Rechercher ou créer une playlist", text: $query)
                .textFieldStyle(.roundedBorder)
                .controlSize(.large)
                .focused($focused)
                .onSubmit { choose(highlighted) }
                .onKeyPress(.downArrow) { highlighted = min(highlighted + 1, rowCount - 1); return .handled }
                .onKeyPress(.upArrow) { highlighted = max(highlighted - 1, 0); return .handled }
                .onChange(of: query) { highlighted = 0 }

            ScrollViewReader { proxy in
                ScrollView {
                    VStack(spacing: 2) {
                        ForEach(Array(items.enumerated()), id: \.element.id) { i, playlist in
                            let all = targets.allSatisfy { model.playlists.contains($0, in: playlist.id) }
                            PickerRow(
                                icon: "music.note.list",
                                title: playlist.name,
                                detail: Format.count(playlist.trackPaths.count, "titre"),
                                checked: all,
                                highlighted: highlighted == i
                            )
                            .id(i)
                            .onTapGesture { choose(i) }
                            .onHover { if $0 { highlighted = i } }
                        }
                        PickerRow(
                            icon: "plus.circle.fill",
                            title: trimmed.isEmpty ? "Nouvelle playlist…" : "Créer « \(trimmed) »",
                            detail: nil,
                            checked: false,
                            highlighted: highlighted == items.count
                        )
                        .id(items.count)
                        .onTapGesture { choose(items.count) }
                        .onHover { if $0 { highlighted = items.count } }
                    }
                    .padding(4)
                }
                .onChange(of: highlighted) { _, v in proxy.scrollTo(v) }
            }
            .frame(height: 250)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(0.04)))

            HStack {
                Text("↑↓ pour choisir · ↩ pour valider")
                    .font(.caption)
                    .foregroundStyle(.secondary)
                Spacer()
                Button("Annuler") { dismiss() }
                    .keyboardShortcut(.cancelAction)
            }
        }
        .padding(20)
        .frame(width: 400)
        .onAppear { focused = true }
    }

    private func subtitle(_ targets: [String]) -> String {
        if targets.count == 1, let t = model.library.tracksByPath[targets[0]] { return "\(t.title) — \(t.artist)" }
        return Format.count(targets.count, "morceau", "morceaux")
    }

    private func choose(_ i: Int) {
        let items = filtered
        let targets = model.pickerTargets
        if i < items.count {
            dismiss()
            model.add(targets, to: items[i].id)
        } else {
            let name = query.trimmingCharacters(in: .whitespaces)
            dismiss()
            if name.isEmpty {
                model.requestNewPlaylist(with: targets)
            } else {
                model.createPlaylist(named: name, adding: targets)
            }
        }
    }
}

private struct PickerRow: View {
    let icon: String
    let title: String
    let detail: String?
    let checked: Bool
    let highlighted: Bool

    var body: some View {
        HStack(spacing: 10) {
            Image(systemName: icon)
                .foregroundStyle(highlighted ? Color.white : Color.accentColor)
                .frame(width: 18)
            Text(title).lineLimit(1)
            Spacer()
            if let detail {
                Text(detail)
                    .font(.caption)
                    .foregroundStyle(highlighted ? Color.white.opacity(0.8) : Color.secondary)
            }
            if checked {
                Image(systemName: "checkmark").font(.caption.weight(.bold))
            }
        }
        .foregroundStyle(highlighted ? Color.white : Color.primary)
        .padding(.horizontal, 10)
        .padding(.vertical, 7)
        .background(RoundedRectangle(cornerRadius: 7, style: .continuous).fill(highlighted ? Color.accentColor : .clear))
        .contentShape(Rectangle())
    }
}

// MARK: - Premier lancement

struct OnboardingView: View {
    @Environment(AppModel.self) private var model
    @State private var appeared = false

    var body: some View {
        ZStack {
            AnimatedMeshBackground(palette: ColorExtractor.fallback, dim: 0.12)
                .ignoresSafeArea()
            VStack(spacing: 18) {
                Image(nsImage: NSApp.applicationIconImage)
                    .resizable()
                    .frame(width: 112, height: 112)
                    .shadow(color: .black.opacity(0.3), radius: 18, y: 10)
                Text("Bienvenue dans BetterMusique")
                    .font(.system(size: 30, weight: .bold))
                    .multilineTextAlignment(.center)
                Text("Choisissez le dossier qui contient votre musique.\nBetterMusique le surveille : chaque nouveau morceau arrive automatiquement dans Général.")
                    .font(.system(size: 14))
                    .multilineTextAlignment(.center)
                    .foregroundStyle(.white.opacity(0.85))
                    .fixedSize(horizontal: false, vertical: true)
                Button {
                    model.chooseFolder()
                } label: {
                    Label("Choisir mon dossier musique…", systemImage: "folder.fill")
                        .font(.system(size: 14, weight: .semibold))
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                }
                .glassButton(prominent: true)
                .controlSize(.extraLarge)
                .padding(.top, 6)
                Text("Suggestion : Documents ▸ Musique")
                    .font(.caption)
                    .foregroundStyle(.white.opacity(0.7))
            }
            .foregroundStyle(.white)
            .padding(44)
            .frame(maxWidth: 520)
            .glassSurface(in: RoundedRectangle(cornerRadius: 32, style: .continuous))
            .scaleEffect(appeared ? 1 : 0.94)
            .opacity(appeared ? 1 : 0)
        }
        .environment(\.colorScheme, .dark)
        .onAppear { withAnimation(.spring(response: 0.7, dampingFraction: 0.8).delay(0.1)) { appeared = true } }
    }
}

// MARK: - Réglages (⌘,)

struct SettingsView: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Form {
            Section("Bibliothèque") {
                LabeledContent("Dossier musique") {
                    Text(model.access.rootURL?.path(percentEncoded: false) ?? "Aucun")
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(.secondary)
                        .textSelection(.enabled)
                }
                LabeledContent("Contenu") {
                    Text("\(Format.count(model.library.allTracks.count, "morceau", "morceaux")) · \(Format.count(model.playlists.playlists.count, "playlist"))")
                        .foregroundStyle(.secondary)
                }
                HStack {
                    Button("Changer de dossier…") { model.chooseFolder() }
                    Button("Réanalyser") { model.library.rescan() }
                        .disabled(model.access.rootURL == nil)
                    Spacer()
                    if let root = model.access.rootURL {
                        Button("Ouvrir dans le Finder") { NSWorkspace.shared.open(root) }
                    }
                }
            }
            Section("Données") {
                LabeledContent("Playlists et cache") {
                    Text(AppPaths.supportDirectory.path(percentEncoded: false))
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .foregroundStyle(.secondary)
                }
                if let problem = model.playlists.loadProblem {
                    Label(problem + " Lecture seule.", systemImage: "lock.trianglebadge.exclamationmark.fill")
                        .foregroundStyle(.orange)
                }
                Button("Afficher les données dans le Finder") {
                    NSWorkspace.shared.activateFileViewerSelecting([AppPaths.playlists])
                }
            }
            Section("Sauvegardes des playlists") {
                BackupsList()
            }
            Section("Raccourcis") {
                shortcut("Lecture / pause", "Espace")
                shortcut("Morceau suivant / précédent", "⌘→ / ⌘←")
                shortcut("Ajouter la sélection à une playlist", "⌘P")
                shortcut("Nouvelle playlist", "⌘N")
                shortcut("Annuler", "⌘Z")
                shortcut("Lecteur plein écran", "⌘L · Échap pour revenir")
                shortcut("Accueil / Général / Bibliothèque", "⌘1 / ⌘2 / ⌘3")
            }
        }
        .formStyle(.grouped)
        .frame(width: 560)
        .frame(minHeight: 420, idealHeight: 620)
        .onAppear { model.playlists.refreshBackups() }
    }

    private func shortcut(_ label: String, _ keys: String) -> some View {
        LabeledContent(label) { Text(keys).foregroundStyle(.secondary).monospaced() }
    }
}

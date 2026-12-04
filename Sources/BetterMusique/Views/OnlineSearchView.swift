import AppKit
import SwiftUI

/// « Rechercher en ligne » : on tape un titre, l'app cherche sur YouTube puis SoundCloud,
/// choisit le bon résultat (classement + Apple Intelligence) et le télécharge en arrière-plan
/// dans le dossier musique, rangé comme Downtify.
struct OnlineSearchView: View {
    @Environment(AppModel.self) private var model
    @FocusState private var fieldFocused: Bool

    var body: some View {
        let online = model.online
        ScrollView {
            VStack(alignment: .leading, spacing: 26) {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Rechercher en ligne")
                        .font(.system(size: 34, weight: .bold))
                    Text("YouTube, puis SoundCloud en secours. Le morceau arrive dans ton dossier musique, rangé comme Downtify.")
                        .font(.system(size: 14))
                        .foregroundStyle(.secondary)
                }

                searchBar
                optionsRow

                if let hint = online.tools.installHint {
                    ToolsMissingCard(hint: hint)
                }

                if let error = online.searchError {
                    Label(error, systemImage: "exclamationmark.triangle.fill")
                        .foregroundStyle(.orange)
                        .font(.callout)
                        .textSelection(.enabled)
                }

                if let best = online.best {
                    VStack(alignment: .leading, spacing: 12) {
                        Text("Meilleur résultat").font(.system(size: 21, weight: .bold))
                        BestResultCard(result: best, pick: online.bestSource)
                    }
                    .transition(.opacity.combined(with: .move(edge: .top)))
                    .id(best.id)
                }

                let others = online.results.filter { $0.id != online.bestID }
                if !others.isEmpty {
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Autres résultats").font(.system(size: 21, weight: .bold))
                        VStack(spacing: 2) {
                            ForEach(others) { r in
                                OnlineResultRow(result: r)
                            }
                        }
                    }
                } else if online.searchedQuery != nil, !online.isSearching, online.results.isEmpty, online.searchError == nil {
                    EmptyStateView(title: "Aucun résultat", systemImage: "magnifyingglass",
                                   message: "Rien trouvé sur YouTube ni SoundCloud pour « \(online.searchedQuery ?? "") ». Essayez avec le nom de l'artiste.")
                }

                if !online.downloads.isEmpty {
                    DownloadsSection()
                }

                if online.searchedQuery == nil, online.downloads.isEmpty, !online.isSearching {
                    EmptyStateView(title: "Trouve un morceau",
                                   systemImage: "globe",
                                   message: "Tape un titre (et l'artiste si tu le connais), puis Entrée.")
                        .padding(.top, 20)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 30)
            .padding(.top, 22)
            .padding(.bottom, 30)
            .animation(.spring(response: 0.42, dampingFraction: 0.86), value: online.bestID)
            .animation(.spring(response: 0.42, dampingFraction: 0.86), value: online.downloads.map(\.id))
        }
        .navigationTitle("Rechercher en ligne")
        .onAppear {
            if online.searchedQuery == nil { fieldFocused = true }
            if model.settings.data.onlineUseAI { AIResultPicker.prewarm() }
        }
    }

    private var searchBar: some View {
        @Bindable var online = model.online
        return HStack(spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .foregroundStyle(.secondary)
                TextField("Titre, artiste…", text: $online.query)
                    .textFieldStyle(.plain)
                    .font(.system(size: 16))
                    .focused($fieldFocused)
                    .onSubmit { online.search() }
                if !online.query.isEmpty {
                    Button {
                        online.clearSearch()
                        fieldFocused = true
                    } label: {
                        Image(systemName: "xmark.circle.fill").foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help("Effacer")
                }
            }
            .padding(.horizontal, 16)
            .frame(height: 44)
            .glassSurface(in: Capsule(), interactive: true)
            .contentShape(Capsule())
            .onTapGesture { fieldFocused = true }

            Button {
                online.search()
            } label: {
                HStack(spacing: 6) {
                    if online.isSearching {
                        ProgressView().controlSize(.small)
                    } else {
                        Image(systemName: "sparkle.magnifyingglass")
                    }
                    Text("Rechercher")
                }
                .padding(.horizontal, 6)
                .frame(height: 30)
            }
            .glassButton(prominent: true)
            .controlSize(.large)
            .disabled(online.query.trimmed.isEmpty || online.isSearching)
        }
        .frame(maxWidth: 720)
    }

    private var optionsRow: some View {
        @Bindable var settings = model.settings
        return HStack(spacing: 18) {
            Toggle(isOn: $settings.data.onlineAutoDownload) {
                Text("Télécharger directement le meilleur résultat")
            }
            .toggleStyle(.switch)
            .controlSize(.small)
            .help("Dès que le meilleur résultat est choisi, il est téléchargé sans attendre un clic.")
            AIStatusChip()
        }
        .font(.system(size: 12.5))
    }
}

// MARK: - Apple Intelligence

private struct AIStatusChip: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let on = model.settings.data.onlineUseAI
        let reason = AIResultPicker.unavailableReason
        Button {
            model.settings.data.onlineUseAI.toggle()
        } label: {
            Label(reason != nil ? "Apple Intelligence indisponible" : (on ? "Apple Intelligence" : "Apple Intelligence désactivé"),
                  systemImage: on && reason == nil ? "apple.intelligence" : "sparkles")
                .foregroundStyle(on && reason == nil ? AnyShapeStyle(LinearGradient(colors: [.orange, .pink, .purple, .blue], startPoint: .leading, endPoint: .trailing)) : AnyShapeStyle(.secondary))
                .padding(.horizontal, 10)
                .padding(.vertical, 4)
                .glassSurface(in: Capsule(), interactive: true)
        }
        .buttonStyle(.plain)
        .disabled(reason != nil)
        .help(reason ?? (on
            ? "Le modèle d'Apple (sur ton Mac, hors ligne) départage les résultats quand le classement hésite. Clic pour désactiver."
            : "Clic pour laisser Apple Intelligence départager les résultats."))
    }
}

// MARK: - Outils manquants

private struct ToolsMissingCard: View {
    @Environment(AppModel.self) private var model
    let hint: String

    var body: some View {
        HStack(alignment: .top, spacing: 14) {
            Image(systemName: "wrench.and.screwdriver.fill")
                .font(.system(size: 22))
                .foregroundStyle(.orange)
            VStack(alignment: .leading, spacing: 8) {
                Text("Il manque un outil pour télécharger").font(.headline)
                Text("BetterMusique utilise yt-dlp (le moteur de Downtify) et ffmpeg. Installe-les une fois dans le Terminal :")
                    .font(.callout).foregroundStyle(.secondary)
                HStack {
                    Text(hint)
                        .font(.system(.callout, design: .monospaced))
                        .textSelection(.enabled)
                        .padding(.horizontal, 10).padding(.vertical, 5)
                        .background(RoundedRectangle(cornerRadius: 8).fill(Color.primary.opacity(0.07)))
                    Button("Copier") {
                        NSPasteboard.general.clearContents()
                        NSPasteboard.general.setString(hint, forType: .string)
                    }
                    .glassButton()
                    Button("Vérifier à nouveau") { model.online.refreshTools() }
                        .glassButton()
                }
            }
            Spacer(minLength: 0)
        }
        .padding(16)
        .frame(maxWidth: 720, alignment: .leading)
        .glassSurface(in: RoundedRectangle(cornerRadius: 20, style: .continuous), tint: .orange.opacity(0.1))
    }
}

// MARK: - Résultats

private struct Thumbnail: View {
    let url: String?
    let size: CGFloat
    var radius: CGFloat = 8

    var body: some View {
        ZStack {
            Color.primary.opacity(0.06)
            if let url, let u = URL(string: url) {
                AsyncImage(url: u, transaction: Transaction(animation: .easeOut(duration: 0.2))) { phase in
                    if let image = phase.image {
                        image.resizable().aspectRatio(contentMode: .fill)
                    } else {
                        Image(systemName: "music.note").foregroundStyle(.tertiary)
                    }
                }
            } else {
                Image(systemName: "music.note").foregroundStyle(.tertiary)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
    }
}

private struct SourceLine: View {
    let result: OnlineResult

    var body: some View {
        HStack(spacing: 5) {
            Image(systemName: result.source.symbol)
                .foregroundStyle(result.source == .youtube ? Color.red : Color.orange)
            Text(result.source.label)
            if !result.uploader.isEmpty { Text("·"); Text(result.uploader).lineLimit(1) }
            if let d = result.duration { Text("·"); Text(Format.time(d)).monospacedDigit() }
        }
        .font(.system(size: 12))
        .foregroundStyle(.secondary)
    }
}

private struct BestResultCard: View {
    @Environment(AppModel.self) private var model
    let result: OnlineResult
    let pick: BestPickSource

    var body: some View {
        let guess = result.guess
        HStack(spacing: 18) {
            Thumbnail(url: result.thumbnail, size: 112, radius: 14)
                .shadow(color: .black.opacity(0.2), radius: 8, y: 4)
            VStack(alignment: .leading, spacing: 6) {
                PickBadge(pick: pick)
                Text(guess.title)
                    .font(.system(size: 20, weight: .bold))
                    .lineLimit(2)
                Text(guess.artist)
                    .font(.system(size: 15, weight: .medium))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                SourceLine(result: result)
                if result.title != guess.title {
                    Text(result.title)
                        .font(.system(size: 11))
                        .foregroundStyle(.tertiary)
                        .lineLimit(1)
                        .help("Titre d'origine sur \(result.source.label)")
                }
            }
            Spacer(minLength: 12)
            DownloadControl(result: result, prominent: true)
        }
        .padding(16)
        .frame(maxWidth: 820, alignment: .leading)
        .glassSurface(in: RoundedRectangle(cornerRadius: 24, style: .continuous),
                      tint: pick == .ai ? Color.purple.opacity(0.1) : Color.accentColor.opacity(0.08))
        .contextMenu { ResultMenu(result: result) }
    }
}

private struct PickBadge: View {
    let pick: BestPickSource

    var body: some View {
        switch pick {
        case .ranking:
            Label("Meilleur résultat", systemImage: "star.fill")
                .badgeStyle(Color.accentColor)
        case .thinking:
            HStack(spacing: 6) {
                ProgressView().controlSize(.mini)
                Text("Apple Intelligence vérifie…")
            }
            .badgeStyle(Color.purple)
        case .ai:
            Label("Choisi par Apple Intelligence", systemImage: "apple.intelligence")
                .badgeStyle(Color.purple)
        }
    }
}

private extension View {
    func badgeStyle(_ color: Color) -> some View {
        self.font(.system(size: 10.5, weight: .bold))
            .textCase(.uppercase)
            .foregroundStyle(color)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(Capsule().fill(color.opacity(0.14)))
            .fixedSize()
    }
}

private struct OnlineResultRow: View {
    @Environment(AppModel.self) private var model
    let result: OnlineResult
    @State private var hovering = false

    var body: some View {
        let guess = result.guess
        HStack(spacing: 12) {
            Thumbnail(url: result.thumbnail, size: 46)
            VStack(alignment: .leading, spacing: 2) {
                Text(result.title)
                    .font(.system(size: 13, weight: .semibold))
                    .lineLimit(1)
                SourceLine(result: result)
            }
            Spacer(minLength: 10)
            if model.libraryMatch(for: guess) != nil {
                Label("Déjà dans ta bibliothèque", systemImage: "checkmark.circle.fill")
                    .font(.system(size: 11, weight: .medium))
                    .foregroundStyle(.green)
                    .fixedSize()
            }
            DownloadControl(result: result, prominent: false)
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(Color.primary.opacity(hovering ? 0.06 : 0)))
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .frame(maxWidth: 820)
        .contextMenu { ResultMenu(result: result) }
    }
}

private struct ResultMenu: View {
    @Environment(AppModel.self) private var model
    let result: OnlineResult

    var body: some View {
        Button("Télécharger") { model.online.download(result) }
        Divider()
        Button("Ouvrir dans le navigateur") {
            if let u = URL(string: result.url) { NSWorkspace.shared.open(u) }
        }
        Button("Copier le lien") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(result.url, forType: .string)
        }
    }
}

/// Bouton ⬇︎ qui devient progression, puis « Lire ».
private struct DownloadControl: View {
    @Environment(AppModel.self) private var model
    let result: OnlineResult
    let prominent: Bool

    var body: some View {
        let state = model.online.state(for: result)
        Group {
            switch state {
            case .queued?:
                Label("En attente", systemImage: "clock")
                    .font(.system(size: 12, weight: .medium))
                    .foregroundStyle(.secondary)
            case .downloading(let p)?:
                ProgressRing(progress: p)
            case .finishing?:
                HStack(spacing: 6) {
                    ProgressView().controlSize(.small)
                    Text("Finition…").font(.system(size: 12)).foregroundStyle(.secondary)
                }
            case .done(let path)?:
                Button {
                    model.playDownloaded(path)
                } label: {
                    Label("Lire", systemImage: "play.fill")
                }
                .glassButton(prominent: prominent)
            case .failed?, nil:
                Button {
                    model.online.download(result)
                } label: {
                    if prominent {
                        Label(state == nil ? "Télécharger" : "Réessayer", systemImage: "arrow.down.circle.fill")
                            .padding(.horizontal, 4)
                    } else {
                        Image(systemName: state == nil ? "arrow.down.circle" : "arrow.clockwise")
                            .font(.system(size: 15))
                    }
                }
                .glassButton(prominent: prominent)
                .controlSize(prominent ? .large : .regular)
                .help("Télécharger dans le dossier musique")
            }
        }
        .animation(.smooth, value: state)
    }
}

private struct ProgressRing: View {
    let progress: Double

    var body: some View {
        ZStack {
            Circle().stroke(Color.primary.opacity(0.12), lineWidth: 3)
            Circle()
                .trim(from: 0, to: max(0.02, progress))
                .stroke(Color.accentColor, style: StrokeStyle(lineWidth: 3, lineCap: .round))
                .rotationEffect(.degrees(-90))
                .animation(.linear(duration: 0.2), value: progress)
            Text("\(Int(progress * 100))")
                .font(.system(size: 9, weight: .semibold))
                .monospacedDigit()
        }
        .frame(width: 28, height: 28)
        .help("Téléchargement : \(Int(progress * 100)) %")
    }
}

// MARK: - File de téléchargements

private struct DownloadsSection: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        let online = model.online
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Téléchargements").font(.system(size: 21, weight: .bold))
                Spacer()
                if online.downloads.contains(where: { !$0.state.isActive }) {
                    Button("Effacer les terminés") { online.clearFinished() }
                        .glassButton()
                        .controlSize(.small)
                }
            }
            VStack(spacing: 2) {
                ForEach(online.downloads) { item in
                    DownloadRow(item: item)
                }
            }
        }
        .frame(maxWidth: 820)
    }
}

private struct DownloadRow: View {
    @Environment(AppModel.self) private var model
    let item: DownloadItem

    var body: some View {
        HStack(spacing: 12) {
            Thumbnail(url: (item.fallback ?? item.result).thumbnail, size: 38, radius: 7)
            VStack(alignment: .leading, spacing: 3) {
                Text(item.meta?.title ?? item.guess.title)
                    .font(.system(size: 13, weight: .semibold))
                    .lineLimit(1)
                if let note = item.note {
                    Label(note, systemImage: "arrow.triangle.branch")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }
                switch item.state {
                case .queued:
                    Text("En attente…").font(.caption).foregroundStyle(.secondary)
                case .downloading(let p):
                    ProgressView(value: p).progressViewStyle(.linear).frame(maxWidth: 260)
                case .finishing:
                    Text("Tags, pochette et paroles…").font(.caption).foregroundStyle(.secondary)
                case .done(let path):
                    Text(path).font(.caption).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                case .failed(let message):
                    Text(message).font(.caption).foregroundStyle(.orange).lineLimit(2).textSelection(.enabled)
                }
            }
            Spacer(minLength: 10)
            switch item.state {
            case .queued, .downloading, .finishing:
                Button { model.online.cancel(item.id) } label: { Image(systemName: "xmark") }
                    .glassButton().buttonBorderShape(.circle)
                    .help("Annuler")
            case .done(let path):
                Button { model.playDownloaded(path) } label: { Image(systemName: "play.fill") }
                    .glassButton().buttonBorderShape(.circle)
                    .help("Lire")
                Button {
                    if let root = model.library.root {
                        NSWorkspace.shared.activateFileViewerSelecting([root.appendingPathComponent(path)])
                    }
                } label: { Image(systemName: "folder") }
                    .glassButton().buttonBorderShape(.circle)
                    .help("Afficher dans le Finder")
            case .failed:
                Button { model.online.retry(item.id) } label: { Image(systemName: "arrow.clockwise") }
                    .glassButton().buttonBorderShape(.circle)
                    .help("Réessayer")
                Button { model.online.remove(item.id) } label: { Image(systemName: "xmark") }
                    .glassButton().buttonBorderShape(.circle)
                    .help("Retirer de la liste")
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
    }
}

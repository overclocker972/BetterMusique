import AppKit
import SwiftUI

final class AppDelegate: NSObject, NSApplicationDelegate {
    // Par défaut la musique continue quand on ferme la fenêtre ; un clic sur l'icône du Dock la rouvre.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool {
        MainActor.assumeIsolated { !AppModel.shared.settings.data.keepPlayingWhenWindowClosed }
    }
}

struct BetterMusiqueApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var appDelegate
    private let model = AppModel.shared

    var body: some Scene {
        Window("BetterMusique", id: "main") {
            RootView()
                .environment(model)
                .environment(\.glassIntensity, model.settings.data.glassIntensity)
        }
        .defaultSize(width: 1280, height: 820)
        .windowToolbarStyle(.unified)
        .commands { AppCommands(model: model) }

        Settings {
            SettingsWindow()
                .environment(model)
        }
        .windowResizability(.contentSize)
    }
}

struct AppCommands: Commands {
    let model: AppModel

    var body: some Commands {
        CommandGroup(replacing: .newItem) {
            Button("Nouvelle playlist…") { model.requestNewPlaylist(with: []) }
                .keyboardShortcut("n")
        }
        CommandGroup(replacing: .undoRedo) {
            // Dans un champ de texte, ⌘Z annule la saisie (géré aussi par le moniteur clavier).
            Button("Annuler") {
                if AppModel.isEditingText { NSApp.sendAction(Selector(("undo:")), to: nil, from: nil) } else { model.undo() }
            }
            .keyboardShortcut("z")
            Button("Rétablir") { NSApp.sendAction(Selector(("redo:")), to: nil, from: nil) }
                .keyboardShortcut("z", modifiers: [.command, .shift])
        }
        CommandGroup(replacing: .printItem) {
            Button("Ajouter à une playlist…") { model.openPlaylistPicker() }
                .keyboardShortcut("p")
        }
        CommandGroup(after: .textEditing) {
            Button("Rechercher") { model.focusSearch() }
                .keyboardShortcut("f")
        }
        CommandMenu("Commandes") {
            Button(model.player.isPlaying ? "Pause" : "Lecture") { model.player.togglePlayPause() }
            Button("Morceau suivant") { model.player.next() }
                .keyboardShortcut(.rightArrow)
                .disabled(!model.player.canGoNext)
            Button("Morceau précédent") { model.player.previous() }
                .keyboardShortcut(.leftArrow)
            Divider()
            Button("Aléatoire : \(model.player.shuffle ? "activé" : "désactivé")") { model.player.setShuffle(!model.player.shuffle) }
            Button("Répéter") { model.player.cycleRepeat() }
            Divider()
            Button(model.showFullPlayer ? "Fermer le lecteur" : "Ouvrir le lecteur plein écran") { model.toggleFullPlayer() }
                .keyboardShortcut("l")
            Button("Aller à l'Accueil") { model.showFullPlayer = false; model.route = .home }
                .keyboardShortcut("1")
            Button("Aller à Général") { model.showFullPlayer = false; model.route = .general }
                .keyboardShortcut("2")
            Button("Aller à Toute la bibliothèque") { model.showFullPlayer = false; model.route = .library }
                .keyboardShortcut("3")
            Divider()
            EqualizerCommand(model: model)
            Button(model.settings.data.showLyrics ? "Masquer les paroles" : "Afficher les paroles") {
                model.settings.data.showLyrics.toggle()
            }
            Divider()
            Button("Restaurer une sauvegarde des playlists…") { model.showBackups = true }
        }
    }
}

/// ⌥⌘E : égaliseur rapide dans le lecteur plein écran, sinon l'onglet Audio des Réglages.
private struct EqualizerCommand: View {
    let model: AppModel

    var body: some View {
        Button("Égaliseur…") {
            if model.showFullPlayer {
                model.showQuickEqualizer.toggle()
            } else {
                model.openSettings(tab: .audio)
            }
        }
        .keyboardShortcut("e", modifiers: [.command, .option])
    }
}

import AppKit
import SwiftUI

extension AppModel {
    /// Applique les réglages tout de suite (aucun redémarrage).
    func applySettings(_ new: SettingsData, previous old: SettingsData?) {
        if old?.appearance != new.appearance {
            switch new.appearance {
            case .system: NSApp.appearance = nil
            case .light: NSApp.appearance = NSAppearance(named: .aqua)
            case .dark: NSApp.appearance = NSAppearance(named: .darkAqua)
            }
        }
        if old == nil || old?.eqEnabled != new.eqEnabled || old?.eqBands != new.eqBands || old?.eqPreamp != new.eqPreamp
            || old?.crossfadeSeconds != new.crossfadeSeconds || old?.crossfadeSkipsSameAlbum != new.crossfadeSkipsSameAlbum
            || old?.normalizeVolume != new.normalizeVolume {
            player.loudness = new.normalizeVolume ? loudness : nil
            player.applyAudio(new)
        }
        if let old, old.importDowntifyPlaylists != new.importDowntifyPlaylists, new.importDowntifyPlaylists, let root = library.root {
            downtify.scheduleScan(root: root, delay: 0) { [weak self] in self?.rescheduleSync() }
        }
        if !new.onlineSearchEnabled, route == .online { route = .home }
        if old?.screenSaverMode != new.screenSaverMode || old?.shareWithScreenSaver != new.shareWithScreenSaver {
            publishNowPlaying(force: true)
        }
        updateMetering()
    }

    /// Fond effectif du lecteur plein écran (clip absent → fond de secours).
    func effectiveBackdrop(hasClip: Bool) -> PlayerBackdrop {
        let wanted = settings.data.playerBackdrop
        if wanted == .clip && !hasClip { return settings.data.clipFallback }
        return wanted
    }

    /// La mesure du niveau sonore ne tourne que si la pochette animée est visible.
    func updateMetering() {
        let needed = showFullPlayer && isWindowVisible && settings.data.playerBackdrop == .artwork
            || showFullPlayer && isWindowVisible && settings.data.playerBackdrop == .clip && settings.data.clipFallback == .artwork
        player.setMetering(needed)
    }

    /// Envoie l'état « À l'écoute » à l'économiseur d'écran.
    /// `quitting` : l'app se ferme → l'économiseur passe à l'écran calme.
    func publishNowPlaying(force: Bool = false, quitting: Bool = false) {
        guard settings.data.shareWithScreenSaver else { saver.clear(); return }
        let p = player
        let track = p.current
        let lines = (lyrics?.lines ?? []).map { SharedLyricLine(time: $0.time, text: $0.text) }
        saver.publish(track: track, isPlaying: p.isPlaying && !quitting, position: p.currentTime, duration: p.duration,
                      mode: settings.data.screenSaverMode, lyrics: lines, synced: lyrics?.isSynced ?? false,
                      palette: palette, artwork: nowPlayingArtwork, artworkOwner: nowPlayingArtworkPath, force: force, synchronously: quitting)
    }
}

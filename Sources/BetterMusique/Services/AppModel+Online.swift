import Foundation

extension AppModel {
    /// Relie la page « Rechercher en ligne » à la bibliothèque (dossier, réglages, notifications).
    func setUpOnline() {
        online.rootProvider = { [weak self] in self?.library.root ?? self?.access.rootURL }
        online.settingsProvider = { [weak self] in self?.settings.data ?? SettingsData() }
        online.onDownloaded = { [weak self] item in
            guard let self, case .done(let path) = item.state else { return }
            // FSEvents le verra aussi ; on relance l'analyse une fois le fichier « stable » (≥ 2 s).
            self.library.scheduleReconcile(after: 2.2)
            let title = item.meta?.title ?? item.guess.title
            self.showToast("« \(title) » ajouté à ta bibliothèque", symbol: "arrow.down.circle.fill", actionLabel: "Lire") { [weak self] in
                self?.playDownloaded(path)
            }
        }
        online.onFailed = { [weak self] item in
            self?.showToast("Échec du téléchargement de « \(item.guess.title) »", symbol: "exclamationmark.triangle.fill",
                            actionLabel: nil, isError: true)
        }
    }

    /// Barre de recherche : « Rechercher « … » en ligne ».
    func searchOnline(_ text: String) {
        let q = text.trimmed
        guard !q.isEmpty else { return }
        showFullPlayer = false
        route = .online          // vide aussi le champ de recherche de la bibliothèque
        online.search(q)
    }

    /// Lit un morceau téléchargé (attend qu'il apparaisse dans la bibliothèque, 10 s au plus).
    func playDownloaded(_ path: String) {
        Task { [weak self] in
            for _ in 0..<40 {
                guard let self else { return }
                if let track = self.library.tracksByPath[path] {
                    self.play([track])
                    return
                }
                try? await Task.sleep(for: .milliseconds(250))
            }
            self?.showToast("Le morceau n'est pas encore dans la bibliothèque, réessayez dans un instant",
                            symbol: "hourglass", actionLabel: nil)
        }
    }

    /// Un résultat en ligne correspond-il à un morceau déjà présent ? (même titre, même artiste)
    func libraryMatch(for guess: TrackGuess) -> Track? {
        let candidates = library.tracksByTitle[guess.title.lowercased()] ?? []
        let artist = OnlineText.normalize(guess.artist)
        return candidates.first { t in
            let a = OnlineText.normalize(t.artist)
            return artist.isEmpty || a.isEmpty || a.contains(artist) || artist.contains(a)
        }
    }
}

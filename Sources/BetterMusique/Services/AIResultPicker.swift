import Foundation
import FoundationModels

/// Le petit modèle d'Apple Intelligence (sur le Mac, hors ligne, gratuit) départage les résultats
/// quand le classement automatique hésite. Il ne fait que choisir un numéro : les tags du fichier
/// viennent toujours des données du site, jamais d'une invention du modèle.
enum AIResultPicker {
    static var isAvailable: Bool {
        if case .available = SystemLanguageModel.default.availability { return true }
        return false
    }

    /// Pourquoi le modèle n'est pas utilisable (nil s'il l'est).
    static var unavailableReason: String? {
        switch SystemLanguageModel.default.availability {
        case .available:
            return nil
        case .unavailable(let reason):
            switch reason {
            case .deviceNotEligible: return "Ce Mac n'est pas compatible avec Apple Intelligence."
            case .appleIntelligenceNotEnabled: return "Apple Intelligence est désactivé (Réglages Système ▸ Apple Intelligence et Siri)."
            case .modelNotReady: return "Le modèle d'Apple est en cours de téléchargement, réessayez plus tard."
            @unknown default: return "Apple Intelligence n'est pas disponible."
            }
        }
    }

    static let instructions = """
    Tu aides une application de musique à choisir le bon résultat de recherche.
    Choisis la version originale (studio) du morceau qui correspond le mieux à la recherche de l'utilisateur.
    Évite les lives, remix, reprises, versions accélérées ou ralenties, karaokés, documentaires, films, \
    interviews et vidéos très longues, sauf si la recherche les demande.
    Préfère le compte officiel de l'artiste (ou une chaîne « - Topic ») à un ré-upload par quelqu'un d'autre : \
    si le nom affiché après « par » n'est pas l'artiste de la chanson, c'est probablement un ré-upload.
    À pertinence égale, préfère YouTube à SoundCloud.
    Réponds uniquement par le numéro du résultat choisi, sans aucun autre texte.
    """

    /// Charge le modèle en mémoire à l'ouverture de la page (la première réponse est plus rapide).
    static func prewarm() {
        guard isAvailable else { return }
        LanguageModelSession(instructions: instructions).prewarm()
    }

    static func prompt(query: String, candidates: [OnlineResult]) -> String {
        var lines = ["Recherche : « \(query) »", "", "Résultats :"]
        for (i, r) in candidates.enumerated() {
            var parts = ["\(i + 1). « \(r.title) »", "par \(r.uploader.isEmpty ? "inconnu" : r.uploader)", r.source.label]
            if let d = r.duration { parts.append(Format.time(d)) }
            if let v = r.viewCount { parts.append("\(Self.compact(v)) vues") }
            lines.append(parts.joined(separator: " — "))
        }
        lines.append("")
        lines.append("Quel numéro est le bon morceau ?")
        return lines.joined(separator: "\n")
    }

    /// « 2 », « 2. », « Résultat 2 » → index 1. Nil si la réponse ne désigne aucun résultat.
    static func parseAnswer(_ answer: String, count: Int) -> Int? {
        guard let r = answer.range(of: #"\d+"#, options: .regularExpression), let n = Int(answer[r]) else { return nil }
        return n >= 1 && n <= count ? n - 1 : nil
    }

    /// Index du résultat choisi dans `candidates`, ou nil (modèle indisponible, trop lent, réponse illisible).
    static func pick(query: String, candidates: [OnlineResult], timeout: Duration = .seconds(20)) async -> Int? {
        guard isAvailable, candidates.count >= 2 else { return nil }
        let text = prompt(query: query, candidates: candidates)
        let count = candidates.count
        return await withTaskGroup(of: Int??.self) { group in
            group.addTask {
                do {
                    let session = LanguageModelSession(instructions: instructions)
                    let reply = try await session.respond(to: text, options: GenerationOptions(temperature: 0))
                    return .some(parseAnswer(reply.content, count: count))
                } catch {
                    return .some(nil)   // garde-fous, contexte trop long… → classement automatique
                }
            }
            group.addTask {
                try? await Task.sleep(for: timeout)
                return .none
            }
            let first = await group.next() ?? nil
            group.cancelAll()
            return first ?? nil
        }
    }

    private static func compact(_ n: Int) -> String {
        switch n {
        case 1_000_000...: String(format: "%.1f M", Double(n) / 1_000_000).replacingOccurrences(of: ".0 ", with: " ")
        case 1_000...: "\(n / 1_000) k"
        default: "\(n)"
        }
    }
}

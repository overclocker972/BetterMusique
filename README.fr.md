<p align="right"><a href="README.md">English</a> · <b>Français</b></p>

<p align="center">
  <img src="docs/icon.png" width="128" height="128" alt="Icône de BetterMusique">
</p>

<h1 align="center">BetterMusique</h1>

<p align="center"><b>Le lecteur de musique Mac qui lit ton dossier en direct.</b></p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest"><img src="https://img.shields.io/github/v/release/overclocker972/BetterMusique?label=version&color=8a4fff" alt="Version"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-green" alt="Licence MIT"></a>
  <img src="https://img.shields.io/badge/macOS-26%2B-black?logo=apple" alt="macOS 26+">
  <img src="https://img.shields.io/badge/Apple%20Silicon%20%2B%20Intel-universel-blue" alt="Universel">
</p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Télécharger%20pour%20Mac-.dmg-ff2d55?style=for-the-badge" alt="Télécharger BetterMusique" height="44">
  </a>
</p>

<p align="center">
  <img src="docs/screenshots/home.png" alt="Écran d'accueil de BetterMusique" width="820">
</p>

**BetterMusique** est un lecteur de musique natif pour macOS, au design Liquid Glass inspiré d'Apple Music, qui lit directement un dossier de musique sur ton Mac. Contrairement à Apple Music, il détecte en temps réel chaque nouveau fichier ajouté au dossier, sans import manuel. Il est pensé pour fonctionner main dans la main avec [Downtify](#-utiliser-bettermusique-avec-downtify).

---

## 📖 Sommaire

- [Comment ça marche](#-comment-ça-marche)
- [Pourquoi BetterMusique ?](#-pourquoi-bettermusique-)
- [Mises à jour fréquentes](#-mises-à-jour-fréquentes)
- [Installation](#-installation)
- [Utiliser BetterMusique avec Downtify](#-utiliser-bettermusique-avec-downtify)
- [Compiler depuis les sources](#️-compiler-depuis-les-sources)
- [Contribuer et signaler un bug](#-contribuer-et-signaler-un-bug)
- [Licence](#-licence)

---

## 🎧 Comment ça marche

1. **Tu choisis ton dossier musique** au premier lancement (par exemple `Documents ▸ Musique`).
2. BetterMusique **scanne tout le dossier** — même les fichiers en vrac dans des sous-dossiers — et lit titres, artistes, albums, pochettes et paroles **directement depuis les fichiers**.
3. Il **surveille le dossier en permanence** : chaque nouvelle musique apparaît automatiquement, en quelques secondes.
4. Les nouveaux morceaux arrivent dans **Général**, ta boîte de réception. Dès que tu ranges un morceau dans une playlist, il quitte Général.
5. Tes **playlists sont sauvegardées automatiquement** et retrouvées à chaque lancement.
6. Clique sur la **bulle du mini-lecteur** pour ouvrir le **lecteur plein écran** : dégradé animé aux couleurs de la pochette et **paroles synchronisées** qui défilent avec la musique.

<p align="center">
  <img src="docs/screenshots/general.png" alt="Général, la boîte de réception des nouveaux morceaux" width="410">
  <img src="docs/screenshots/playlist.png" alt="Une playlist" width="410">
</p>

<p align="center">
  <img src="docs/screenshots/player.png" alt="Lecteur plein écran avec paroles synchronisées" width="820">
</p>

<sub>Captures réalisées avec une bibliothèque de démonstration : artistes fictifs, pochettes générées et paroles originales.</sub>

## ✨ Pourquoi BetterMusique ?

- ⚡ Mise à jour **en temps réel** du dossier (Apple Music ne le fait pas)
- 📥 **Général** : une boîte de réception pour trier facilement les nouveaux morceaux
- 🏠 **Accueil** avec tes playlists en grandes cartes, comme Spotify ou Deezer
- 🎤 **Paroles synchronisées** qui défilent (fichiers `.lrc` ou paroles intégrées)
- 🎨 Lecteur plein écran avec **dégradé animé** aux couleurs de l'album
- 🫧 Design **Liquid Glass** natif macOS 26
- 🔒 **100 % local** : aucun compte, aucune pub, aucune donnée envoyée sur Internet — tes fichiers ne sont jamais modifiés ni déplacés
- 🎵 Formats : **MP3, M4A, FLAC, OGG, Opus** (et aussi AAC, ALAC, WAV, AIFF)
- ⌨️ Touches multimédia du clavier, Centre de contrôle, raccourcis (Espace, ⌘→ / ⌘←, ⌘P, ⌘N, ⌘L…)
- 🆓 **Gratuit et open source** (MIT)

## 🔄 Mises à jour fréquentes

BetterMusique est **activement développé et mis à jour régulièrement**, avec de nouvelles fonctionnalités et des corrections.

- 🔔 **Être prévenu des nouvelles versions** : en haut de cette page, clique sur **Watch → Custom → Releases → Apply**.
- 📝 Le détail de chaque version : [`CHANGELOG.md`](CHANGELOG.md).
- 💬 Tes idées et retours sont les bienvenus dans les [Issues](https://github.com/overclocker972/BetterMusique/issues) !

## 📦 Installation

**Prérequis :** macOS 26 (Tahoe) ou plus récent — Mac Apple Silicon ou Intel.

1. Télécharge **`BetterMusique-x.y.z.dmg`** depuis la [dernière release](https://github.com/overclocker972/BetterMusique/releases/latest).
2. Ouvre le `.dmg` et **glisse BetterMusique dans le dossier Applications**.
3. Éjecte le `.dmg`, puis ouvre BetterMusique depuis Applications.

### Premier lancement : l'avertissement « développeur non identifié »

La première fois, macOS dira sûrement que BetterMusique **ne peut pas être ouvert car Apple ne peut pas le vérifier**. C'est normal : l'app **n'est pas notarisée par Apple** (cela demande un compte développeur Apple payant). Le code est public et chacun peut le vérifier ici.

Pour l'ouvrir quand même (une seule fois) :

1. Essaie d'ouvrir BetterMusique, puis clique sur **Terminé** (ou **OK**) dans l'avertissement.
2. Ouvre **Réglages Système → Confidentialité et sécurité**.
3. Descends : à côté du message concernant BetterMusique, clique sur **Ouvrir quand même**, puis confirme avec ton mot de passe ou Touch ID.

Ensuite, BetterMusique s'ouvre normalement, comme n'importe quelle app.

> 💡 Si tu veux, tu peux vérifier le téléchargement : l'empreinte SHA-256 est indiquée dans chaque release. Dans le Terminal : `shasum -a 256 ~/Downloads/BetterMusique-*.dmg`

## 🔗 Utiliser BetterMusique avec Downtify

**[Downtify](https://github.com/henriquesebastiao/downtify)** est un téléchargeur de musique auto-hébergé, gratuit et open source. On colle un lien Spotify, YouTube Music, Deezer ou SoundCloud, et il récupère les morceaux bien tagués (pochette, artistes, album, paroles). Documentation : <https://downtify.henriquesebastiao.com/>

> ℹ️ BetterMusique **n'est pas affilié** au projet Downtify.

Le principe est simple : Downtify télécharge dans un dossier, BetterMusique surveille ce même dossier.

```
Lien Spotify / YouTube  →  Downtify  →  ~/Documents/Musique  →  BetterMusique
```

### Étape 1 — Installer Docker Desktop

Télécharge [Docker Desktop](https://www.docker.com/products/docker-desktop/) et choisis la version **Apple Silicon** ou **Intel** selon ton Mac ( → À propos de ce Mac). Installe-le et ouvre-le une fois.

### Étape 2 — Lancer Downtify

Ouvre le **Terminal** et colle cette commande. Elle fait pointer Downtify vers le même dossier que BetterMusique :

```bash
docker run -d -p 8000:8000 --name downtify \
  -v ~/Documents/Musique:/downloads \
  -v downtify_data:/data \
  --restart unless-stopped \
  ghcr.io/henriquesebastiao/downtify
```

> 💡 Si le port 8000 est déjà utilisé, remplace `-p 8000:8000` par `-p 8001:8000` et ouvre `localhost:8001` à la place.

### Étape 3 — Se connecter

Ouvre <http://localhost:8000> et connecte-toi avec `admin` / `downtify`. Puis **change le mot de passe** dans **Settings → General**.

### Étape 4 — Réglages conseillés dans Downtify

- Format : **MP3 ou M4A** (compatibilité maximale).
- Laisse **« Organize by artist/album »** activé.
- Garde les **paroles** activées (fichiers `.lrc`) pour avoir les paroles synchronisées dans BetterMusique.

### Étape 5 — Télécharger

Colle un lien de **titre, d'album ou de playlist**. Si un morceau est introuvable, colle toi-même un lien YouTube/SoundCloud dans le champ prévu et clique sur **« Use this link »**, ou active SoundCloud dans **Settings → Audio sources**.

### Étape 6 — Dans BetterMusique

- Au premier lancement, choisis **`~/Documents/Musique`** (Documents ▸ Musique).
- Les morceaux apparaissent **automatiquement dans Général** dès qu'ils sont téléchargés.
- Les playlists Downtify (fichiers `.m3u`) sont **importées automatiquement** comme playlists BetterMusique (les `.m3u` ne sont jamais modifiés).

> ⚖️ Chacun est responsable de respecter le droit d'auteur et les lois de son pays sur le téléchargement de contenus.

## 🛠️ Compiler depuis les sources

Prérequis : macOS 26+, et **Xcode 26** ou les **Command Line Tools** avec le SDK macOS 26 (`xcode-select --install`).

```bash
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique

./scripts/test.sh        # tests unitaires (données dans un dossier temporaire)
./scripts/make-dmg.sh    # app universelle (arm64 + x86_64) + build/BetterMusique-<version>.dmg
open build/BetterMusique.app
```

Autres scripts :

| Script | Rôle |
|---|---|
| `scripts/build.sh` | tests → compilation Release → **installation dans /Applications** (`--no-install` pour compiler seulement, `--no-tests` pour sauter les tests) |
| `scripts/dev-build.sh` | `swift build` rapide (debug ou release) |
| `scripts/make-dmg.sh [version]` | app universelle, signature ad hoc, `.dmg` « glisser dans Applications » et son SHA-256 |
| `scripts/make-demo-library.swift <dossier>` | génère une bibliothèque de démo libre de droits (morceaux fictifs, pochettes, paroles, playlists) |

**Essayer sans toucher à tes propres données :** deux variables d'environnement isolent complètement l'app.

```bash
swift scripts/make-demo-library.swift /tmp/bm-demo
BM_MUSIC_DIR=/tmp/bm-demo BM_SUPPORT_DIR=$(mktemp -d) build/BetterMusique.app/Contents/MacOS/BetterMusique
```

- `BM_MUSIC_DIR` — dossier musique à utiliser (jamais mémorisé).
- `BM_SUPPORT_DIR` — emplacement des playlists, du cache et des sauvegardes (normalement `~/Library/Application Support/BetterMusique/`).

**Organisation du code :** `Sources/BetterMusique/Models` (morceaux, albums, playlists) · `Services` (scanner + FSEvents, cache, pochettes, paroles LRC, playlists + sauvegardes, import Downtify, lecteur) · `Views` (interface SwiftUI) · `Tests/BetterMusiqueTests` (tests unitaires). `project.yml` permet de générer un projet Xcode avec [XcodeGen](https://github.com/yonaskolb/XcodeGen).

## 🤝 Contribuer et signaler un bug

Les contributions sont les bienvenues !

- 🐞 Un bug ? [Ouvre une issue](https://github.com/overclocker972/BetterMusique/issues/new/choose) avec le modèle **Bug report**.
- 💡 Une idée ? Utilise le modèle **Idée**.
- 🔧 Envie de coder ? Fais un fork, crée une branche, lance `./scripts/test.sh`, puis ouvre une Pull Request.

## 📄 Licence

BetterMusique est distribué sous [licence MIT](LICENSE) — libre d'utiliser, de modifier et de partager.

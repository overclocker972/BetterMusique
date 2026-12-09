<p align="right"><a href="README.md">English</a> · <b>Français</b></p>

<p align="center">
  <img src="docs/icon.png" width="128" height="128" alt="Icône de BetterMusique">
</p>

<h1 align="center">BetterMusique</h1>

<p align="center"><b>Le lecteur de musique qui lit ton dossier en direct — sur Mac et Windows.</b></p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest"><img src="https://img.shields.io/github/v/release/overclocker972/BetterMusique?label=version&color=8a4fff" alt="Version"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/licence-MIT-green" alt="Licence MIT"></a>
  <img src="https://img.shields.io/badge/macOS-26%2B-black?logo=apple" alt="macOS 26+">
  <img src="https://img.shields.io/badge/Apple%20Silicon%20%2B%20Intel-universel-blue" alt="Universel">
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078d4?logo=windows" alt="Windows 10 | 11">
</p>

<p align="center">
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Télécharger%20pour%20Mac-.dmg-ff2d55?style=for-the-badge" alt="Télécharger BetterMusique pour Mac" height="44">
  </a>
  <a href="https://github.com/overclocker972/BetterMusique/releases/latest">
    <img src="https://img.shields.io/badge/⬇%20Télécharger%20pour%20Windows-Setup.exe-0078d4?style=for-the-badge" alt="Télécharger BetterMusique pour Windows" height="44">
  </a>
</p>

<p align="center">
  <img src="docs/screenshots/home.png" alt="Écran d'accueil de BetterMusique" width="820">
</p>

**BetterMusique** est un lecteur de musique natif pour macOS, au design Liquid Glass inspiré d'Apple Music, qui lit directement un dossier de musique sur ton Mac. Contrairement à Apple Music, il détecte en temps réel chaque nouveau fichier ajouté au dossier, sans import manuel. Il est pensé pour fonctionner main dans la main avec [Downtify](#-utiliser-bettermusique-avec-downtify).

**Nouveau dans la 1.4 (Windows) : la musique en fond d'écran animé**, et des fondus enchaînés, paroles et animations corrigés ([détails](#-nouveautés-de-la-14-windows--fond-décran-animé-et-lecture-corrigée)). BetterMusique existe pour Mac et pour Windows 10 et 11 depuis la 1.3 ([détails](#-nouveautés-de-la-13--bettermusique-pour-windows)).

---

## 📖 Sommaire

- [Comment ça marche](#-comment-ça-marche)
- [Nouveautés de la 1.4 (Windows) : fond d'écran animé et lecture corrigée](#-nouveautés-de-la-14-windows--fond-décran-animé-et-lecture-corrigée)
- [Nouveautés de la 1.3 : BetterMusique pour Windows](#-nouveautés-de-la-13--bettermusique-pour-windows)
- [Nouveautés de la 1.2 : rechercher en ligne](#-nouveautés-de-la-12--rechercher-en-ligne)
- [Nouveautés de la 1.1](#-nouveautés-de-la-11)
- [Pourquoi BetterMusique ?](#-pourquoi-bettermusique-)
- [Mises à jour fréquentes](#-mises-à-jour-fréquentes)
- [Installation](#-installation)
- [Utiliser BetterMusique avec Downtify](#-utiliser-bettermusique-avec-downtify)
- [Écran verrouillé et économiseur d'écran](#-écran-verrouillé-et-économiseur-décran)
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
6. Clique sur la **bulle du mini-lecteur** pour ouvrir le **lecteur plein écran** : **paroles synchronisées** qui défilent avec la musique, sur le fond de ton choix (dégradé animé, tourne-disque, clip vidéo ou pochette animée).
7. Tout se règle dans **BetterMusique ▸ Réglages… (⌘,)** : égaliseur, intensité du Liquid Glass, fond du lecteur, économiseur d'écran…

<p align="center">
  <img src="docs/screenshots/general.png" alt="Général, la boîte de réception des nouveaux morceaux" width="410">
  <img src="docs/screenshots/playlist.png" alt="Une playlist" width="410">
</p>

<p align="center">
  <img src="docs/screenshots/player.png" alt="Lecteur plein écran avec paroles synchronisées" width="820">
</p>

<sub>Captures réalisées avec une bibliothèque de démonstration : artistes fictifs, pochettes générées et paroles originales.</sub>

## 🆕 Nouveautés de la 1.4 (Windows) : fond d'écran animé et lecture corrigée

- 🖼️ **Fond d'écran animé** (facultatif, désactivé par défaut) : dans **Réglages ▸ Apparence**, active « Mettre la musique en fond d'écran ». Tant que BetterMusique est ouvert (même réduit dans la zone de notification), le morceau en cours devient le fond du bureau, derrière les icônes : **pochette animée**, **dégradé animé** ou **tourne-disque**, avec le titre et l'artiste. Il change en fondu à chaque morceau, se fige en pause ou quand une fenêtre occupe tout l'écran, et ton fond d'écran Windows revient tel quel en quittant l'app (il n'est jamais modifié).
- 🔊 **Fondus enchaînés refaits** : BetterMusique mixe maintenant le son lui-même (fondus réguliers, enchaînements vraiment sans blanc, plus de sauts de volume ni de clics).
- 🎤 **Paroles bien synchronisées**, qui défilent en douceur.
- ✨ **Animations corrigées** : ouverture et fermeture du lecteur plein écran en fondu, fonds qui ne sautent plus, pochette animée fluide.

## 🆕 Nouveautés de la 1.3 : BetterMusique pour Windows

La même app, maintenant sur **Windows 10 (version 1809 ou plus récente) et Windows 11**, 64 bits. Mêmes pages, même lecteur, mêmes réglages, mêmes fichiers : un fichier de playlists créé sur Mac peut être copié sur un PC, et inversement.

- 🏠 Accueil, **Général**, bibliothèque (morceaux / albums / artistes), pages d'album et d'artiste, playlists, recherche, **Rechercher en ligne** — avec les mêmes textes et le même fonctionnement.
- 🎤 Lecteur plein écran avec **paroles synchronisées** et les **4 fonds** (dégradé animé, tourne-disque, clip vidéo, pochette animée), **égaliseur** 10 bandes, fondu enchaîné, normalisation du volume, enchaînement sans blanc.
- 🫧 L'effet **verre** utilise le Mica de Windows 11, avec le même curseur « Transparent → Opaque ».
- ⌨️ Les mêmes raccourcis, avec **Ctrl** à la place de ⌘ (Espace, Ctrl+→ / Ctrl+←, Ctrl+P, Ctrl+N, Ctrl+F, Ctrl+L, Ctrl+Alt+E…), plus les **touches multimédias** du clavier.
- 🔒 **Contrôles multimédias de Windows** : titre, artiste et pochette dans le panneau du volume et sur l'**écran de verrouillage**.
- 🌙 **Économiseur d'écran BetterMusique** pour Windows (tourne-disque, paroles synchronisées ou animation ; horloge et dernière pochette quand rien ne joue).
- 🔔 Fermer la fenêtre laisse la musique continuer, avec une icône dans la **zone de notification** (comme le Dock sur Mac) — désactivable.
- ✋ Pas sous Windows : Apple Intelligence (« Rechercher en ligne » classe les résultats tout seul).

La version Windows est écrite en C# (.NET 10, [Avalonia](https://avaloniaui.net)) et lit l'audio avec [LibVLC](https://www.videolan.org/vlc/libvlc.html), inclus dans l'installateur : rien d'autre à installer.

## 🆕 Nouveautés de la 1.2 : rechercher en ligne

Un morceau que tu n'as pas encore ? Ouvre **Rechercher en ligne** dans la barre latérale (ou clique **Chercher en ligne** sous les résultats de recherche de la bibliothèque) et tape son titre.

- 🌐 BetterMusique cherche sur **YouTube**, avec **SoundCloud** en secours, en arrière-plan avec [yt-dlp](https://github.com/yt-dlp/yt-dlp).
- 🧠 Les résultats sont **classés automatiquement** (durée, mots « live / remix / accéléré / documentaire… », chaîne officielle ou « - Topic », popularité). Quand il hésite, **Apple Intelligence** (le modèle sur le Mac, hors ligne) choisit le bon — il ne fait que choisir, les tags viennent toujours du site.
- ⬇️ Un clic télécharge le morceau **dans ton dossier musique**, rangé comme Downtify : `Artiste/Album/Artiste - Titre.m4a` avec tags, pochette intégrée, `cover.jpg` et **paroles synchronisées** (`.lrc` de [LRCLIB](https://lrclib.net)). Il arrive dans Général comme n'importe quel nouveau morceau.
- 🔁 Si une source refuse (SoundCloud protégé par DRM, vidéo supprimée…), le même morceau est cherché automatiquement sur l'autre site.
- ⚙️ **Réglages ▸ Bibliothèque ▸ Recherche en ligne** : Apple Intelligence, téléchargement direct du meilleur résultat, paroles, **M4A** (sans réencodage) ou **MP3**, et vérification des outils.

**Prérequis :** installe les outils une fois avec [Homebrew](https://brew.sh) : `brew install yt-dlp ffmpeg` (Node.js, s'il est installé, sert de moteur JavaScript à yt-dlp). Apple Intelligence est facultatif.

> ⚖️ Usage personnel uniquement : respecte les droits des artistes et les lois de ton pays.

## 🆕 Nouveautés de la 1.1

- ⚙️ **Fenêtre Réglages (⌘,)** en Liquid Glass, 7 onglets : Général, Apparence, Audio, Lecteur, Bibliothèque, Écran verrouillé, À propos. Chaque réglage s'applique immédiatement.
- 🫧 **Intensité du Liquid Glass** : un curseur de « Transparent » à « Opaque » pour tout le verre de l'app, avec aperçu en direct.
- 🎚️ **Égaliseur 10 bandes** (32 Hz → 16 kHz, ±12 dB) + préampli, **16 préréglages** (Bass Boost, Voix, Rock, Hip-Hop/Rap, Électro, Hardtek/Techno, Nuit, Casque…) et tes **propres préréglages**. Accès rapide depuis le lecteur (⌥⌘E). Changement sans coupure ni craquement.
- 🔀 **Fondu enchaîné** (0 à 12 s, sauf entre deux morceaux d'un même album si tu veux) et **normalisation du volume** — l'enchaînement sans blanc est conservé.
- 🖼️ **4 fonds pour le lecteur plein écran** : dégradé animé, **tourne-disque** (vinyle qui tourne avec la pochette en étiquette, bras qui se pose et se lève), **clip vidéo** Downtify (muet, calé sur la musique) et **pochette animée** (lent zoom « Ken Burns » qui respire au rythme de la musique). Paroles masquables, taille réglable.
- 🌙 **Économiseur d'écran « BetterMusique »** : tourne-disque, paroles synchronisées ou animation, mis à jour en direct ; une horloge et la dernière pochette quand rien ne joue.

<p align="center">
  <img src="docs/screenshots/player-turntable.png" alt="Lecteur plein écran : tourne-disque" width="410">
  <img src="docs/screenshots/player-clip.png" alt="Lecteur plein écran : clip vidéo en fond" width="410">
</p>
<p align="center">
  <img src="docs/screenshots/settings-equalizer.png" alt="Réglages ▸ Audio : égaliseur 10 bandes" width="410">
  <img src="docs/screenshots/settings-glass.png" alt="Réglages ▸ Apparence : intensité du Liquid Glass" width="410">
</p>
<p align="center">
  <img src="docs/screenshots/player-artwork.png" alt="Lecteur plein écran : pochette animée" width="410">
  <img src="docs/screenshots/screensaver.png" alt="Économiseur d'écran BetterMusique" width="410">
</p>

## ✨ Pourquoi BetterMusique ?

- ⚡ Mise à jour **en temps réel** du dossier (Apple Music ne le fait pas)
- 🌐 **Recherche en ligne** : un morceau téléchargé directement dans ton dossier, tagué, avec pochette et paroles
- 📥 **Général** : une boîte de réception pour trier facilement les nouveaux morceaux
- 🏠 **Accueil** avec tes playlists en grandes cartes, comme Spotify ou Deezer
- 🎤 **Paroles synchronisées** qui défilent (fichiers `.lrc` ou paroles intégrées)
- 🎨 Lecteur plein écran avec **4 fonds** : dégradé animé, tourne-disque, clip vidéo, pochette animée
- 🎚️ **Égaliseur 10 bandes** avec préréglages, **fondu enchaîné**, **normalisation du volume**
- 🌙 **Économiseur d'écran** qui montre le morceau en cours quand le Mac est inactif ou verrouillé
- 🫧 Design **Liquid Glass** natif macOS 26, avec un curseur d'intensité du verre
- 🔒 **Local avant tout** : aucun compte, aucune pub, aucun pistage — Internet ne sert que quand tu cherches en ligne ; tes fichiers ne sont jamais modifiés ni déplacés
- 🎵 Formats : **MP3, M4A, FLAC, OGG, Opus** (et aussi AAC, ALAC, WAV, AIFF)
- ⌨️ Touches multimédia du clavier, Centre de contrôle et écran verrouillé (pochette haute qualité), raccourcis (Espace, ⌘→ / ⌘←, ⌘P, ⌘N, ⌘L, ⌘F, ⌥⌘E…)
- 🆓 **Gratuit et open source** (MIT)

## 🔄 Mises à jour fréquentes

BetterMusique est **activement développé et mis à jour régulièrement**, avec de nouvelles fonctionnalités et des corrections.

- 🔔 **Être prévenu des nouvelles versions** : en haut de cette page, clique sur **Watch → Custom → Releases → Apply**.
- 📝 Le détail de chaque version : [`CHANGELOG.md`](CHANGELOG.md).
- 💬 Tes idées et retours sont les bienvenus dans les [Issues](https://github.com/overclocker972/BetterMusique/issues) !

## 📦 Installation

### 🍎 Mac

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

### 🪟 Windows

**Prérequis :** Windows 10 (version 1809 ou plus récente) ou Windows 11, 64 bits. Pas besoin de droits administrateur.

1. Télécharge **`BetterMusique-x.y.z-Setup.exe`** depuis la [dernière release](https://github.com/overclocker972/BetterMusique/releases/latest).
2. Ouvre-le et suis les étapes (BetterMusique s'installe pour ton compte seulement, dans `AppData\Local\Programs`).
3. Ouvre BetterMusique depuis le menu Démarrer.

Tu préfères ne rien installer ? Télécharge **`BetterMusique-x.y.z-windows-x64.zip`**, dézippe-le où tu veux et ouvre `BetterMusique.exe` (version portable).

**Premier lancement : « Windows a protégé votre ordinateur ».** L'app n'est pas signée avec un certificat payant, donc SmartScreen peut afficher ce message. Clique sur **Informations complémentaires**, puis **Exécuter quand même** (une seule fois). Le code est public et chacun peut le vérifier ici.

> 💡 Pour vérifier le téléchargement, dans PowerShell : `Get-FileHash ~\Downloads\BetterMusique-*-Setup.exe` puis compare avec le fichier `.sha256` de la release.

Tes playlists et réglages sont gardés dans `%APPDATA%\BetterMusique` (la désinstallation ne les supprime jamais).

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
- 🎬 **Clips vidéo** (facultatif) : dans **Settings → Downloads & files → Music videos**, active le téléchargement des clips au format **MP4**. Downtify enregistre le clip à côté du morceau sous le nom `<nom du morceau>-video.mp4`.

### Étape 5 — Télécharger

Colle un lien de **titre, d'album ou de playlist**. Si un morceau est introuvable, colle toi-même un lien YouTube/SoundCloud dans le champ prévu et clique sur **« Use this link »**, ou active SoundCloud dans **Settings → Audio sources**.

### Étape 6 — Dans BetterMusique

- Au premier lancement, choisis **`~/Documents/Musique`** (Documents ▸ Musique).
- Les morceaux apparaissent **automatiquement dans Général** dès qu'ils sont téléchargés.
- Les playlists Downtify (fichiers `.m3u`) sont **importées automatiquement** comme playlists BetterMusique (les `.m3u` ne sont jamais modifiés).
- Les **clips** (`…-video.mp4`, ou `.mov` / `.m4v`) ne sont jamais ajoutés comme morceaux : choisis le fond **Clip vidéo** dans **Réglages ▸ Lecteur** pour les voir en grand derrière les paroles, sans le son, synchronisés avec la musique. S'il n'y a pas de clip, BetterMusique utilise le fond de secours de ton choix.

## 🌙 Écran verrouillé et économiseur d'écran

Une app ne peut pas dessiner sur l'écran de verrouillage de macOS (ni de Windows) lui-même. BetterMusique fait donc deux choses :

- Il envoie à macOS les **infos « À l'écoute » complètes** (titre, artiste, album, pochette haute qualité, progression) : le lecteur de l'écran verrouillé et du Centre de contrôle les affiche automatiquement.
- Il fournit un **économiseur d'écran « BetterMusique »** qui montre la musique en grand (tourne-disque, paroles synchronisées ou animation) quand le Mac est inactif ou verrouillé.

Pour l'utiliser :

1. **Réglages ▸ Écran verrouillé** : choisis le mode, puis clique **Installer l'économiseur d'écran**.
2. **Réglages Système ▸ Économiseur d'écran** : choisis **BetterMusique** (dans « Autre »).
3. **Réglages Système ▸ Écran de verrouillage** : « Démarrer l'économiseur d'écran lorsque l'ordinateur est inactif » + « Exiger un mot de passe après le démarrage de l'économiseur d'écran ».

**Sous Windows :** les contrôles multimédias de Windows (panneau du volume, écran de verrouillage) affichent le morceau en cours automatiquement. Pour l'économiseur, ouvre **Réglages ▸ Écran verrouillé** et clique **Choisir l'économiseur d'écran**, puis règle le délai dans les paramètres de l'écran de veille de Windows (bouton juste à côté) et coche « À la reprise, afficher l'écran de connexion ».

<p align="center">
  <img src="docs/screenshots/screensaver-lyrics.png" alt="Économiseur d'écran : paroles synchronisées" width="820">
</p>

> ⚖️ Chacun est responsable de respecter le droit d'auteur et les lois de son pays sur le téléchargement de contenus.

## 🛠️ Compiler depuis les sources

### Mac

Prérequis : macOS 26+, et **Xcode 26** ou les **Command Line Tools** avec le SDK macOS 26 (`xcode-select --install`).

```bash
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique

./scripts/test.sh        # tests unitaires (données dans un dossier temporaire, sans réseau)
./scripts/make-dmg.sh    # app universelle (arm64 + x86_64) + build/BetterMusique-<version>.dmg
open build/BetterMusique.app
```

Autres scripts :

| Script | Rôle |
|---|---|
| `scripts/build.sh` | tests → compilation Release → **installation dans /Applications** (`--no-install` pour compiler seulement, `--no-tests` pour sauter les tests) |
| `scripts/dev-build.sh` | `swift build` rapide (debug ou release) |
| `scripts/make-dmg.sh [version]` | app universelle, signature ad hoc, `.dmg` « glisser dans Applications » et son SHA-256 |
| `scripts/make-demo-library.swift <dossier>` | génère une bibliothèque de démo libre de droits (morceaux fictifs, pochettes, paroles, playlists, deux clips vidéo) |
| `scripts/build_saver.sh <dossier> [universal]` | compile l'économiseur d'écran `BetterMusique.saver` (inclus automatiquement dans l'app) |

**Essayer sans toucher à tes propres données :** deux variables d'environnement isolent complètement l'app.

```bash
swift scripts/make-demo-library.swift /tmp/bm-demo
BM_MUSIC_DIR=/tmp/bm-demo BM_SUPPORT_DIR=$(mktemp -d) build/BetterMusique.app/Contents/MacOS/BetterMusique
```

- `BM_MUSIC_DIR` — dossier musique à utiliser (jamais mémorisé).
- `BM_SUPPORT_DIR` — emplacement des playlists, des réglages, du cache et des sauvegardes (normalement `~/Library/Application Support/BetterMusique/`).
- `BM_MUTE=1` — aucun son (tests, démonstrations).

Essai réel de « Rechercher en ligne » (réseau, yt-dlp, Apple Intelligence ; le fichier va dans un dossier temporaire) :

```bash
BM_ONLINE_LIVE=1 BM_ONLINE_QUERY="titre artiste" ./scripts/test.sh --filter OnlineLiveTests
```

**Organisation du code :** `Sources/BetterMusique/Models` (morceaux, albums, playlists) · `Services` (scanner + FSEvents, cache, pochettes, paroles LRC, playlists + sauvegardes, import Downtify, moteur audio AVAudioEngine + égaliseur, réglages, recherche en ligne : `OnlineSearch`, `OnlineDownloader`, `OnlineMusicStore`, `AIResultPicker`) · `Views` (interface SwiftUI) · `Shared` (tourne-disque et fonds animés, partagés avec l'économiseur) · `ScreenSaver` (économiseur d'écran) · `Tests/BetterMusiqueTests` (tests unitaires). `project.yml` permet de générer un projet Xcode avec [XcodeGen](https://github.com/yonaskolb/XcodeGen).

### Windows

Prérequis : le [SDK .NET 10](https://dotnet.microsoft.com/download) et, pour l'installateur, [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

```powershell
git clone https://github.com/overclocker972/BetterMusique.git
cd BetterMusique\windows

dotnet test tests\BetterMusique.Tests          # tests unitaires (dossiers temporaires, sans réseau)
dotnet run --project src\BetterMusique          # lancer l'app
.\scripts\package.ps1 -Version 1.4.0            # installateur + .zip portable dans windows\artifacts
```

Les mêmes variables isolent l'app de tes données : `BM_MUSIC_DIR`, `BM_SUPPORT_DIR` (normalement `%APPDATA%\BetterMusique`), `BM_MUTE=1`. Une bibliothèque de démo fictive : `dotnet run --project tools\BetterMusique.DemoLibrary -- C:\Temp\bm-demo`.

**Organisation :** `windows/src/BetterMusique.Core` (bibliothèque, playlists, Downtify, paroles, lecteur, recherche en ligne — sans interface) · `BetterMusique.Visuals` (fonds animés, tourne-disque) · `BetterMusique` (interface Avalonia, LibVLC, contrôles multimédias de Windows, zone de notification) · `BetterMusique.ScreenSaver` (`BetterMusique.scr`) · `installer` (Inno Setup) · `tests`. Chaque envoi est compilé et vérifié sur une vraie machine Windows par GitHub Actions (`.github/workflows/windows.yml`) : tests, installateur, autotest de la lecture, captures d'écran.

## 🤝 Contribuer et signaler un bug

Les contributions sont les bienvenues !

- 🐞 Un bug ? [Ouvre une issue](https://github.com/overclocker972/BetterMusique/issues/new/choose) avec le modèle **Bug report**.
- 💡 Une idée ? Utilise le modèle **Idée**.
- 🔧 Envie de coder ? Fais un fork, crée une branche, lance `./scripts/test.sh`, puis ouvre une Pull Request.

## 📄 Licence

BetterMusique est distribué sous [licence MIT](LICENSE) — libre d'utiliser, de modifier et de partager.

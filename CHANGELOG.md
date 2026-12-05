# Changelog

All notable changes to BetterMusique are listed here. / Toutes les évolutions notables de BetterMusique sont listées ici.

The format follows [Keep a Changelog](https://keepachangelog.com/) and the project uses [Semantic Versioning](https://semver.org/).

## [1.3.0] — 2026-12-04

### Added / Ajouté
- 🪟 **BetterMusique for Windows 10 and 11** (64-bit): the same app as on the Mac — Home, Général, library, albums, artists, playlists, search, Search online, full-screen player with synced lyrics and its 4 backgrounds, 10-band equalizer, crossfade, volume normalization, the 7-tab Settings window, the same wording. / **BetterMusique pour Windows 10 et 11** (64 bits) : la même app que sur Mac — Accueil, Général, bibliothèque, albums, artistes, playlists, recherche, Rechercher en ligne, lecteur plein écran avec paroles synchronisées et ses 4 fonds, égaliseur 10 bandes, fondu enchaîné, normalisation du volume, fenêtre Réglages à 7 onglets, mêmes textes.
- 📦 **Installer** (`BetterMusique-1.3.0-Setup.exe`, no administrator rights) and **portable version** (`.zip`). LibVLC is included: nothing else to install. / **Installateur** (sans droits administrateur) et **version portable** (`.zip`). LibVLC est inclus : rien d'autre à installer.
- 🔁 **Same data format as the Mac**: `playlists.json` and `settings.json` can be copied from one to the other. Data lives in `%APPDATA%\BetterMusique`. / **Même format de données que sur Mac** : `playlists.json` et `settings.json` se copient de l'un à l'autre. Données dans `%APPDATA%\BetterMusique`.
- 🫧 Glass look with Windows 11's **Mica** effect and the same intensity slider; light/dark theme follows Windows. / Effet **verre** avec le Mica de Windows 11 et le même curseur d'intensité ; thème clair/sombre selon Windows.
- 🔒 **Windows media controls** (media keys, volume panel, lock screen) with title, artist, album, artwork and progress. / **Contrôles multimédias de Windows** (touches, panneau du volume, écran de verrouillage) avec titre, artiste, album, pochette et progression.
- 🌙 **Windows screen saver** `BetterMusique.scr` (turntable, synced lyrics or animation; clock + last artwork when idle), chosen in one click from Settings ▸ Lock Screen. / **Économiseur d'écran Windows** (tourne-disque, paroles ou animation ; horloge + dernière pochette au repos), choisi en un clic depuis Réglages ▸ Écran verrouillé.
- 🔔 **Notification area icon**: closing the window keeps the music playing (optional), launch at sign-in, single instance. / **Icône dans la zone de notification** : fermer la fenêtre laisse la musique continuer (désactivable), ouverture à la connexion, une seule instance.
- ⌨️ Same shortcuts with **Ctrl** instead of ⌘ (Space, Ctrl+→/←, Ctrl+P, Ctrl+N, Ctrl+F, Ctrl+Z, Ctrl+L, Ctrl+Alt+E, Ctrl+1/2/3, Ctrl+,). / Mêmes raccourcis avec **Ctrl** au lieu de ⌘.
- 🌐 Search online on Windows: tools found where `winget`, Scoop, Chocolatey or pip put them, with a one-click `winget` install. / Rechercher en ligne sous Windows : outils trouvés là où winget, Scoop, Chocolatey ou pip les installent, installation `winget` en un clic.
- 🤖 Every push is built and checked on a real Windows machine (GitHub Actions): unit tests, installer install/uninstall, real playback self-test, screenshots. / Chaque envoi est compilé et vérifié sur une vraie machine Windows : tests, installation/désinstallation, autotest de la lecture, captures d'écran.

### Mac
- No functional change in the Mac app; version number aligned with Windows. / Pas de changement fonctionnel dans l'app Mac ; numéro de version aligné sur Windows.

## [1.2.0] — 2026-12-04

### Added / Ajouté
- 🌐 **Search online** (new sidebar page): type a song title, BetterMusique searches **YouTube** (and **SoundCloud** as a backup) in the background with [yt-dlp](https://github.com/yt-dlp/yt-dlp), then shows the **best result** and the other results. / **Rechercher en ligne** (nouvelle page de la barre latérale) : on tape un titre, BetterMusique cherche sur **YouTube** (et **SoundCloud** en secours) en arrière-plan avec yt-dlp, puis affiche le **meilleur résultat** et les autres.
- 🧠 **Smart ranking**: duration, “live / remix / sped up / documentary…” words, official or “- Topic” channel, popularity. When the ranking hesitates, **Apple Intelligence** (the on-device model, offline and free) can pick the right result — it only picks a result, the tags always come from the site. / **Classement intelligent** : durée, mots « live / remix / accéléré / documentaire… », chaîne officielle ou « - Topic », popularité. Quand le classement hésite, **Apple Intelligence** (modèle sur le Mac, hors ligne, gratuit) départage — il ne fait que choisir, les tags viennent toujours du site.
- ⬇️ **Download into your music folder**, organized like Downtify: `Artist/Album/Artist - Title.m4a` (or `.mp3`) with tags, embedded artwork, `cover.jpg` and **synced lyrics** (`.lrc` from [LRCLIB](https://lrclib.net)). “feat.” artists go into the title, so there is one folder per main artist. / **Téléchargement dans le dossier musique**, rangé comme Downtify, avec tags, pochette intégrée, `cover.jpg` et **paroles synchronisées** (LRCLIB). Les invités « feat. » vont dans le titre (un seul dossier par artiste principal).
- 🔁 **Plan B**: if a source refuses (e.g. DRM-protected SoundCloud track, removed video), the same song is looked up on the other site automatically. / **Plan B** : si une source refuse (ex. SoundCloud protégé par DRM, vidéo supprimée), le même morceau est cherché automatiquement sur l'autre site.
- 🔎 **“Search online”** button in the library search results; songs already in your library are marked. / Bouton **« Chercher en ligne »** dans les résultats de recherche de la bibliothèque ; les morceaux déjà présents sont signalés.
- ⚙️ **Settings ▸ Library ▸ Search online**: show/hide the page, Apple Intelligence on/off, download the best result directly, lyrics on/off, M4A (no re-encoding) or MP3, and a check of the required tools. / **Réglages ▸ Bibliothèque ▸ Recherche en ligne** : afficher la page, Apple Intelligence, téléchargement direct du meilleur résultat, paroles, format M4A ou MP3, et vérification des outils.

Requires / Nécessite : `brew install yt-dlp ffmpeg` (Node.js, if installed, is used as yt-dlp's JavaScript engine). Personal use only: please respect artists' rights. / Usage personnel : respectez les droits des artistes.

### Fixed / Corrigé
- Playback now **resumes reliably after a long pause**: the audio engine goes to sleep and restarts from the exact saved position. / La lecture **reprend correctement après une longue pause** (le moteur se met en veille et repart de la position mémorisée).
- If macOS briefly refuses the audio output, BetterMusique retries instead of pretending to play, then pauses cleanly if it really can't. / Si macOS refuse un instant la sortie audio, BetterMusique réessaie au lieu de faire semblant de jouer, puis se met proprement en pause.
- The position could be wrong for a moment while the audio engine was starting. / La position pouvait être fausse un instant au démarrage du moteur audio.
- Tests: temporary folders are always deleted. / Tests : les dossiers temporaires sont toujours effacés.

## [1.1.0] — 2026-12-01

### Added / Ajouté
- ⚙️ **Settings window (⌘,)** in Liquid Glass with 7 tabs, every setting saved and applied instantly. / **Fenêtre Réglages (⌘,)** en Liquid Glass, 7 onglets, chaque réglage sauvegardé et appliqué immédiatement.
- 🫧 **Liquid Glass intensity** slider (Transparent → Opaque) for the whole app, live preview, “Default” button. / Curseur d'**intensité du Liquid Glass** pour toute l'app, aperçu en direct, bouton « Par défaut ».
- 🎚️ **10-band equalizer** (32 Hz–16 kHz, ±12 dB) + preamp, 16 presets, custom presets (create, rename, delete), quick access from the full-screen player (⌥⌘E). / **Égaliseur 10 bandes** + préampli, 16 préréglages, préréglages personnels, accès rapide depuis le lecteur.
- 🔊 New **AVAudioEngine** playback engine: gapless playback kept, **crossfade** (0–12 s), **volume normalization**, peak limiter. / Nouveau moteur audio : enchaînement sans blanc conservé, **fondu enchaîné**, **normalisation du volume**, limiteur.
- 🖼️ **4 full-screen player backgrounds**: animated gradient, **turntable**, Downtify **music video** (`<song>-video.mp4/.mov/.m4v`, muted and synced, with a fallback background), **animated artwork** (Ken Burns + breathing with the music). Lyrics can be hidden and resized. / **4 fonds du lecteur** : dégradé, **tourne-disque**, **clip vidéo** Downtify, **pochette animée** ; paroles masquables et redimensionnables.
- 🌙 **“BetterMusique” screen saver** (turntable, synced lyrics or animation; clock + last artwork when idle), installable from Settings. / **Économiseur d'écran** installable depuis les Réglages.
- 🔒 Complete **Now Playing** info for the lock screen and Control Center (1024 px artwork, album artist, track number, queue position, shuffle/repeat). / Infos **À l'écoute** complètes pour l'écran verrouillé.
- Light / Dark / Automatic theme, launch at login, restore the queue at launch (optional), Downtify import toggle, ⌘F to search, playlists in search results. / Thème, ouverture à la connexion, reprise de la file, import Downtify désactivable, ⌘F, playlists dans la recherche.

### Fixed / Corrigé
- Full-screen player: the page title, search field and sidebar button stayed visible and clickable on top of the player. / Titre, recherche et bouton de barre latérale restaient actifs par-dessus le lecteur plein écran.
- Search did not find playlists. / La recherche ne trouvait pas les playlists.
- A file added right when the app started (before folder watching was running) never appeared. / Un fichier ajouté au lancement n'apparaissait jamais.
- An `.lrc` file added while an accented song was playing was ignored. / Un `.lrc` ajouté pendant un titre accentué était ignoré.
- If the playing file disappeared, the whole queue was lost (playback now moves on to the next song). / Si le fichier en cours disparaissait, toute la file était perdue.
- The `-musicRoot` / `BM_MUSIC_DIR` test folder could overwrite the saved music folder. / Le dossier de test pouvait remplacer le dossier musique enregistré.
- Progress bar times did not follow while dragging. / Les temps ne suivaient pas pendant le glissement.
- “Play next” on missing songs showed “0 songs”. / « Lire ensuite » sur des morceaux introuvables affichait « 0 morceaux ».
- Control Center position was not updated after restoring playback at launch. / Position non mise à jour dans le Centre de contrôle après la reprise.
- Memory leak: media key handlers kept the player alive. / Fuite mémoire : les commandes multimédia gardaient le lecteur en vie.

## [1.0.0] — 2026-11-30

First public release. / Première version publique.

### Added / Ajouté
- 📂 Reads a music folder directly (default `~/Documents/Musique`, chosen on first launch), including loose files in sub-folders.
- ⚡ Real-time folder watching (FSEvents): new files appear automatically, deleted files disappear, no manual import.
- 📥 **Général**: an inbox for every song that is not in a playlist yet; songs leave Général as soon as they are added to a playlist.
- 🏠 **Home** with large playlist cards and a shortcut to the songs to sort.
- 📚 Library by songs, albums and artists, plus instant search.
- 🎶 Playlists: create, rename, delete, add/remove (⌘P, right click, + button), undo (⌘Z); saved automatically with 3 rotating backups.
- 🔗 Automatic import of Downtify `.m3u` playlists (the `.m3u` files are never modified).
- 🖼️ Artwork from embedded tags (MP3, M4A, FLAC, Ogg, Opus) or `cover.jpg` / `folder.jpg`.
- 🎤 Synced lyrics from `.lrc` files or embedded lyrics.
- 🎨 Full-screen player with an animated gradient based on the album colours.
- 🫧 Native Liquid Glass design (macOS 26).
- ⌨️ Media keys, Control Center / Now Playing, keyboard shortcuts.
- 🔒 100 % local: no account, no network access, your music files are never modified or moved.
- 💻 Universal app (Apple Silicon + Intel).

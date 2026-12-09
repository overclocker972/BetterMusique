using System.Text.Json;
using System.Text.Json.Nodes;
using BetterMusique.Core.Util;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterMusique.Core.Model;

/// <summary>Fond du lecteur plein écran.</summary>
public enum PlayerBackdrop { Gradient, Turntable, Clip, Artwork }

public enum AppearanceMode { System, Light, Dark }

/// <summary>Ce que l'économiseur d'écran affiche.</summary>
public enum ScreenSaverMode { Turntable, Lyrics, Animation }

/// <summary>Ce que le fond d'écran animé du bureau affiche (Windows).</summary>
public enum WallpaperStyle { Artwork, Gradient, Turntable }

/// <summary>Format des fichiers téléchargés par « Rechercher en ligne ».</summary>
public enum DownloadFormat { M4a, Mp3 }

public static class Labels
{
    public static string Of(PlayerBackdrop b) => b switch
    {
        PlayerBackdrop.Gradient => "Dégradé animé",
        PlayerBackdrop.Turntable => "Tourne-disque",
        PlayerBackdrop.Clip => "Clip vidéo",
        _ => "Pochette animée",
    };

    public static string Of(AppearanceMode m) => m switch
    {
        AppearanceMode.System => "Automatique",
        AppearanceMode.Light => "Clair",
        _ => "Sombre",
    };

    public static string Of(ScreenSaverMode m) => m switch
    {
        ScreenSaverMode.Turntable => "Tourne-disque",
        ScreenSaverMode.Lyrics => "Paroles synchronisées",
        _ => "Animation",
    };

    public static string Of(WallpaperStyle w) => w switch
    {
        WallpaperStyle.Artwork => "Pochette animée",
        WallpaperStyle.Gradient => "Dégradé animé",
        _ => "Tourne-disque",
    };

    public static string Of(DownloadFormat f) => f switch
    {
        DownloadFormat.M4a => "M4A (AAC) : meilleure qualité, sans réencodage",
        _ => "MP3 : compatible partout (réencodé)",
    };
}

/// <summary>Préréglage d'égaliseur : 10 bandes (32 Hz → 16 kHz) + préampli, en dB.</summary>
public sealed record EQPreset(string Id, string Name, double[] Bands, double Preamp, bool IsBuiltIn = false)
{
    public static readonly string[] FrequencyLabels = ["32", "64", "125", "250", "500", "1k", "2k", "4k", "8k", "16k"];
    /// <summary>Fréquences centrales réelles des 10 bandes (ISO, identiques à la version Mac).</summary>
    public static readonly double[] Frequencies = [31.25, 62.5, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    static EQPreset P(string id, string name, double[] b, double pre = 0) => new(id, name, b, pre, true);

    public static readonly IReadOnlyList<EQPreset> BuiltIn =
    [
        P("neutral", "Neutre", [0, 0, 0, 0, 0, 0, 0, 0, 0, 0]),
        P("bass-boost", "Bass Boost", [6, 5.5, 4.5, 3, 1, 0, 0, 0, 0, 0], -3),
        P("bass-cut", "Basses réduites", [-6, -5, -4, -2.5, -1, 0, 0, 0, 0, 0]),
        P("treble-boost", "Aigus boostés", [0, 0, 0, 0, 0, 1, 2.5, 4, 5, 5.5], -2.5),
        P("vocal", "Voix", [-3, -2.5, -1, 1, 3, 4, 4, 3, 1, 0], -2),
        P("rock", "Rock", [4.5, 3.5, 2, 0, -1, -1, 1, 3, 4, 4.5], -2.5),
        P("pop", "Pop", [-1, 0, 1.5, 3, 4, 3, 1.5, 0, -0.5, -1], -1.5),
        P("hiphop", "Hip-Hop / Rap", [5, 4.5, 3, 1.5, -0.5, -1, 0.5, 1, 2, 2.5], -3),
        P("electro", "Électro", [4.5, 4, 1.5, 0, -1.5, 1, 0.5, 1.5, 4, 4.5], -3),
        P("hardtek", "Hardtek / Techno", [6.5, 5.5, 3, 0, -2, -1, 1, 3, 4, 3], -4),
        P("jazz", "Jazz", [3, 2, 1, 2, -1.5, -1.5, 0, 1.5, 2.5, 3], -1.5),
        P("classical", "Classique", [3, 2.5, 1.5, 1, 0, 0, 0, 1.5, 2.5, 3], -1.5),
        P("acoustic", "Acoustique", [3, 2.5, 2, 1, 1, 1, 2, 2.5, 2, 1.5], -1.5),
        P("party", "Soirée", [5, 4, 2, 0, 0, 0, 0, 1.5, 3, 4], -3),
        P("night", "Nuit (volume bas)", [5, 4, 2, 0, -1, -1, 0, 1, 3, 4], -7),
        P("headphones", "Casque", [2, 1.5, 0.5, 0, -0.5, -1, 0, 1, 1.5, 1], -1),
    ];

    public bool SameValues(double[] bands, double preamp) => Preamp == preamp && Bands.SequenceEqual(bands);
}

/// <summary>Tous les réglages de l'app (mêmes clés et mêmes valeurs par défaut que la version Mac).</summary>
public sealed class SettingsData : IEquatable<SettingsData>
{
    // Général
    public bool RestoreQueueOnLaunch { get; set; } = true;
    public bool KeepPlayingWhenWindowClosed { get; set; } = true;
    // Apparence
    public AppearanceMode Appearance { get; set; } = AppearanceMode.System;
    /// <summary>0 = très transparent, 1 = opaque, 0,5 = verre « normal ».</summary>
    public double GlassIntensity { get; set; } = 0.5;
    // Audio
    public bool EqEnabled { get; set; }
    public double[] EqBands { get; set; } = new double[10];
    public double EqPreamp { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.Never)]
    public string? EqPresetID { get; set; } = "neutral";
    public List<EQPreset> CustomPresets { get; set; } = new();
    public double CrossfadeSeconds { get; set; }
    public bool CrossfadeSkipsSameAlbum { get; set; } = true;
    public bool NormalizeVolume { get; set; }
    // Lecteur
    public PlayerBackdrop PlayerBackdrop { get; set; } = PlayerBackdrop.Gradient;
    public PlayerBackdrop ClipFallback { get; set; } = PlayerBackdrop.Gradient;
    public bool ShowLyrics { get; set; } = true;
    public double LyricsScale { get; set; } = 1.0;
    public bool ArtworkBlur { get; set; } = true;
    public double ClipDim { get; set; } = 0.35;
    // Bibliothèque
    public bool ImportDowntifyPlaylists { get; set; } = true;
    // Recherche en ligne
    public bool OnlineSearchEnabled { get; set; } = true;
    /// <summary>Gardé pour la compatibilité avec la version Mac (Apple Intelligence n'existe pas sous Windows).</summary>
    public bool OnlineUseAI { get; set; } = true;
    public bool OnlineAutoDownload { get; set; }
    public DownloadFormat OnlineFormat { get; set; } = DownloadFormat.M4a;
    public bool OnlineLyrics { get; set; } = true;
    // Écran verrouillé / économiseur
    public ScreenSaverMode ScreenSaverMode { get; set; } = ScreenSaverMode.Turntable;
    public bool ShareWithScreenSaver { get; set; } = true;
    // Fond d'écran animé (Windows) : la musique en cours en fond du bureau, désactivé par défaut.
    public bool DesktopWallpaper { get; set; }
    public WallpaperStyle WallpaperStyle { get; set; } = WallpaperStyle.Artwork;
    public bool WallpaperShowsTrack { get; set; } = true;

    public IEnumerable<EQPreset> AllPresets => EQPreset.BuiltIn.Concat(CustomPresets);

    public SettingsData Clone()
    {
        var c = (SettingsData)MemberwiseClone();
        c.EqBands = (double[])EqBands.Clone();
        c.CustomPresets = CustomPresets.Select(p => p with { Bands = (double[])p.Bands.Clone() }).ToList();
        return c;
    }

    public bool Equals(SettingsData? o) =>
        o != null && Json.Serialize(this, false).AsSpan().SequenceEqual(Json.Serialize(o, false));

    public override bool Equals(object? obj) => Equals(obj as SettingsData);
    public override int GetHashCode() => 0;

    /// <summary>
    /// Lecture tolérante : chaque clé est facultative et vérifiée ; un ancien fichier, une valeur hors bornes
    /// ou une clé inconnue ne fait jamais tout perdre.
    /// </summary>
    public static SettingsData Parse(byte[] data)
    {
        var d = new SettingsData();
        JsonObject? o;
        try { o = JsonNode.Parse(data) as JsonObject; } catch { return d; }
        if (o == null) return d;

        T V<T>(string key, T fallback)
        {
            try
            {
                var n = o[key];
                if (n == null) return fallback;
                var v = n.Deserialize<T>(Json.Pretty);
                return v ?? fallback;
            }
            catch { return fallback; }
        }
        double Clamp(double v, double lo, double hi) => double.IsNaN(v) ? lo : Math.Min(hi, Math.Max(lo, v));

        d.RestoreQueueOnLaunch = V("restoreQueueOnLaunch", d.RestoreQueueOnLaunch);
        d.KeepPlayingWhenWindowClosed = V("keepPlayingWhenWindowClosed", d.KeepPlayingWhenWindowClosed);
        d.Appearance = V("appearance", d.Appearance);
        d.GlassIntensity = Clamp(V("glassIntensity", d.GlassIntensity), 0, 1);
        d.EqEnabled = V("eqEnabled", d.EqEnabled);
        var bands = V<double[]>("eqBands", d.EqBands);
        d.EqBands = bands.Length == 10 ? bands.Select(b => Clamp(b, -12, 12)).ToArray() : d.EqBands;
        d.EqPreamp = Clamp(V("eqPreamp", d.EqPreamp), -12, 12);
        d.EqPresetID = o.ContainsKey("eqPresetID") ? V<string?>("eqPresetID", null) : d.EqPresetID;
        d.CustomPresets = V("customPresets", d.CustomPresets).Where(p => p.Bands?.Length == 10)
            .Select(p => p with { IsBuiltIn = false }).ToList();
        d.CrossfadeSeconds = Clamp(V("crossfadeSeconds", d.CrossfadeSeconds), 0, 12);
        d.CrossfadeSkipsSameAlbum = V("crossfadeSkipsSameAlbum", d.CrossfadeSkipsSameAlbum);
        d.NormalizeVolume = V("normalizeVolume", d.NormalizeVolume);
        d.PlayerBackdrop = V("playerBackdrop", d.PlayerBackdrop);
        var fb = V("clipFallback", d.ClipFallback);
        d.ClipFallback = fb == PlayerBackdrop.Clip ? PlayerBackdrop.Gradient : fb;
        d.ShowLyrics = V("showLyrics", d.ShowLyrics);
        d.LyricsScale = Clamp(V("lyricsScale", d.LyricsScale), 0.7, 1.4);
        d.ArtworkBlur = V("artworkBlur", d.ArtworkBlur);
        d.ClipDim = Clamp(V("clipDim", d.ClipDim), 0, 0.8);
        d.ImportDowntifyPlaylists = V("importDowntifyPlaylists", d.ImportDowntifyPlaylists);
        d.OnlineSearchEnabled = V("onlineSearchEnabled", d.OnlineSearchEnabled);
        d.OnlineUseAI = V("onlineUseAI", d.OnlineUseAI);
        d.OnlineAutoDownload = V("onlineAutoDownload", d.OnlineAutoDownload);
        d.OnlineFormat = V("onlineFormat", d.OnlineFormat);
        d.OnlineLyrics = V("onlineLyrics", d.OnlineLyrics);
        d.ScreenSaverMode = V("screenSaverMode", d.ScreenSaverMode);
        d.ShareWithScreenSaver = V("shareWithScreenSaver", d.ShareWithScreenSaver);
        d.DesktopWallpaper = V("desktopWallpaper", d.DesktopWallpaper);
        d.WallpaperStyle = V("wallpaperStyle", d.WallpaperStyle);
        d.WallpaperShowsTrack = V("wallpaperShowsTrack", d.WallpaperShowsTrack);
        return d;
    }
}

/// <summary>
/// Réglages observables, sauvegardés dans settings.json et appliqués tout de suite.
/// Toute modification passe par <see cref="Update"/> (ou les méthodes d'égaliseur) : un seul événement, une sauvegarde différée.
/// </summary>
public sealed partial class AppSettings : ObservableObject
{
    SettingsData data;
    CancellationTokenSource? saveTask;
    public string FilePath { get; }

    /// <summary>(ancien, nouveau) après chaque changement.</summary>
    public event Action<SettingsData, SettingsData>? Changed;

    public AppSettings(string? filePath = null)
    {
        FilePath = filePath ?? AppPaths.Settings;
        try { data = File.Exists(FilePath) ? SettingsData.Parse(File.ReadAllBytes(FilePath)) : new SettingsData(); }
        catch { data = new SettingsData(); }
    }

    /// <summary>Copie des réglages actuels (ne pas modifier : utiliser Update).</summary>
    public SettingsData Data => data;

    public void Update(Action<SettingsData> change)
    {
        var next = data.Clone();
        change(next);
        Set(next);
    }

    public void Set(SettingsData next)
    {
        if (next.Equals(data)) return;
        var old = data;
        data = next;
        OnPropertyChanged(nameof(Data));
        ScheduleSave();
        Changed?.Invoke(old, next);
    }

    void ScheduleSave()
    {
        saveTask?.Cancel();
        saveTask = Ui.After(TimeSpan.FromMilliseconds(300), SaveNow);
    }

    public void SaveNow()
    {
        var seq = JsonWriter.NextSequence();
        var raw = Json.Serialize(data);
        var path = FilePath;
        _ = Task.Run(() => JsonWriter.Shared.WriteAsync(raw, path, seq));
    }

    /// <summary>Fermeture de l'app : écriture immédiate.</summary>
    public void SaveBlocking()
    {
        saveTask?.Cancel();
        JsonWriter.Shared.WriteBlocking(Json.Serialize(data), FilePath, JsonWriter.NextSequence());
    }

    public Task FlushAsync()
    {
        saveTask?.Cancel();
        return JsonWriter.Shared.WriteAsync(Json.Serialize(data), FilePath, JsonWriter.NextSequence());
    }

    /// <summary>« Réinitialiser » : tout revient par défaut, sauf les préréglages d'égaliseur créés.</summary>
    public void ResetToDefaults()
    {
        var fresh = new SettingsData { CustomPresets = data.CustomPresets.ToList() };
        Set(fresh);
    }

    // Égaliseur

    public void ApplyPreset(EQPreset preset) => Update(d =>
    {
        d.EqBands = (double[])preset.Bands.Clone();
        d.EqPreamp = preset.Preamp;
        d.EqPresetID = preset.Id;
        d.EqEnabled = true;
    });

    static double Snap(double v) => Math.Round(Math.Clamp(v, -12, 12) * 2, MidpointRounding.AwayFromZero) / 2;

    /// <summary>Une bande modifiée à la main : plus aucun préréglage « actif » (sauf s'il correspond exactement).</summary>
    public void SetBand(int i, double value)
    {
        if (i < 0 || i >= 10) return;
        Update(d =>
        {
            d.EqBands[i] = Snap(value);
            d.EqPresetID = Matching(d);
        });
    }

    public void SetPreamp(double value) => Update(d =>
    {
        d.EqPreamp = Snap(value);
        d.EqPresetID = Matching(d);
    });

    static string? Matching(SettingsData d) => d.AllPresets.FirstOrDefault(p => p.SameValues(d.EqBands, d.EqPreamp))?.Id;

    public EQPreset? SaveCustomPreset(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return null;
        EQPreset? result = null;
        Update(d =>
        {
            var i = d.CustomPresets.FindIndex(p => string.Equals(p.Name, trimmed, StringComparison.CurrentCultureIgnoreCase));
            if (i >= 0)
            {
                d.CustomPresets[i] = d.CustomPresets[i] with { Bands = (double[])d.EqBands.Clone(), Preamp = d.EqPreamp };
                d.EqPresetID = d.CustomPresets[i].Id;
                result = d.CustomPresets[i];
            }
            else
            {
                result = new EQPreset("custom-" + Guid.NewGuid().ToString("D").ToUpperInvariant(), trimmed,
                    (double[])d.EqBands.Clone(), d.EqPreamp);
                d.CustomPresets.Add(result);
                d.EqPresetID = result.Id;
            }
        });
        return result;
    }

    public void DeleteCustomPreset(string id) => Update(d =>
    {
        d.CustomPresets.RemoveAll(p => p.Id == id);
        if (d.EqPresetID == id) d.EqPresetID = null;
    });

    public void RenameCustomPreset(string id, string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0) return;
        Update(d =>
        {
            var i = d.CustomPresets.FindIndex(p => p.Id == id);
            if (i >= 0) d.CustomPresets[i] = d.CustomPresets[i] with { Name = trimmed };
        });
    }
}

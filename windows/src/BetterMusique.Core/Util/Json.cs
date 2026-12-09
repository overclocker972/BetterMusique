using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BetterMusique.Core.Util;

/// <summary>
/// Réglages JSON communs : clés en camelCase, dates ISO 8601 sans fractions de seconde et UUID en majuscules,
/// exactement comme la version Mac (un playlists.json peut passer d'un système à l'autre).
/// </summary>
public static class Json
{
    public static readonly JsonSerializerOptions Pretty = Make(true);
    public static readonly JsonSerializerOptions Compact = Make(false);

    static JsonSerializerOptions Make(bool pretty)
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = pretty,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            AllowTrailingCommas = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
        };
        o.Converters.Add(new IsoDateConverter());
        o.Converters.Add(new UpperGuidConverter());
        o.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        return o;
    }

    public static byte[] Serialize<T>(T value, bool pretty = true) =>
        JsonSerializer.SerializeToUtf8Bytes(value, pretty ? Pretty : Compact);

    public static T? Deserialize<T>(byte[] data) => JsonSerializer.Deserialize<T>(data, Pretty);

    public static T? TryRead<T>(string path)
    {
        try { return File.Exists(path) ? Deserialize<T>(File.ReadAllBytes(path)) : default; }
        catch { return default; }
    }

    /// <summary>« 2026-12-04T15:45:47Z » (UTC, sans fraction). Accepte aussi les fractions et les décalages en lecture.</summary>
    public sealed class IsoDateConverter : JsonConverter<DateTime>
    {
        public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Number)
                // Ancien format de date de Swift : secondes depuis 2001-01-01.
                return new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(reader.GetDouble());
            var s = reader.GetString();
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d))
                return DateTime.SpecifyKind(d, DateTimeKind.Utc);
            return DateTime.UtcNow;
        }

        public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
        {
            var u = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
            if (u < new DateTime(1, 1, 2)) u = new DateTime(1, 1, 2, 0, 0, 0, DateTimeKind.Utc);
            writer.WriteStringValue(u.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture));
        }
    }

    public sealed class UpperGuidConverter : JsonConverter<Guid>
    {
        public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Guid.Parse(reader.GetString() ?? throw new JsonException("UUID manquant"));

        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString("D").ToUpperInvariant());

        public override Guid ReadAsPropertyName(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            Guid.Parse(reader.GetString()!);

        public override void WriteAsPropertyName(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
            writer.WritePropertyName(value.ToString("D").ToUpperInvariant());
    }
}

/// <summary>
/// Un seul écrivain série pour tous les fichiers JSON de l'app.
/// - écritures atomiques (fichier temporaire puis remplacement), l'une après l'autre ;
/// - chaque demande reçoit un numéro au moment où l'état est capturé : une version plus ancienne
///   n'écrase jamais une version plus récente déjà écrite (« la plus récente gagne »).
/// </summary>
public sealed class JsonWriter
{
    public static readonly JsonWriter Shared = new();

    static long counter;
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<string, long> lastWritten = new(StringComparer.OrdinalIgnoreCase);

    public static long NextSequence() => Interlocked.Increment(ref counter);

    /// <summary>Écrit <paramref name="data"/> si aucune version plus récente n'a déjà été écrite.</summary>
    public async Task<bool> WriteAsync(byte[] data, string path, long sequence, Action<string>? afterWrite = null)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { return WriteLocked(data, path, sequence, afterWrite); }
        finally { gate.Release(); }
    }

    /// <summary>Variante bloquante (fermeture de l'app).</summary>
    public bool WriteBlocking(byte[] data, string path, long sequence)
    {
        if (!gate.Wait(TimeSpan.FromSeconds(2))) return false;
        try { return WriteLocked(data, path, sequence, null); }
        finally { gate.Release(); }
    }

    bool WriteLocked(byte[] data, string path, long sequence, Action<string>? afterWrite)
    {
        if (lastWritten.TryGetValue(path, out var last) && last > sequence) return false;
        try
        {
            WriteAtomic(path, data);
            lastWritten[path] = sequence;
            afterWrite?.Invoke(path);
            return true;
        }
        catch (Exception e)
        {
            Log.Write($"échec d'écriture de {Path.GetFileName(path)} : {e.Message}");
            return false;
        }
    }

    public static void WriteAtomic(string path, byte[] data)
    {
        var dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            fs.Write(data);
        File.Move(tmp, path, overwrite: true);
    }
}

/// <summary>Journal minimal (sortie de débogage).</summary>
public static class Log
{
    /// <summary>Copie facultative des messages (autotest : ils vont dans le rapport).</summary>
    public static Action<string>? Sink { get; set; }

    public static void Write(string message)
    {
        System.Diagnostics.Debug.WriteLine("BetterMusique: " + message);
        try { Sink?.Invoke(message); } catch { }
    }
}

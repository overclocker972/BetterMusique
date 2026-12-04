using System.Globalization;
using System.Text;

namespace BetterMusique.Core.Util;

/// <summary>Comparaisons de texte « à la Finder » : tri naturel, recherche sans accents ni casse.</summary>
public static class Text
{
    static readonly CompareInfo Fr = CultureInfo.GetCultureInfo("fr-FR").CompareInfo;
    const CompareOptions SortOptions = CompareOptions.IgnoreCase | CompareOptions.NumericOrdering;
    const CompareOptions SearchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreWidth;

    /// <summary>Tri naturel (« Piste 2 » avant « Piste 10 »), insensible à la casse. Équivalent de localizedStandardCompare.</summary>
    public static int Compare(string? a, string? b)
    {
        a ??= ""; b ??= "";
        try { return Fr.Compare(a, b, SortOptions); }
        catch (ArgumentException) { return Fr.Compare(a, b, CompareOptions.IgnoreCase); }
    }

    public static readonly IComparer<string> Natural = Comparer<string>.Create(Compare);

    /// <summary>Contient, sans tenir compte de la casse ni des accents (localizedStandardContains).</summary>
    public static bool Contains(string? haystack, string? needle)
    {
        if (string.IsNullOrEmpty(needle)) return true;
        if (string.IsNullOrEmpty(haystack)) return false;
        return Fr.IndexOf(haystack, needle, SearchOptions) >= 0;
    }

    /// <summary>Égalité sans casse ni accents.</summary>
    public static bool EqualsLoose(string? a, string? b) => Fr.Compare(a ?? "", b ?? "", SearchOptions) == 0;

    /// <summary>Forme Unicode composée (NFC) : « é » toujours en un seul caractère.</summary>
    public static string Nfc(string s) => s.IsNormalized(NormalizationForm.FormC) ? s : s.Normalize(NormalizationForm.FormC);

    public static string Trimmed(this string s) => s.Trim();

    public static string? NonEmpty(this string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>Supprime les accents (é → e).</summary>
    public static string RemoveDiacritics(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

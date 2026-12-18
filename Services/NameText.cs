using System.Globalization;
using System.Text.RegularExpressions;

namespace LaundryTrack.Services;

/// <summary>Applies gentle, culture-aware capitalization to personal names.</summary>
public static class NameText
{
    private static readonly Regex LetterStartsWord = new(@"(?<!\p{L})\p{L}", RegexOptions.Compiled);

    public static string CapitalizeWords(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return value ?? string.Empty;

        return LetterStartsWord.Replace(value.Trim(), match =>
            match.Value.ToUpper(CultureInfo.CurrentCulture));
    }
}

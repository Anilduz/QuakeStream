using System.Globalization;

namespace QuakeStream.Web.Services.Places;

/// <summary>Turkish case endings for place names ("İstanbul'da", "İzmir'de", "Muş'ta", "Bitlis'te").</summary>
public static class TurkishSuffix
{
    private static readonly CultureInfo Tr = CultureInfo.GetCultureInfo("tr-TR");

    // Back vowels take -da/-ta, front vowels -de/-te (two-way vowel harmony). â and û count as back, î as front.
    private const string BackVowels = "aıouâû";
    private const string FrontVowels = "eiöüî";

    // "Fıstıkçı Şahap": after these voiceless consonants the d of the ending hardens to t.
    private const string Voiceless = "fstkçşhp";

    /// <summary>Locative of a proper name, with the apostrophe: "Malatya" → "Malatya'da", "Kars" → "Kars'ta".</summary>
    public static string Locative(string name)
    {
        var trimmed = name.Trim();
        return trimmed.Length == 0 ? trimmed : trimmed + "'" + LocativeEnding(trimmed);
    }

    /// <summary>The ending alone: "da", "de", "ta" or "te".</summary>
    public static string LocativeEnding(string name)
    {
        var word = name.Trim().ToLower(Tr);
        var last = word.LastOrDefault(char.IsLetter);
        var vowel = word.LastOrDefault(c => BackVowels.Contains(c) || FrontVowels.Contains(c));
        var consonant = Voiceless.Contains(last) && last != default ? 't' : 'd';
        var harmony = vowel != default && FrontVowels.Contains(vowel) ? 'e' : 'a';
        return $"{consonant}{harmony}";
    }
}

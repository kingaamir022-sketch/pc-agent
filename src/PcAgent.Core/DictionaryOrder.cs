using System.Globalization;

namespace PcAgent.Core;

/// <summary>
/// Dictionary tartib (v0.6.1, user 2026-12-25: "text ki tartib
/// dictionary ke mutabiq kar do — Urdu mein, English mein, jab bhi
/// jaise bhi" + "har ek word ko").
///
/// Har naam/label/option list isi comparer se sort hoti hai:
///  - English / Roman Urdu naam: A-Z, case-insensitive,
///    culture-aware (en-US CompareInfo).
///  - Urdu script naam: haroof-e-tahajji ki tartib
///    (آ ا ب پ ت ٹ ث ج چ ح خ د ڈ ذ ر ڑ ز ژ س ش ص ض ط ظ ع غ ف ق
///    ک گ ل م ن ں و ہ ھ ء ی ے), airaab (zabar/zer/pesh) nazar-andaz.
///  - Number walay naam natural order mein: "Video 2" pehle,
///    "Video 10" baad mein (Urdu hindsey ۰-۹ bhi).
///  - Mixed list: number se shuru honay walay pehle, phir
///    English/Roman (A-Z), phir Urdu script — har group ke andar
///    apni dictionary tartib.
///
/// Waqt wali lists (recent work, activity, alerts) waqt ki tartib
/// mein rehti hain; ek hi waqt walay naam is comparer se lagte hain.
/// Sidebar nav kaam ki ahmiyat se hai (Home pehle) — woh nahi badli.
/// </summary>
public static class DictionaryOrder
{
    /// <summary>Urdu haroof-e-tahajji, dictionary tartib mein.</summary>
    private const string UrduAlphabet =
        "آابپتٹثجچحخدڈذرڑزژسشصضطظعغفقکگلمنںوہھءیے";

    private static readonly Dictionary<char, int> UrduRank = BuildUrduRank();

    private static Dictionary<char, int> BuildUrduRank()
    {
        var map = new Dictionary<char, int>();
        for (var i = 0; i < UrduAlphabet.Length; i++)
            map[UrduAlphabet[i]] = i;
        // Aam shaklein apne asal harf ki jagah par.
        map['أ'] = map['ا'];
        map['إ'] = map['ا'];
        map['ٱ'] = map['ا'];
        map['ؤ'] = map['و'];
        map['ئ'] = map['ی'];
        map['ة'] = map['ہ'];
        map['ه'] = map['ہ']; // Arabic heh
        map['ي'] = map['ی']; // Arabic yeh
        map['ى'] = map['ی'];
        map['ك'] = map['ک']; // Arabic kaf
        map['ۂ'] = map['ہ'];
        map['ۃ'] = map['ہ'];
        return map;
    }

    private static readonly CompareInfo Latin =
        CultureInfo.GetCultureInfo("en-US").CompareInfo;

    public static readonly IComparer<string?> Comparer =
        Comparer<string?>.Create(Compare);

    /// <summary>Naam ko dictionary tartib mein sort karo (nayi list).</summary>
    public static List<T> Sorted<T>(IEnumerable<T> items,
        Func<T, string?> key) =>
        items.OrderBy(key, Comparer).ToList();

    public static List<string> Sorted(IEnumerable<string> items) =>
        items.OrderBy(s => s, Comparer).ToList();

    private enum RunKind { Number, Latin, Urdu }

    private static bool IsDigit(char c) =>
        c is >= '0' and <= '9' ||
        c is >= '۰' and <= '۹' ||   // Urdu hindsey
        c is >= '٠' and <= '٩';     // Arabic-Indic

    private static int DigitValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= '۰' and <= '۹' => c - '۰',
        _ => c - '٠',
    };

    private static bool IsUrduLetter(char c) =>
        UrduRank.ContainsKey(c) ||
        (c >= '\u0621' && c <= '\u064A') ||
        (c >= '\u066E' && c <= '\u06D3');

    private static bool IsIgnored(char c) =>
        // Airaab, shadda, tatweel: tartib par asar nahi.
        (c >= '\u064B' && c <= '\u0652') ||
        c == '\u0670' || c == '\u0640' ||
        c == '\u200C' || c == '\u200D';

    private static RunKind KindOf(char c) =>
        IsDigit(c) ? RunKind.Number
        : IsUrduLetter(c) ? RunKind.Urdu
        : RunKind.Latin;

    /// <summary>Agla run (number / Latin / Urdu) parho; khali jagah
    /// aur airaab chhor do. Wapas: run ka text aur nayi position.</summary>
    private static (RunKind Kind, string Text, int Next)? NextRun(
        string s, int i)
    {
        while (i < s.Length &&
               (char.IsWhiteSpace(s[i]) || IsIgnored(s[i])))
            i++;
        if (i >= s.Length) return null;
        var kind = KindOf(s[i]);
        var start = i;
        while (i < s.Length)
        {
            var c = s[i];
            if (IsIgnored(c)) { i++; continue; }
            if (char.IsWhiteSpace(c)) break;
            if (KindOf(c) != kind) break;
            i++;
        }
        return (kind, s[start..i], i);
    }

    private static int CompareNumberRuns(string a, string b)
    {
        // Natural order: pehle hindson ki tadaad (leading zero ke
        // baghair), phir hindsa-ba-hindsa. "2" < "10", "۰۲" = "2".
        var da = a.Where(IsDigit).Select(DigitValue).ToList();
        var db = b.Where(IsDigit).Select(DigitValue).ToList();
        while (da.Count > 1 && da[0] == 0) da.RemoveAt(0);
        while (db.Count > 1 && db[0] == 0) db.RemoveAt(0);
        if (da.Count != db.Count) return da.Count.CompareTo(db.Count);
        for (var i = 0; i < da.Count; i++)
            if (da[i] != db[i]) return da[i].CompareTo(db[i]);
        return 0;
    }

    private static int CompareUrduRuns(string a, string b)
    {
        var ra = a.Where(c => !IsIgnored(c))
            .Select(c => UrduRank.TryGetValue(c, out var r)
                ? r : 1000 + c).ToList();
        var rb = b.Where(c => !IsIgnored(c))
            .Select(c => UrduRank.TryGetValue(c, out var r)
                ? r : 1000 + c).ToList();
        var n = Math.Min(ra.Count, rb.Count);
        for (var i = 0; i < n; i++)
            if (ra[i] != rb[i]) return ra[i].CompareTo(rb[i]);
        return ra.Count.CompareTo(rb.Count);
    }

    private static int CompareLatinRuns(string a, string b)
    {
        var c = Latin.Compare(a, b,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
        return c != 0 ? Math.Sign(c) : 0;
    }

    public static int Compare(string? x, string? y)
    {
        var a = (x ?? "").Trim();
        var b = (y ?? "").Trim();
        if (a.Length == 0 || b.Length == 0)
            return a.Length.CompareTo(b.Length);

        int ia = 0, ib = 0;
        while (true)
        {
            var ra = NextRun(a, ia);
            var rb = NextRun(b, ib);
            if (ra is null || rb is null)
            {
                if (ra is null && rb is null) break;
                return ra is null ? -1 : 1;
            }
            var (ka, ta, na) = ra.Value;
            var (kb, tb, nb) = rb.Value;
            if (ka != kb) return ka.CompareTo(kb);
            var c = ka switch
            {
                RunKind.Number => CompareNumberRuns(ta, tb),
                RunKind.Urdu => CompareUrduRuns(ta, tb),
                _ => CompareLatinRuns(ta, tb),
            };
            if (c != 0) return c;
            ia = na;
            ib = nb;
        }
        // Barabar parhna: case/airaab ka farq aakhir mein, taake
        // tartib hamesha ek jaisi (stable) rahe.
        return string.Compare(a, b, StringComparison.Ordinal);
    }
}

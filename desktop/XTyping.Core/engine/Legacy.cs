using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XTyping
{
    internal enum Alphabet { Auto, Unicode, Vni, Tcvn, Decomposed }
    internal static class Legacy
    {
        static readonly Dictionary<char, string> Vni = new Dictionary<char, string>();
        static readonly Dictionary<char, string> Abc = new Dictionary<char, string>();
        static readonly Dictionary<string, char> ReadVni, ReadAbc;
        public static readonly string[] Names = {
            "Tự nhận diện", "Unicode", "VNI Windows", "TCVN3 (ABC)", "Unicode tổ hợp"
        };

        // Rows use the same order as Telex.Forms. TCVN3 uses separate fonts for
        // accented uppercase glyphs. The ordinary lowercase font loses their case.
        static Legacy()
        {
            string[] abc = {
                "a¸µ¶·¹", "¨¾»¼½Æ", "©ÊÇÈÉË", "eÐÌÎÏÑ", "ªÕÒÓÔÖ", "iÝ×ØÜÞ",
                "oãßáâä", "«èåæçé", "¬íêëìî", "uóïñòô", "\u00adøõö÷ù", "yýúûüþ"
            };
            string[] vni = {
                "a aù aø aû aõ aï", "aê aé aè aú aü aë", "aâ aá aà aå aã aä",
                "e eù eø eû eõ eï", "eâ eá eà eå eã eä", "i í ì æ ó ò",
                "o où oø oû oõ oï", "oâ oá oà oå oã oä", "ô ôù ôø ôû ôõ ôï",
                "u uù uø uû uõ uï", "ö öù öø öû öõ öï", "y yù yø yû yõ î"
            };
            for (int i = 0; i < abc.Length; i++)
            {
                var pieces = vni[i].Split(' ');
                for (int tone = 0; tone < 6; tone++)
                {
                    char c = Telex.Forms[i][tone], upper = char.ToUpperInvariant(c);
                    if (c < 128) continue;
                    Vni[c] = pieces[tone];
                    Vni[upper] = pieces[tone].ToUpperInvariant();
                    Abc[c] = abc[i][tone].ToString();
                    if (tone > 0) Abc[upper] = Abc[c];
                }
            }
            Vni['đ'] = "ñ"; Vni['Đ'] = "Ñ";
            Abc['đ'] = "®"; Abc['Đ'] = "§";
            for (int i = 0; i < 6; ++i) Abc["ĂÂÊÔƠƯ"[i]] = "¡¢£¤¥¦"[i].ToString();
            ReadVni = Vni.ToDictionary(kv => kv.Value, kv => kv.Key);
            ReadAbc = Abc.Where(kv => !char.IsUpper(kv.Key) || "ĂÂÊÔƠƯĐ".Contains(kv.Key))
                         .ToDictionary(kv => kv.Value, kv => kv.Key);
        }

        public static Alphabet FontCode(string name)
        {
            string key = (name ?? "").Trim().TrimStart('@').ToLowerInvariant();
            if (key.StartsWith(".vn") || key.StartsWith("tcvn3")) return Alphabet.Tcvn;
            if (key.StartsWith("vni-") || key.StartsWith("vni ")) return Alphabet.Vni;
            return Alphabet.Unicode;
        }

        public static string Encode(string unicode, Alphabet dest)
        {
            if (dest == Alphabet.Decomposed) return unicode.Normalize(NormalizationForm.FormD);
            unicode = unicode.Normalize();
            if (dest != Alphabet.Vni && dest != Alphabet.Tcvn) return unicode;
            var table = dest == Alphabet.Vni ? Vni : Abc;
            var result = new StringBuilder();
            foreach (char c in unicode)
            {
                string mapped;
                if (table.TryGetValue(c, out mapped)) result.Append(mapped);
                else result.Append(c);
            }
            return result.ToString();
        }

        public static string Decode(string text, Alphabet source, bool caps = false)
        {
            if (source == Alphabet.Auto) return AutoRead(text, out _);
            if (source != Alphabet.Vni && source != Alphabet.Tcvn) return text.Normalize();
            var table = source == Alphabet.Vni ? ReadVni : ReadAbc;
            var result = new StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                char val;
                if (source == Alphabet.Vni && i + 1 < text.Length && table.TryGetValue(text.Substring(i, 2), out val))
                {
                    i++;
                    result.Append(val);
                }
                else if (table.TryGetValue(text[i].ToString(), out val)) result.Append(val);
                else result.Append(text[i]);
            }
            return source == Alphabet.Tcvn && caps ? result.ToString().ToUpperInvariant() : result.ToString();
        }

        static readonly Regex Pieces = new Regex(@"[\p{L}\p{M}\u00a1-\u00bf\u00d7\u00f7]+", RegexOptions.Compiled);
        static readonly Regex VniPair = new Regex(
            @"(?:[aeouyôö][ùøûõï]|[aeo][âáàåãä]|a[êéèúüë]|öô|[ñö])",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex AbcMark = new Regex(
            @"[\u00a1-\u00aeµ¶·¸¹»¼½¾ÆÇÈÉÊËÌÎÏÐÑÒÓÔÕÖ×ØÜÝÞß÷þ]", RegexOptions.Compiled);
        static readonly Regex VietMark = new Regex(@"[ĂăĐđĨĩŨũƠơƯư\u1ea0-\u1ef9\p{M}]", RegexOptions.Compiled);
        static Alphabet Guess(string word, Alphabet hint)
        {
            // "hoà", "khoá" and "ngoài" contain valid VNI pairs as well.
            // A valid Unicode syllable wins an ambiguous match. The user can
            // still select a specific source when the original is known.
            if (VietMark.IsMatch(word) || word.All(c => c < 128) || Telex.Valid(word)) return Alphabet.Unicode;
            bool v = VniPair.IsMatch(word), a = AbcMark.IsMatch(word);
            string fromV = Decode(word, Alphabet.Vni), fromA = Decode(word, Alphabet.Tcvn);
            bool validV = fromV != word && Telex.Valid(fromV);
            bool validA = fromA != word && Telex.Valid(fromA);
            if (v && validV) return Alphabet.Vni;
            if (a && validA) return Alphabet.Tcvn;
            if (hint == Alphabet.Vni && validV) return hint;
            if (hint == Alphabet.Tcvn && validA) return hint;
            // Avoid corrupting valid Unicode, foreign names, currency and punctuation.
            return Alphabet.Unicode;
        }

        public static string AutoRead(string text, out string detected)
        {
            int v = 0, a = 0, u = 0;
            foreach (Match m in Pieces.Matches(text))
            {
                if (m.Index > 32768) break;
                Alphabet kind = Guess(m.Value, Alphabet.Unicode);
                if (kind == Alphabet.Vni) v++;
                else if (kind == Alphabet.Tcvn) a++;
                else if (VietMark.IsMatch(m.Value)) u++;
            }
            Alphabet hint = v > a + u ? Alphabet.Vni : a > v + u ? Alphabet.Tcvn : Alphabet.Unicode;
            var kinds = new List<string>();
            if (v + a == 0 || u > 0) kinds.Add(text.IsNormalized() ? "Unicode" : "Unicode tổ hợp");
            if (v > 0) kinds.Add("VNI Windows");
            if (a > 0) kinds.Add("TCVN3");
            detected = string.Join(" + ", kinds);
            return Pieces.Replace(text, m => Decode(m.Value, Guess(m.Value, hint))).Normalize();
        }
    }
}

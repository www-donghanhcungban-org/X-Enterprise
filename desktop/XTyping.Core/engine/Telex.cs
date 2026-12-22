using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace XTyping
{
    // Parsing and language selection are intentionally independent. Replaying a small
    // token makes an edit/reversal independent of the order in which marks were typed.
    internal static class Telex
    {
        public const string Bases = "aăâeêioôơuưy";
        public static readonly string[] Forms = {
            "aáàảãạ", "ăắằẳẵặ", "âấầẩẫậ", "eéèẻẽẹ", "êếềểễệ", "iíìỉĩị",
            "oóòỏõọ", "ôốồổỗộ", "ơớờởỡợ", "uúùủũụ", "ưứừửữự", "yýỳỷỹỵ"
        };
        const string ToneKeys = "sfrxj";
        static readonly HashSet<string> Heads = Words("b c ch d đ g gh gi h k kh l m n ng ngh nh p ph qu r s t th tr v x");
        static readonly HashSet<string> Open = Words(
            "a ai ao au ay âu ây e eo ê êu i ia iu o oa oai oao oay oe oeo oi ô ôi ơ ơi " +
            "u ua uây uê ui uôi uơ uy uya uyu ư ưa ưi ưu ươi ươu y yêu iêu uêu");
        // The consonants that can close each rhyme. "ing", "ơng" or "êc" do not exist.
        static readonly Dictionary<string, HashSet<string>> Closed = (
            "a:c ch m n ng nh p t|ă:c m n ng p t|â:c m n ng p t|e:c m n ng p t|ê:ch m n nh p t|" +
            "i:ch m n nh p t|iê:c m n ng p t|o:c m n ng p t|oa:c ch m n ng nh p t|oă:c m n ng p t|" +
            "oe:c m n ng t|oo:c n ng|ô:c m n ng p t|ôô:c ng|ơ:m n p t|u:c m n ng p t|uă:c m n ng p t|" +
            "uâ:c n ng t|uê:ch n nh|uô:c m n ng t|uy:ch n nh p t|uyê:n t|ư:c m n ng t|ươ:c m n ng p t|" +
            "yê:m n ng t").Normalize().Split('|').ToDictionary(r => r.Split(':')[0], r => Words(r.Split(':')[1]));
        static readonly HashSet<string> Modern = Words("oa oe uy");

        public static HashSet<string> Words(string words) =>
            new HashSet<string>(words.Normalize().Split((char[])null, StringSplitOptions.RemoveEmptyEntries),
                                StringComparer.OrdinalIgnoreCase);
        static char Low(char c) => char.ToLowerInvariant(c);
        static char Like(char c, char pattern) => char.IsUpper(pattern) ? char.ToUpperInvariant(c) : c;
        // Any vowel, with or without marks.
        public static bool IsVowel(char c) => Forms.Any(forms => forms.IndexOf(Low(c)) >= 0);
        static bool Vowel(char c) => Bases.IndexOf(Low(c)) >= 0;
        static int LastVowel(StringBuilder b)
        {
            for (int i = b.Length - 1; i >= 0; --i) if (Vowel(b[i])) return i;
            return -1;
        }

        static int Head(string s)
        {
            // 'gi' itself is a syllable. In 'giếng' the i belongs to the rhyme, not in 'Giê'.
            if (s.Length >= 3 && Vowel(s[2]) &&
                (s.StartsWith("qu", StringComparison.Ordinal) ||
                 (s.StartsWith("gi", StringComparison.Ordinal) && (s[2] != 'ê' || s.Length == 3)))) return 2;
            int i = 0;
            while (i < s.Length && !Vowel(s[i])) ++i;
            return i;
        }

        public static bool Valid(string word)
        {
            string s = word.ToLowerInvariant();
            int tone = 0;
            var plain = new StringBuilder();
            foreach (char c in s)
            {
                char bare = c;
                foreach (string forms in Forms)
                {
                    int at = forms.IndexOf(c);
                    if (at <= 0) continue;
                    if (tone != 0) return false;
                    tone = at;
                    bare = forms[0];
                    break;
                }
                plain.Append(bare);
            }
            s = plain.ToString();
            int start = Head(s);
            if (start == s.Length) return false;
            string head = s.Substring(0, start);
            if (head != "" && !Heads.Contains(head)) return false;
            int end = start;
            while (end < s.Length && Vowel(s[end])) ++end;
            string core = s.Substring(start, end - start);
            string tail = s.Substring(end);
            bool front = "eêiy".IndexOf(core[0]) >= 0;
            if ((head == "c" || head == "ng") && front) return false;
            if ((head == "k" || head == "gh" || head == "ngh") && !front) return false;
            if (head == "g" && "eêy".IndexOf(core[0]) >= 0) return false;
            if (head == "qu" && "uư".IndexOf(core[0]) >= 0) return false;
            if (tail == "") return Open.Contains(core);
            // After qu the rhyme can be a bare y: quýt, Quỳnh, quỵch.
            bool quy = head == "qu" && core == "y" && (tail == "t" || tail == "nh" || tail == "ch");
            if (!quy && (!Closed.TryGetValue(core, out var tails) || !tails.Contains(tail))) return false;
            if ("cpt".IndexOf(tail[0]) >= 0 && tone != 1 && tone != 5) return false;
            return true;
        }

        static int TonePosition(string s, bool modern)
        {
            int first = Head(s), end = first;
            if (first == s.Length) return -1;
            // Loanwords written as one word (kilômét) take the tone on the last syllable.
            int last = s.Length - 1;
            while (last > first && !Vowel(s[last])) last--;
            while (last > first && Vowel(s[last - 1])) last--;
            if (last > first && !Vowel(s[last - 1]) && s.Take(last).Skip(first).Any(Vowel)) first = end = last;
            while (end < s.Length && Vowel(s[end])) ++end;
            string core = s.Substring(first, end - first);
            if (core.Length == 1) return first;
            if (core == "uyê") return end - 1;
            if (core == "ươ" || core == "uơ") return first + 1;
            if (core == "ưa" || core == "ua" || core == "ia" || core == "uya") return end - 2;
            if (core.Length >= 3) return first + 1;
            if (end < s.Length || (modern && Modern.Contains(core))) return end - 1;
            if ("âăôơê".IndexOf(core[1]) >= 0) return end - 1;
            return first;
        }

        static bool Horn(StringBuilder b)
        {
            int i = LastVowel(b);
            if (i < 0) return false;
            char v = Low(b[i]);
            if ((v == 'i' || v == 'y' || v == 'u') && i > 0 && "oơư".Contains(Low(b[i - 1])))
                v = Low(b[--i]);
            // cuuw, guiw: the horn belongs to the first vowel. After qu there is none to put it on.
            else if ((v == 'u' || v == 'i') && i > 0 && Low(b[i - 1]) == 'u' && !(i == 2 && Low(b[0]) == 'q'))
                v = Low(b[--i]);
            if (v == 'a' && i > 0 && Low(b[i - 1]) == 'u' && !(i == 2 && Low(b[0]) == 'q'))
            {
                --i;
                v = 'u';
            }
            if ((v == 'o' || v == 'ơ') && i > 0 && "uư".Contains(Low(b[i - 1])) &&
                !(i == 2 && Low(b[0]) == 'q'))
            {
                // Both uow and uwow give ươ, including delayed w after final consonants.
                if (v == 'ơ' && Low(b[i - 1]) == 'ư') return true;
                if (i + 1 < b.Length || v == 'ơ') b[i - 1] = Like('ư', b[i - 1]);
                b[i] = Like('ơ', b[i]);
                return true;
            }
            int pos = "aou".IndexOf(v);
            if (pos < 0) return false;
            b[i] = Like("ăơư"[pos], b[i]);
            return true;
        }

        static bool Unhorn(StringBuilder b)
        {
            bool changed = false;
            for (int i = b.Length - 1; i >= 0; --i)
            {
                int at = "ăơư".IndexOf(Low(b[i]));
                if (at >= 0) { b[i] = Like("aou"[at], b[i]); changed = true; }
                else if (changed || Vowel(b[i])) break;
            }
            return changed;
        }

        static bool Circumflex(StringBuilder b, char c)
        {
            int pos = "aeo".IndexOf(c);
            if (pos < 0) return false;
            for (int i = b.Length - 1; i >= 0; --i)
            {
                if (Low(b[i]) == c)
                {
                    // ao, oa, oai ... are real nuclei, not a doubled vowel.
                    if (i + 1 < b.Length && Vowel(b[i + 1]) &&
                        !(i + 2 == b.Length && "iyu".Contains(Low(b[i + 1])))) return false;
                    b[i] = Like("âêô"[pos], b[i]);
                    return true;
                }
                if (Vowel(b[i]) && !"iyu".Contains(Low(b[i]))) break;
            }
            return false;
        }

        public static string Accent(string plain, char mark, bool modern)
        {
            int at = TonePosition(plain,modern);
            if (at < 0) return plain;
            var chars = plain.ToCharArray();
            chars[at] = Forms[Bases.IndexOf(chars[at])][ToneKeys.IndexOf(mark) + 1];
            return new string(chars);
        }

        public static string Compose(string raw, bool modern = false)
        {
            int tone = 0;
            var b = new StringBuilder();
            char last = '\0';
            bool lone = false; // the previous w had no vowel and became ư by itself
            bool literal = false; // a doubled mark key cancelled the mark: the rest is plain text
            foreach (char key in raw)
            {
                char k = Low(key);
                bool repeated = k == last;
                last = k;
                if (literal) { b.Append(key); continue; }
                int t = ToneKeys.IndexOf(k) + 1;
                if (t > 0 && LastVowel(b) >= 0)
                {
                    if (tone == t) { tone = 0; literal = true; b.Append(key); }
                    else tone = t;
                    continue;
                }
                if (k == 'z' && tone != 0) { tone = 0; continue; }
                // Before any vowel dd may stand anywhere: HĐQT, QĐ. DVD has no doubled d.
                if (k == 'd' && LastVowel(b) < 0)
                {
                    int at = b.Length - 1;
                    if (repeated && Low(b[at]) == 'd') { b[at] = Like('đ', b[at]); continue; }
                    if (repeated && Low(b[at]) == 'đ') { b[at] = Like('d', b[at]); literal = true; }
                    b.Append(key);
                    continue;
                }
                // ww cancels only while the horned vowel is still last; in duongww
                // the second w stays harmless.
                if (k == 'w' && repeated && b.Length > 0 && "ăơư".IndexOf(Low(b[b.Length - 1])) >= 0)
                {
                    if (lone) b.Length--;
                    else Unhorn(b);
                    literal = true;
                    b.Append(key);
                    continue;
                }
                int circumflex = "ae".IndexOf(k);
                if (circumflex >= 0 && repeated && b.Length > 0 && Low(b[b.Length - 1]) == "âê"[circumflex])
                {
                    b[b.Length - 1] = Like(k, b[b.Length - 1]);
                    literal = true;
                    b.Append(key);
                    continue;
                }
                if (k == 'd' && b.Length > 0 && Low(b[0]) == 'd')
                {
                    b[0] = Like('đ', b[0]);
                    continue;
                }
                if (k == 'w')
                {
                    lone = !Horn(b);
                    if (lone) b.Append(Like('ư', key));
                    continue;
                }
                // A third o escapes the circumflex in boóc, xoong, voọc.
                if (k == 'o' && b.Length >= 2 && Low(b[b.Length - 1]) == 'o' && Low(b[b.Length - 2]) == 'o')
                {
                    b[b.Length - 2] = Like('ô', b[b.Length - 2]);
                    b[b.Length - 1] = Like('ô', b[b.Length - 1]);
                    continue;
                }
                if (k == 'o' && b.Length > 0 && Low(b[b.Length - 1]) == 'ô')
                {
                    b[b.Length - 1] = Like('o', b[b.Length - 1]);
                    b.Append(key);
                    continue;
                }
                if (Circumflex(b, k)) continue;
                b.Append(key);
            }
            string bare = b.ToString().ToLowerInvariant();
            // Open uơ (huơ, thuở) contrasts with closed ươ (hương, thường).
            if (bare == "thươ" && tone == 3) b[2] = Like('u', b[2]);
            int pair = bare.IndexOf("uơ", StringComparison.Ordinal);
            if (pair >= 0 && pair + 2 < bare.Length && !(pair == 1 && bare[0] == 'q'))
                b[pair] = Like('ư', b[pair]);
            // One w after the u is enough: nguwoif, dduwocj. "ưo" does not exist.
            int half = bare.IndexOf("ưo", StringComparison.Ordinal);
            if (half >= 0 && half + 2 < bare.Length) b[half + 1] = Like('ơ', b[half + 1]);
            // Closed uă (khuắng) contrasts with open ưa (chưa).
            if (bare.EndsWith("ưang", StringComparison.Ordinal) || bare.EndsWith("ưan", StringComparison.Ordinal))
            {
                int i = bare.LastIndexOf('ư');
                b[i] = Like('u', b[i]);
                b[i + 1] = Like('ă', b[i + 1]);
            }
            if (tone > 0)
            {
                int at = TonePosition(b.ToString().ToLowerInvariant(), modern);
                if (at >= 0) b[at] = Like(Forms[Bases.IndexOf(Low(b[at]))][tone], b[at]);
            }
            return b.ToString();
        }
    }
}

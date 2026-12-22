using System;
using System.Collections.Generic;
using System.Linq;

namespace XTyping
{
    // Which word was meant? Every word one slip away is weighed: how likely the slip is,
    // times how often the word is used, alone and after the word before it.
    internal sealed partial class Bilingual
    {
        // Syllables in use, most frequent first.
        internal static IEnumerable<string> Known => Lexicon.Words.Where(Lexicon.Means);

        // -4 ln(probability) of each kind of slip, fitted to misspellings people made.
        internal enum Slip { Bounce, Swap, Tone, NoTone, NoMark, NoLetter, Near, Far, Extra, NearExtra, Rule, Region, HookTilde, StopTone }
        internal static readonly double[] Cost = { 18, 18, 24, 18, 10, 20, 29, 32, 27, 24, 12, 14, 12, 11 };
        // The highest total that is still believed: with a mark on a letter, with a tone typed by f or j,
        // and with only s, r or x, which end many English words.
        internal static readonly double[] Limit = { 25, 25, 20 };
        // Keys that no English word or name looks like are believed more easily.
        internal static double Strange = 0.4;
        // How much better the correction must be than a rare word that is spelled correctly.
        internal static double Sure = 14;
        internal static double Rare = 48;

        const string ToneKeys = "sfrxj";
        internal struct Guess { public string Text; public Slip Kind; }
        static Guess Made(string text, Slip kind) => new Guess { Text = text, Kind = kind };
        // Keys one slip away from these.
        static IEnumerable<Guess> Slips(string low)
        {
            // A key held or bounced: khoonggg. Telex pairs stay pairs.
            var squeezed = new System.Text.StringBuilder();
            foreach (char c in low)
            {
                int keep = "aeod".IndexOf(c) >= 0 ? 2 : 1;
                if (squeezed.Length < keep || squeezed[squeezed.Length - 1] != c ||
                    (keep == 2 && squeezed[squeezed.Length - 2] != c)) squeezed.Append(c);
            }
            if (squeezed.Length != low.Length) yield return Made(squeezed.ToString(), Slip.Bounce);
            for (int i = 0; i <= low.Length; i++)
            {
                // A key that was missed. z would only strip the tone.
                for (char c = 'a'; c < 'z'; c++)
                    if (c != 'f' && c != 'j' && c != 'w' || i > 0)
                        yield return Made(low.Insert(i, c.ToString()), ToneKeys.IndexOf(c) >= 0 && i > 0 ? Slip.NoTone :
                            c == 'w' || "aeod".IndexOf(c) >= 0 && low.IndexOf(c) >= 0 ? Slip.NoMark : Slip.NoLetter);
                if (i == low.Length) break;
                bool doubled = (i > 0 && low[i - 1] == low[i]) || (i + 1 < low.Length && low[i + 1] == low[i]);
                bool brushed = (i > 0 && Adjacent(low[i - 1], low[i])) || (i + 1 < low.Length && Adjacent(low[i + 1], low[i]));
                yield return Made(low.Remove(i, 1), doubled ? Slip.Bounce : brushed ? Slip.NearExtra : Slip.Extra);
                if (i + 1 < low.Length && low[i] != low[i + 1])
                    yield return Made(low.Substring(0, i) + low[i + 1] + low[i] + low.Substring(i + 2), Slip.Swap);
                for (char c = 'a'; c < 'z'; c++)
                    if (c != low[i])
                        yield return Made(low.Substring(0, i) + c + low.Substring(i + 1),
                            i > 0 && ToneKeys.IndexOf(c) >= 0 && ToneKeys.IndexOf(low[i]) >= 0 ? "rx".IndexOf(c) >= 0 && "rx".IndexOf(low[i]) >= 0 ? Slip.HookTilde : Slip.Tone :
                            Adjacent(low[i], c) ? Slip.Near : Slip.Far);
            }
        }

        // Sounds that some regions do not tell apart, and spellings that depend on the next vowel.
        static readonly string[] Heads = { "tr ch", "ch tr", "s x", "x s", "gi d", "d gi", "gi r", "r gi", "d r", "r d", "l n", "n l", "d v", "v d" };
        static readonly string[] Tails = { "n ng", "ng n", "t c", "c t", "n nh", "nh n", "ch t", "t ch" };
        static IEnumerable<Guess> Confused(string word)
        {
            string plain = Untone(word), tone = "";
            foreach (char mark in ToneKeys) if (plain != word && Telex.Accent(plain, mark, false) == word) tone = mark.ToString();
            if (plain != word && tone == "") yield break;
            int at = 0;
            while (at < plain.Length && !Telex.IsVowel(plain[at])) at++;
            if (at == plain.Length) yield break;
            string head = plain.Substring(0, at), rest = plain.Substring(at);
            if (head == "g" && rest.Length > 1 && rest[0] == 'i' && Telex.IsVowel(rest[1])) { head = "gi"; rest = rest.Substring(1); }
            string Toned(string text) => tone == "" ? text : Telex.Accent(text, tone[0], false);
            bool front = "eêiy".IndexOf(rest[0]) >= 0;
            string proper = head == "c" && front ? "k" : head == "k" && !front ? "c" : head == "ng" && front ? "ngh" : head == "ngh" && !front ? "ng" :
                head == "g" && (rest[0] == 'e' || rest[0] == 'ê') ? "gh" : head == "gh" && !front ? "g" : null;
            if (proper != null) yield return Made(Toned(proper + rest), Slip.Rule);
            foreach (string pair in Heads)
            {
                string[] p = pair.Split(' ');
                if (p[0] == head) yield return Made(Toned(p[1] + rest), Slip.Region);
            }
            foreach (string pair in Tails)
            {
                string[] p = pair.Split(' ');
                string tail = rest.TrimStart("aăâeêioôơuưy".ToCharArray());
                if (tail == p[0]) yield return Made(Toned(head + rest.Substring(0, rest.Length - tail.Length) + p[1]), Slip.Region);
            }
        }

        // The best word for these keys, in the older tone placement, and its total score.
        string Likely(string low, string word, string before, out double best)
        {
            string found = null;
            best = double.MaxValue;
            foreach (Guess guess in Guesses(low, word))
            {
                double cost = Cost[(int)guess.Kind];
                if (cost >= best) continue;
                double total = cost + Lexicon.Score(guess.Text, before);
                if (total >= best) continue;
                best = total;
                found = guess.Text;
            }
            return found;
        }
        internal static IEnumerable<Guess> Guesses(string low, string word)
        {
            // hôp, biêt, đươc: with these endings a word cannot do without a tone, so it was forgotten.
            if (Untone(word) == word && "cpth".IndexOf(word[word.Length - 1]) >= 0 && (word[word.Length - 1] != 'h' || word.EndsWith("ch", StringComparison.Ordinal)))
                foreach (char mark in "sj")
                {
                    string toned = Telex.Accent(word, mark, false);
                    if (Lexicon.Means(toned)) yield return Made(toned, Slip.StopTone);
                }
            foreach (Guess guess in Nearby(low, word)) yield return guess;
        }
        static IEnumerable<Guess> Nearby(string low, string word) =>
            Slips(low).Where(s => !Apart.IsMatch(s.Text)).Select(s => Made(Telex.Compose(s.Text), s.Kind)).Concat(Confused(word))
                .Where(g => g.Text != word && Lexicon.Means(g.Text));
        string Written(string raw, string word) => MatchCase(raw, Modern ? Placed(word) : word);
        static string Placed(string word)
        {
            string plain = Untone(word);
            foreach (char mark in ToneKeys) if (plain != word && Telex.Accent(plain, mark, false) == word) return Telex.Accent(plain, mark, true);
            return word;
        }

        // A word that can be read but that nobody uses: triễn, nhửng.
        string Misspelled(string raw, string low, string before, double margin)
        {
            if (raw.Length < 3 || Mixed(raw, word: Telex.Compose(low)) || Apart.IsMatch(low)) return null;
            string word = Telex.Compose(low);
            double own = Lexicon.Score(word, before);
            if (Lexicon.Means(word) || Lexicon.Score(word) < Rare || Chat.Contains(word)) return null;
            // khẽ khàng, vành vạnh, lẻo khẻo: the second half of a doubled word need not mean anything.
            if (Echoes(before, word)) margin += Echo;
            string fix = Likely(low, word, before, out double total);
            return fix != null && total + Sure + margin < own ? Written(raw, fix) : null;
        }
        internal static double Echo = 10;
        static bool Echoes(string before, string word)
        {
            string a = Untone(before), b = Untone(word);
            int i = 0, j = 0;
            while (i < a.Length && !Telex.IsVowel(a[i])) i++;
            while (j < b.Length && !Telex.IsVowel(b[j])) j++;
            return a.Length > 0 && (j > 0 && a.Substring(0, i) == b.Substring(0, j) || a.Substring(i) == b.Substring(j) && b.Length - j > 1);
        }
        static bool Closed(string low, string composed) =>
            // f, j and z never start a Vietnamese word: treat it as a name or foreign.
            "fjz".IndexOf(low[0]) >= 0 || Apart.IsMatch(low) ||
            // tieengss, dddang and hocjj bounced; bass and carr are English doublings.
            Escaped(low) && IsAscii(composed) && new[] { "ss", "rr" }.Any(low.Contains);
        // Whether Correct would look for a better word at all.
        internal bool Open(string low)
        {
            string word = Telex.Compose(low);
            return word != low && word.Length > 1 && word.Any(Telex.IsVowel) && !Loans.Contains(word) && !Closed(low, word) && !Slang(low, word) &&
                !Untone(word).EndsWith("ơng", StringComparison.Ordinal);
        }
        // Acronyms and camelCase identifiers are deliberate; ĐƯỜG, with a tone and marks, is a word.
        static bool Mixed(string raw, string word) => raw.Skip(1).Any(char.IsUpper) &&
            !(raw.Length > 4 && raw.All(char.IsUpper) && Untone(word) != word && Evidence(raw.ToLowerInvariant(), word) == 0);

        internal static int Evidence(string low, string composed) =>
            Untone(composed).IndexOfAny("ăâêôơưđ".ToCharArray()) >= 0 ? 0 :
            Untone(composed) != composed && low.IndexOfAny(new[] { 'f', 'j' }, 1) > 0 ? 1 : 2;

        // A word that cannot be Vietnamese as it is: đườg, nghành, biêt.
        string Repaired(string raw, string low, string composed, string before, double margin)
        {
            if (raw.Length < 3 || Mixed(raw, composed) || Closed(low, composed)) return null;
            // s, r and x end many English syllables; ê, ư, đ or a tone typed with f or j do not.
            string fix = Likely(low, Telex.Compose(low), before, out double total);
            return fix != null && total < Limit[Evidence(low, composed)] + Strange * Strangeness(low) - margin ? Written(raw, fix) : null;
        }
    }
}

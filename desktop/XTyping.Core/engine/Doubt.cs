using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XTyping
{
    // A word that needs a second look, and what else it could be, best first.
    internal sealed class Suspect
    {
        public int Index;
        // Where the word stands in the text.
        public int Start, Length;
        public string Word;
        public string[] Options;
        // How much better the best option fits between its neighbours. Infinite when no dictionary has the word.
        public double Margin;
        // Never seen next to either neighbour, while its twin with hỏi for ngã, or ngã for hỏi, is a word too.
        public bool Lonely;
    }

    // Decides, on this computer, whether a sentence is worth asking about at all. Nothing is sent
    // anywhere from here. A word is suspect when Vietnamese does not have it, or when a word that
    // is easily confused with it fits its neighbours far better: "sử dung" for "sử dụng".
    internal sealed partial class Bilingual
    {
        const double Clear = 10;
        internal static double Doubtful = Clear;
        // Hỏi and ngã sound alike to many, and rare pairs of words are in no list: "đang sữa nhà". Such a
        // word is asked about from here on, although the numbers alone would keep it.
        const double Uneasy = -10;
        const int Offered = 6;

        // Every word with the same letters once the marks are gone: dung, dùng, đúng, dụng, dưng.
        static readonly Lazy<ILookup<string, string>> Bare = new Lazy<ILookup<string, string>>(() =>
            Known.ToLookup(Skeleton));
        internal static string Skeleton(string word)
        {
            var bare = new StringBuilder(word.Length);
            foreach (char c in Untone(word))
            {
                int at = "ăâêôơưđ".IndexOf(c);
                bare.Append(at < 0 ? c : "aaeooud"[at]);
            }
            return bare.ToString();
        }
        // What the model is asked about a suspect: the word as it stands first, then what it may be.
        internal Question Ask(string text, Suspect s)
        {
            string word = text.Substring(s.Start, s.Length).Normalize();
            return new Question { Start = s.Start, Length = s.Length, Options = new[] { word }
                .Concat(s.Options.Select(o => MatchCase(word, Modern ? Placed(o) : o))).Distinct().ToArray() };
        }
        // The same word with the other of the two tones that most speakers do not tell apart.
        static string Turned(string word)
        {
            string plain = Untone(word);
            foreach (bool modern in new[] { false, true })
            {
                if (Telex.Accent(plain, 'r', modern) == word) return Telex.Accent(plain, 'x', modern);
                if (Telex.Accent(plain, 'x', modern) == word) return Telex.Accent(plain, 'r', modern);
            }
            return null;
        }
        // Lists and scores know one place for the tone mark: hòa, not hoà.
        internal static string Older(string word)
        {
            if (Lexicon.Has(word)) return word;
            string plain = Untone(word);
            if (plain != word)
                foreach (char mark in ToneKeys)
                    if (Telex.Accent(plain, mark, true) == word) return Telex.Accent(plain, mark, false);
            return word;
        }
        // What was missed when two words differ only in marks.
        const double Unmarked = 14;

        // The words that this one is easily confused with, and how unlikely each slip is.
        readonly ConcurrentDictionary<string, KeyValuePair<string, double>[]> lookalikes = new ConcurrentDictionary<string, KeyValuePair<string, double>[]>(StringComparer.Ordinal);
        KeyValuePair<string, double>[] Lookalikes(string word) => lookalikes.GetOrAdd(word, w =>
        {
            var costs = new Dictionary<string, double>(StringComparer.Ordinal);
            void Offer(string text, double cost)
            {
                if (text != w && (!costs.TryGetValue(text, out double best) || cost < best)) costs[text] = cost;
            }
            foreach (string twin in Bare.Value[Skeleton(w)]) Offer(twin, Unmarked);
            string keys = Spell(w);
            if (keys != null)
                foreach (Guess guess in Guesses(keys.ToLowerInvariant(), w)) Offer(guess.Text, Cost[(int)guess.Kind]);
            return costs.ToArray();
        });

        // Numbers, addresses, paths and names of files: anything between two spaces with a digit, a dot
        // inside or one of the characters that only those have. They say nothing about spelling.
        static readonly Regex Runs = new Regex(@"\S+", RegexOptions.Compiled);
        static readonly Regex Private = new Regex(@"[\p{N}@/\\_=&%#~+\u200B-\u200F\u2060\uFEFF]|[\p{L}\p{M}]\.[\p{L}]", RegexOptions.Compiled);
        static readonly Regex Pieces = new Regex(@"\p{L}[\p{L}\p{M}]*", RegexOptions.Compiled);
        static readonly Regex Dotted = new Regex(@"[\p{L}\p{M}]\.\z", RegexOptions.Compiled);
        internal static bool Hides(string run) => Private.IsMatch(run);
        // Whether such a run goes on when the next letter is typed.
        internal static bool Joined(string run) => Private.IsMatch(run) || Dotted.IsMatch(run);
        // The same text with these blotted out, letter by letter.
        internal static string Mask(string text) => Runs.Replace(text, m =>
        {
            if (!Private.IsMatch(m.Value)) return m.Value;
            int end = m.Length;
            while (end > 0 && ".,;:!?)]}\"'”’»…".IndexOf(m.Value[end - 1]) >= 0) end--;
            return new string('#', end) + m.Value.Substring(end);
        });

        // Everything suspect in a text. masked is what may leave this computer.
        internal List<Suspect> Suspects(string text, out string masked)
        {
            masked = Mask(text);
            var words = new List<string>();
            var places = new List<Match>();
            int end = 0;
            foreach (Match m in Pieces.Matches(masked))
            {
                if (words.Count > 0 && masked.Substring(end, m.Index - end).Any(c => c != ' ')) { words.Add(null); places.Add(null); }
                words.Add(m.Value.Normalize());
                places.Add(m);
                end = m.Index + m.Length;
            }
            List<Suspect> found = Suspects(words);
            foreach (Suspect s in found)
            {
                s.Start = places[s.Index].Index;
                s.Length = places[s.Index].Length;
            }
            return found;
        }

        // written: the words of a text as they stand; null where punctuation or something that is
        // not a word comes between them.
        internal List<Suspect> Suspects(IList<string> written)
        {
            var found = new List<Suspect>();
            string[] words = written.Select(w => w == null ? null : Older(w.ToLowerInvariant())).ToArray();
            // A sentence typed without any marks is a choice, not a mistake.
            if (!words.Any(w => w != null && w.Any(c => c > 127))) return found;
            for (int i = 0; i < words.Length; i++)
            {
                string word = words[i];
                if (word == null || word.Length < 2 || word.Length > 7 || custom.ContainsKey(word) || chosen.Contains(word) || IsForeign(word) ||
                    Shared.Contains(word) || Loans.Contains(word) || !word.Any(Telex.IsVowel)) continue;
                // A capital inside a sentence belongs to a name: anh Dung, sông Đuống.
                if (char.IsUpper(written[i][0]) && i > 0 && words[i - 1] != null) continue;
                bool known = Lexicon.Means(word);
                if (!known && Spell(word) is string keys && Slang(keys, word)) continue;
                string before = i > 0 ? words[i - 1] ?? "" : "", after = i + 1 < words.Length ? words[i + 1] ?? "" : "";
                double Fit(string w) => Lexicon.Score(w, before) + (after == "" ? 0 : Lexicon.Score(after, w));
                double own = known ? Fit(word) : double.PositiveInfinity;
                var ranked = Lookalikes(word).Select(t => new KeyValuePair<string, double>(t.Key, t.Value + Fit(t.Key)))
                    .OrderBy(o => o.Value).Take(Offered).ToArray();
                if (ranked.Length == 0) continue;
                double margin = own - ranked[0].Value;
                string twin = known && !Lexicon.Follows(before, word) && !Lexicon.Follows(word, after) ? Turned(word) : null;
                // Where the numbers are clear, the best word comes first and not the twin.
                bool lonely = twin != null && margin < Clear && Lexicon.Means(twin);
                if (lonely) ranked = new[] { new KeyValuePair<string, double>(twin, 0) }.Concat(ranked.Where(o => o.Key != twin)).Take(Offered).ToArray();
                if (margin >= Doubtful || lonely && margin >= Uneasy) found.Add(new Suspect { Index = i, Word = word, Margin = margin, Lonely = lonely, Options = ranked.Select(o => o.Key).ToArray() });
            }
            return found;
        }
    }
}

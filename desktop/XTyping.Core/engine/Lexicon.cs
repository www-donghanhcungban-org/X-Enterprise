using System;
using System.Collections.Generic;
using System.IO;

namespace XTyping
{
    // How often each syllable is used, alone and after another one. Scores are
    // -4 ln(probability): small is frequent, and adding scores multiplies probabilities.
    internal static class Lexicon
    {
        public const double Unknown = 72;
        static readonly Dictionary<string, int> scores = new Dictionary<string, int>(StringComparer.Ordinal);
        static readonly HashSet<string> unlisted = new HashSet<string>(StringComparer.Ordinal);
        // The rest of the line, read only when it is needed.
        static readonly Dictionary<string, string> followers = new Dictionary<string, string>(StringComparer.Ordinal);
        static Lexicon()
        {
            using (var stream = typeof(Lexicon).Assembly.GetManifestResourceStream("XTyping.syllables.txt"))
            using (var reader = new StreamReader(stream))
                for (string line; (line = reader.ReadLine()) != null; )
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    string[] parts = line.Split(new[] { ' ' }, 3);
                    if (parts[0][parts[0].Length - 1] == '?')
                    {
                        parts[0] = parts[0].Substring(0, parts[0].Length - 1);
                        unlisted.Add(parts[0]);
                    }
                    scores[parts[0]] = int.Parse(parts[1]);
                    if (parts.Length > 2) followers[parts[0]] = " " + parts[2];
                }
        }
        public static IEnumerable<string> Words => scores.Keys;
        public static bool Has(string word) => scores.ContainsKey(word);
        // In the dictionary, so it means something however rare it is.
        public static bool Means(string word) => scores.ContainsKey(word) && !unlisted.Contains(word);
        public static double Score(string word) => scores.TryGetValue(word, out int score) ? score : Unknown;
        // The score of a word when the one before it is known.
        public static double Score(string word, string before)
        {
            double alone = Score(word);
            if (alone == Unknown) return alone;
            int pair = Pair(before, word);
            if (pair < 0) return followers.ContainsKey(before) ? alone - 4 * Math.Log(0.4) : alone;
            return -4 * Math.Log(0.4 * Math.Exp(-alone / 4) + 0.6 * Math.Exp(-pair / 4.0));
        }
        // Whether the two are often seen together: bánh tét, bọ chét.
        public static bool Follows(string before, string word) => Pair(before, word) >= 0;
        static int Pair(string before, string word)
        {
            if (!followers.TryGetValue(before, out string line)) return -1;
            int at = line.IndexOf(" " + word, StringComparison.Ordinal);
            while (at >= 0 && !char.IsDigit(line[at + 1 + word.Length])) at = line.IndexOf(" " + word, at + 1, StringComparison.Ordinal);
            if (at < 0) return -1;
            int score = 0;
            for (int i = at + 1 + word.Length; i < line.Length && char.IsDigit(line[i]); i++) score = score * 10 + line[i] - '0';
            return score;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace XTyping
{
    internal sealed partial class Bilingual
    {
        static readonly Regex Tokens = new Regex(
            @"(?:\b(?:https?://|www\.)\S+)|(?:[\w.+%-]+@[\w.-]+)|(?:\b[\w-]+(?:\.[\w-]+)+\b)|(?:\b\w*[\d_]\w*\b)|(?:\p{L}[\p{L}\p{M}]*)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Ascii = new Regex("^[a-zA-Z]+$", RegexOptions.Compiled);
        // Replaced as a whole: the keyboard hook reads it from its own thread.
        volatile Dictionary<string, string> custom = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // Off means every key passes through untouched.
        public bool Vietnamese { get; set; } = true;
        public bool AutoCorrect { get; set; } = true;
        public bool Modern { get; set; }
        // Capital letter at the start of a line and of a sentence.
        public bool Capitals { get; set; } = true;
        public static bool IsLatin(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

        // Each entry is explicit; no keyboard history is written or learned.
        public void SetRules(string rules)
        {
            var pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string entry in rules.Split('\n'))
            {
                string line = entry.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                string[] pair = line.Split('=');
                string key = pair[0].Trim();
                string value = pair.Length == 2 ? pair[1].Trim().Normalize() : key;
                if (pair.Length > 2 || !Ascii.IsMatch(key) || key.Length > 24 ||
                    !Regex.IsMatch(value, @"^\p{L}{1,24}$"))
                    throw new FormatException("Kiểm tra dòng “" + line + "”. Nhập một từ hoặc phím=từ.");
                pending[key] = value;
            }
            custom = pending;
        }
        public string Matching(string raw) => MatchCase(raw, Telex.Compose(raw.ToLowerInvariant(), Modern));
        static string MatchCase(string source, string value)
        {
            if (source == source.ToUpperInvariant()) return value.ToUpperInvariant();
            if (char.IsUpper(source[0])) return char.ToUpperInvariant(value[0]) + value.Substring(1);
            return value;
        }
        // Keys that are a word in both languages.
        public bool Ambiguous(string raw, out bool late)
        {
            late = false;
            if (!Shared.Contains(raw) || custom.ContainsKey(raw)) return false;
            string low = raw.ToLowerInvariant();
            late = Spell(Telex.Compose(low)) != low;
            return true;
        }
        public bool IsRule(string keys) => custom.ContainsKey(keys);
        public string Choose(string raw)
        {
            if (raw.Length == 0 || raw.Length > 24) return raw;
            string value;
            if (custom.TryGetValue(raw, out value))
                return value.Equals(raw, StringComparison.OrdinalIgnoreCase) ? raw : MatchCase(raw, value);
            if (IsForeign(raw)) return raw;
            // The one name in wide use that joins two syllables into a different one (Giếu).
            if (raw.Equals("gieesu", StringComparison.OrdinalIgnoreCase)) return MatchCase(raw, "giêsu");
            // Two vowels of two syllables, not a tone: ôxi, ôxy.
            if (raw.Equals("ooxi", StringComparison.OrdinalIgnoreCase)) return MatchCase(raw, "ôxi");
            if (raw.Equals("ooxy", StringComparison.OrdinalIgnoreCase)) return MatchCase(raw, "ôxy");
            return Telex.Compose(raw, Modern);
        }
        // Keys that make Choose show exactly this word, or null. Lets a finished
        // word be picked up again so that marks can still be added to it.
        public string Spell(string word)
        {
            var keys = new StringBuilder();
            string tone = "";
            foreach (char c in word)
            {
                char low = char.ToLowerInvariant(c), bare = low;
                foreach (string forms in Telex.Forms)
                {
                    int at = forms.IndexOf(low);
                    if (at < 0) continue;
                    bare = forms[0];
                    if (at > 0) tone = "sfrxj".Substring(at - 1, 1);
                    break;
                }
                int marked = "ăâêôơưđ".IndexOf(bare);
                string pair = marked < 0 ? bare.ToString() : new[] { "aw", "aa", "ee", "oo", "ow", "uw", "dd" }[marked];
                keys.Append(char.IsUpper(c) ? pair.ToUpperInvariant() : pair);
            }
            if (word.Length > 1 && word == word.ToUpperInvariant()) tone = tone.ToUpperInvariant();
            // A literal oo (xoong) is typed as ooo, and a foreign word as itself.
            // Són and sôn: "sons" and "soon" are English, "sosn" and "sono" are not.
            string plain = keys.ToString(), late = Regex.Replace(plain, "aa|ee|oo", m => m.Value.Substring(1), RegexOptions.IgnoreCase);
            Match pair2 = Regex.Match(plain, "aa|ee|oo", RegexOptions.IgnoreCase);
            foreach (string raw in new[] { plain + tone, Regex.Replace(plain, "oo", "ooo", RegexOptions.IgnoreCase) + tone, word,
                Regex.Replace(plain, "([aeiouyw]+)([^aeiouyw]+)$", m => m.Groups[1].Value + tone + m.Groups[2].Value, RegexOptions.IgnoreCase),
                late + (pair2.Success ? pair2.Value.Substring(1) : "") + tone })
                if (raw.Length <= 24 && Ascii.IsMatch(raw) && Reads(raw, word)) return raw;
            return null;
        }
        // Either tone placement (hòa, hoà) counts as the same word.
        public bool Reads(string keys, string word) => Choose(keys) == word ||
            !custom.ContainsKey(keys) && !IsForeign(keys) && Telex.Compose(keys, !Modern) == word;
        // Pasted text is read as Telex, word by word.
        public string Repair(string input) => Tokens.Replace(input.Normalize(), m =>
            Ascii.IsMatch(m.Value) && (custom.ContainsKey(m.Value) || !Telex.Valid(m.Value))
                ? Correct(m.Value, name: char.IsUpper(m.Value[0])) ?? Choose(m.Value) : m.Value);
    }

    internal sealed class Edit
    {
        public int Remove;
        public string Insert;
        public static Edit Between(string previous, string next)
        {
            int keep = 0;
            while (keep < previous.Length && keep < next.Length && previous[keep] == next[keep]) keep++;
            return new Edit { Remove = previous.Length - keep, Insert = next.Substring(keep) };
        }
    }

    // Shared by the in-app editor and the Windows input adapter.
    internal sealed class Session
    {
        struct Past
        {
            public string Raw, Shown, Text; // Text is Shown in Unicode
            public Alphabet Code;
            public int Gap; // separators typed after the word
            public Context Before; // what was known before this word
        }
        readonly Bilingual engine;
        readonly List<Past> past = new List<Past>();
        Context context = new Context();
        string raw = "", shown = "", screen = ""; // screen is shown in Unicode
        bool alternate, passthrough, resumed;
        bool plain; // what is left of an English word after Backspace: no marks until it is gone
        bool raised; // the first letter became a capital by itself
        bool recased; // Lower changed raw but not yet the screen
        bool verbatim = true; // raw is really what the user typed, not keys found by Spell
        // The last automatic correction, so one Backspace can take it back.
        string typed, corrected;
        Past undone; // the word before that correction
        bool kept; // the user took a correction back: leave the word alone
        Alphabet alphabet;
        public Session(Bilingual engine) { this.engine = engine; }
        public bool Active => raw.Length > 0;
        public bool Literally => passthrough;
        // Whether the text before the caret was typed here.
        public bool Remembers => past.Count > 0;
        // Anything that may move the caret forgets the finished words too.
        public void Reset(bool literalUntilSpace = false)
        {
            Clear();
            past.Clear();
            context.Forget();
            passthrough = literalUntilSpace;
        }
        void Clear()
        {
            raw = shown = screen = "";
            alternate = resumed = recased = plain = raised = kept = false;
            verbatim = true;
            typed = corrected = null;
        }
        // Continue a word that is already on screen, such as one clicked in the editor.
        public bool Adopt(string word, char next)
        {
            string keys = engine.Spell(word);
            if (keys == null) return false;
            string result = engine.Choose(keys + next);
            if (result == word + next || !Telex.Valid(result)) return false;
            Reset();
            raw = keys;
            shown = screen = word;
            alphabet = Alphabet.Unicode;
            resumed = true;
            verbatim = keys == word;
            return true;
        }
        // The key itself removes a separator; once they are all gone the word
        // before them is composing again.
        void Reopen()
        {
            if (past.Count == 0) return;
            Past last = past[past.Count - 1];
            if (--last.Gap > 0) { past[past.Count - 1] = last; return; }
            past.RemoveAt(past.Count - 1);
            Restore(last);
        }
        void Restore(Past last)
        {
            raw = last.Raw;
            shown = last.Shown;
            screen = last.Text;
            alphabet = last.Code;
            context = last.Before;
            resumed = true;
            verbatim = raw == screen;
        }
        // Backspace left letters of a word that can no longer be composed.
        public bool Stranded { get; private set; }
        // Backspace always removes the last letter on screen, never a mark alone.
        // Null lets the application delete it itself.
        Edit Erase()
        {
            string target = screen.Substring(0, screen.Length - 1);
            kept = false;
            string next = Legacy.Encode(target, alphabet);
            // One character may be two code units (VNI), so the key alone is not enough then.
            Edit changes = Edit.Between(shown, next);
            string keys = target.Length == 0 ? null : Shorter(target);
            if (target.Length == 0) Clear();
            else if (keys == null && screen == raw)
            {
                raw = target;
                plain = true;
            }
            else
            {
                if (keys == null)
                {
                    keys = engine.Spell(target);
                    verbatim = keys == target;
                }
                if (keys == null)
                {
                    Reset();
                    Stranded = true;
                }
                else
                {
                    raw = keys;
                    plain = false;
                }
            }
            if (Active)
            {
                shown = next;
                screen = target;
                alternate = false;
            }
            return changes.Remove == 1 && changes.Insert.Length == 0 ? null : changes;
        }
        // What was typed, without the keys of the last letter: the word can then still
        // turn out to be English, and a cancelled mark stays cancelled.
        string Shorter(string target)
        {
            for (int drop = 1; drop <= 3 && drop < raw.Length; drop++)
                for (int i = raw.Length - drop; i >= 0; i--)
                {
                    string keys = raw.Remove(i, drop);
                    if (engine.Reads(keys, target)) return keys;
                }
            return null;
        }
        void Remember(string keys, string word, string unicode, Context before)
        {
            // A dictionary abbreviation must not come back over the word it became.
            if (engine.IsRule(keys) || engine.Choose(keys) != unicode) keys = engine.Spell(unicode);
            if (keys == null) { past.Clear(); return; }
            if (past.Count == 16) past.RemoveAt(0);
            past.Add(new Past { Raw = keys, Shown = word, Text = unicode, Code = alphabet, Gap = 1, Before = before });
        }
        string Result()
        {
            if (!plain && !alternate && context.English == 0 && engine.Paired(raw, context.Previous)) return engine.Matching(raw);
            string best = plain || engine.Ambiguous(raw, out bool late) && context.Reads(raw, late) ? raw : engine.Choose(raw);
            return !alternate ? best : best == raw ? Telex.Compose(raw, engine.Modern) : raw;
        }
        Edit Update()
        {
            screen = Result();
            string next = Legacy.Encode(screen, alphabet);
            Edit changes = Edit.Between(shown, next);
            shown = next;
            return changes;
        }
        public Edit Letter(char c, Alphabet target, bool capital = false)
        {
            if (passthrough) return null;
            if (!Active)
            {
                alphabet = target;
                raised = capital;
            }
            typed = corrected = null;
            kept = false;
            if (raw.Length >= 24)
            {
                Edit undo = Literal();
                undo.Insert += c;
                return undo;
            }
            raw += c;
            alternate = false;
            return Update();
        }
        public Edit Backspace()
        {
            Stranded = false;
            if (!Active)
            {
                if (corrected != null)
                {
                    Edit undo = Edit.Between(corrected, typed);
                    typed = corrected = null;
                    if (past.Count > 0) past.RemoveAt(past.Count - 1);
                    Restore(undone);
                    kept = true;
                    return undo;
                }
                // Erasing ends literal mode, as after a mistyped digit.
                passthrough = false;
                Reopen();
                return null;
            }
            return Erase();
        }
        public Edit Toggle()
        {
            if (!Active) return null;
            alternate = !alternate;
            return Update();
        }
        // The word turned out to be an address: drop the capital that was added to it.
        // The next Literal, Commit or Settle shows the change.
        public bool IsAddress => new[] { "www", "http", "https" }.Contains(raw.ToLowerInvariant());
        // iOS at the start of a sentence: the second letter shows that the first was meant to be small.
        public bool Camel(char next) => raw.Length == 1 && char.IsUpper(next);
        public void Lower()
        {
            if (!Active || !char.IsUpper(raw[0])) return;
            raw = char.ToLowerInvariant(raw[0]) + raw.Substring(1);
            recased = true;
        }
        public Edit Literal()
        {
            Edit delta = Edit.Between(shown, raw);
            Reset(true);
            return delta;
        }
        // A separator finished the word. A non-null edit already contains the
        // separator, so the caller must not send the original key as well.
        // The keys as typed when the word on screen is not Vietnamese. This cannot be taken
        // back (Enter, a bracket), so a guess must be surer, and a Terminal gets none.
        public Edit Settle(char next = '\0', bool guess = false)
        {
            string fix = !Active || alternate || !verbatim || kept ? null : recased || next == '\'' && Bilingual.Contracted(raw) ? raw : Fix(guess || resumed ? Careful : Plain);
            if (fix != raw && (!guess || resumed || next == '\'')) fix = null;
            Edit changes = fix == null ? null : Edit.Between(shown, Legacy.Encode(fix, alphabet));
            // A bracket or an apostrophe does not end the sentence.
            Context sentence = context.Copy();
            if (Active) sentence.Add(raw, fix ?? screen);
            Reset();
            context = sentence;
            return changes;
        }
        // Where nothing is corrected, only a word that is surely Vietnamese (tôii) stays as it is
        // on screen; for the others (masjid, firenze) the keys come back.
        const double Careful = 8, Plain = 24;
        string Fix(double margin) => engine.Correct(raw, context.Previous, !raised, margin + context.English);
        // plain: an address bar or code, where a full stop is rarely the end of a sentence.
        public Edit Commit(char separator, bool plain = false)
        {
            Edit changes = Finish(separator, plain);
            // Applications turn :D and ;) into pictures, so nothing is certain before them.
            if (separator == ':' || separator == ';') past.Clear();
            return changes;
        }
        Edit Finish(char separator, bool plain)
        {
            if (passthrough) { Reset(); return null; }
            if (!Active)
            {
                typed = corrected = null;
                if (past.Count > 0)
                {
                    Past last = past[past.Count - 1];
                    last.Gap++;
                    past[past.Count - 1] = last;
                }
                return null;
            }
            // A reopened word was edited on purpose: only the typed keys may come back there.
            // A full stop may sit inside an address, so a guess must be surer.
            Context earlier = context.Copy();
            string fix = alternate || this.plain || !verbatim || kept ? null : Fix(separator != '.' ? 0 : plain && !resumed ? Plain : Careful);
            if (fix == null || (fix != raw && (resumed || plain && separator == '.')))
            {
                context.Add(raw, screen);
                if (recased)
                {
                    Edit lower = Edit.Between(shown, Legacy.Encode(Result(), alphabet) + separator);
                    Reset();
                    return lower;
                }
                Remember(raw, shown, screen, earlier);
                Clear();
                return null;
            }
            string before = shown, word = Legacy.Encode(fix, alphabet), after = word + separator;
            Edit changes = Edit.Between(before, after);
            // Raw keys given back are what the user typed: there is nothing to undo.
            bool restored = fix == raw;
            context.Add(raw, fix);
            undone = new Past { Raw = raw, Shown = shown, Text = screen, Code = alphabet, Before = earlier };
            Remember(raw, word, fix, earlier);
            Clear();
            if (!restored)
            {
                typed = before;
                corrected = after;
            }
            return changes;
        }
        public void End() => Reset();
    }
}

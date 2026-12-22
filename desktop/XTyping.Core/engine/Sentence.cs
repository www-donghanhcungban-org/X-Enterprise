using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace XTyping
{
    // Knows the text just before the caret, as far as it was typed or read, and tells
    // whether the next letter begins a line or a sentence. Nothing is kept beyond the
    // last few dozen characters, and nothing at all once the caret may have moved.
    internal sealed class Sentence
    {
        const char Unknown = '\uFFFF';
        const int Limit = 80;
        // A full stop after these does not end a sentence.
        static readonly HashSet<string> Abbreviations = Telex.Words(
            "bs ks ths ts tp gs pgs tt cty ct nv vd vv tr sđt đt đc nxb tel fax etc vs cf approx no fig vol pp ed eds mr mrs ms dr prof st ave inc ltd co corp jr sr " +
            "ví.dụ e.g i.e a.m p.m");
        static readonly Regex Initials = new Regex(@"^\p{L}(\.\p{L})*$");
        readonly StringBuilder before = new StringBuilder().Append(Unknown);
        bool raised, declined;

        // Whether the current word got its capital from here and not from the user.
        public bool Raised => raised;

        // Several words, so a text or a message and not a user name.
        public bool Prose => before.ToString().Trim().IndexOf(' ') > 0;
        public void Forget() => Seed(null);
        // Text before the caret; null when it is not known, "" at the start of a line.
        public void Seed(string text)
        {
            before.Clear();
            if (text == null) before.Append(Unknown); else before.Append(text);
            raised = declined = false;
        }
        // nam123, ten@, https: a name or an address, not the first word of a sentence.
        // c is the character that follows the word.
        public bool Unwanted(char c, bool address) => raised &&
            (c == '@' || c == '_' || char.IsDigit(c) || ((c == ':' || c == '.') && address));
        // Call for every letter typed; true when it should be a capital.
        public bool Letter(char c, bool wordStarts)
        {
            bool capital = wordStarts && !declined && char.IsLower(c) && Starts(before.ToString());
            if (wordStarts) raised = capital;
            Append(c);
            return capital;
        }
        // Any other character that ends up in the text.
        public void Other(char c)
        {
            raised = declined = false;
            if (c == '\n' || c == '\r') before.Clear();
            else Append(c);
        }
        void Append(char c)
        {
            before.Append(c);
            if (before.Length <= Limit) return;
            before.Remove(0, before.Length - Limit / 2);
            before.Insert(0, Unknown);
        }
        // Inside a word one Backspace may undo a mark instead of a letter, so the
        // letters are only dropped once the whole word is gone.
        // wordAfter: some of its letters are still there, whether or not they can be composed.
        public void Erase(bool wordBefore, bool wordAfter)
        {
            if (wordBefore && wordAfter) return;
            if (wordBefore)
            {
                while (before.Length > 0 && char.IsLetter(before[before.Length - 1])) before.Length--;
                // Erasing the capital means it was not wanted.
                declined = raised;
                raised = false;
            }
            else if (before.Length > 0 && before[before.Length - 1] != Unknown) before.Length--;
            else Seed(null);
        }

        public static bool Starts(string text)
        {
            int i = text.Length;
            // Opening quotes and brackets belong to the sentence that follows.
            while (i > 0 && "\"'“‘«([{¿¡".IndexOf(text[i - 1]) >= 0) i--;
            int spaced = i;
            while (i > 0 && IsSpace(text[i - 1])) i--;
            if (LineStart(text, i)) return true;
            // "- gạch đầu dòng", "• mục", but not "một - hai".
            int bullet = i;
            while (bullet > 0 && "-–—•*+·".IndexOf(text[bullet - 1]) >= 0) bullet--;
            if (bullet < i)
            {
                while (bullet > 0 && IsSpace(text[bullet - 1])) bullet--;
                if (LineStart(text, bullet)) return true;
            }
            if (i == spaced) return false;
            int closed = i;
            while (i > 0 && "\"'”’»)]}".IndexOf(text[i - 1]) >= 0) i--;
            if (i == 0) return false;
            char end = text[i - 1];
            // “Đi đi!” anh nói: after a quotation the sentence may go on.
            if (end == '!' || end == '?') return i == closed;
            if (end != '.') return false;
            int start = --i;
            while (start > 0 && !IsSpace(text[start - 1]) && text[start - 1] != Unknown &&
                "\"'“‘«([{".IndexOf(text[start - 1]) < 0) start--;
            string word = text.Substring(start, i - start);
            // An ellipsis may continue the sentence.
            if (word.Length == 0 || word[word.Length - 1] == '.') return false;
            // The start of the word was not seen, so it cannot be judged, only trusted.
            return !Initials.IsMatch(word) && !Abbreviations.Contains(word);
        }
        static bool IsSpace(char c) => c == ' ' || c == '\t' || c == '\u00A0';
        static bool LineStart(string text, int at) => at == 0 || text[at - 1] == '\n' || text[at - 1] == '\r' ||
            text[at - 1] == '\v' || text[at - 1] == '\u2029';
    }
}

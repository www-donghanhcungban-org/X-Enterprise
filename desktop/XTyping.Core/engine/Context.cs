using System;
using System.Collections.Generic;
using System.Linq;

namespace XTyping
{
    // Some keys spell a word in both languages (of = ò, this = thí). The words just
    // before them, in the same line of typing, tell which one is meant. Only this
    // summary is kept, never the words.
    internal sealed class Context
    {
        // Words that hold an English sentence together, and that no name is made of.
        static readonly HashSet<string> Glue = Telex.Words(
            "the and are was were that what have had will would with from they you your she we which when where who why does " +
            "not but could should their our my be by it's don't about into than then some any all because being i'm " +
            "i'll we're you're he's she's isn aren doesn didn wasn weren couldn wouldn shouldn");
        // English after an English word: function words and names of products whose Vietnamese twin
        // (ò, ì, í, nơ, hơ, hí, ú, há, sê, sên, dóc, bõ, ải) hardly ever follows one. A food or a
        // thing does not belong here: ship cháo, phone bể.
        static readonly HashSet<string> Weak = Telex.Words("of if is now how his us has see seen docs box air");
        // English only when a word of Glue was seen as well.
        static readonly HashSet<string> Soft = Telex.Words("this last lost as too list lists rest low sir sets lots");
        static readonly HashSet<string> Pairs = Telex.Words("pro+max xe+bus trạm+bus tuyến+bus bến+bus vé+bus");
        int glue, distance;
        bool english;
        string previous = "";

        public void Forget()
        {
            glue = distance = 0;
            english = false;
            previous = "";
        }
        // The word before this one, and how much the line reads as English so far: how much surer
        // a Vietnamese correction must be.
        public string Previous => previous.ToLowerInvariant();
        public double English => glue > 0 ? 20 : english ? 6 : 0;
        // The word before this one was replaced.
        public void Follow(string shown) => previous = shown;
        public Context Copy() => (Context)MemberwiseClone();

        // Call when a word is finished, with its keys and with the text it became.
        public void Add(string keys, string shown)
        {
            bool ascii = shown.All(c => c < 128);
            if (!ascii && Telex.Valid(shown)) { Forget(); previous = shown; return; }
            if (Glue.Contains(shown)) glue++;
            // "to", "in" and "can" exist in both languages and say nothing.
            // Vietnamese chat drops vowels: ko, dc, trc, bn are not English.
            // XIX, HDMI and PVC stand in Vietnamese sentences just as often.
            english = ascii && shown.Length > 1 && shown.Any(char.IsLower) && (shown != keys || Bilingual.IsForeign(shown) ||
                Bilingual.Shared.Contains(shown) || (shown.Length > 2 && shown.Any(Telex.IsVowel) && !Telex.Valid(shown)));
            distance = english || Glue.Contains(shown) ? 0 : distance + 1;
            if (distance > 5) Forget();
            previous = shown;
        }

        // Whether keys that also spell a Vietnamese word are the English one here.
        // late: they put a mark later than usual (there for thể, these for thế).
        // With Vietnamese on, Vietnamese wins until the words before say otherwise.
        public bool Reads(string keys, bool late)
        {
            if (Pairs.Contains(previous + "+" + keys)) return true;
            if (Weak.Contains(keys)) return glue > 0 || english;
            return glue > 1 || (glue > 0 && (late || Soft.Contains(keys)));
        }
    }
}

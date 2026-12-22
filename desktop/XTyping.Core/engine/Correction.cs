using System;
using System.Collections.Generic;
using System.Linq;

namespace XTyping
{
    // Runs when a word is finished. A word that Vietnamese does not have becomes the word that
    // was most likely meant (Spelling.cs); a word that people do use is never replaced.
    internal sealed partial class Bilingual
    {
        static readonly string[] Keyboard ={ "qwertyuiop", "asdfghjkl", "zxcvbnm" };
        static bool Adjacent(char a, char b)
        {
            for (int row = 0; row < Keyboard.Length; row++)
            {
                int x = Keyboard[row].IndexOf(a);
                if (x < 0) continue;
                for (int other = 0; other < Keyboard.Length; other++)
                {
                    int y = Keyboard[other].IndexOf(b);
                    if (y < 0) continue;
                    // Each row sits about half a key to the right of the one above.
                    double gap = Math.Abs(x + row * 0.5 - (y + other * 0.5));
                    return Math.Abs(row - other) <= 1 && gap <= 1 && a != b;
                }
            }
            return false;
        }

        // Doubling a mark key is how Telex users cancel it on purpose.
        internal static bool Escaped(string low) =>
            new[] { "ss", "ff", "rr", "xx", "jj", "ww", "aaa", "eee", "ooo", "ddd" }.Any(low.Contains);

        // Returns the text that should replace a finished word, or null to keep it.
        // What Telex made of the keys is either Vietnamese, or one slip away from it,
        // or it was never Vietnamese and the keys come back exactly as typed.
        // before: the word in front of it. name: the capital was typed, not added here.
        // margin: how much surer than usual a correction must be.
        public string Correct(string raw, string before = "", bool name = false, double margin = 0)
        {
            if (!AutoCorrect || raw.Length < 2 || raw.Length > 24 || !Ascii.IsMatch(raw) ||
                custom.ContainsKey(raw) || IsForeign(raw)) return null;
            string low = raw.ToLowerInvariant();
            string composed = Telex.Compose(low, Modern);
            if (Choose(low) != composed) return null; // Giêsu
            // Untouched by Telex (many, calo), the letters ă and â, or abbreviations such as HĐ.
            if (composed == low || composed.Length == 1 || !composed.Any(c => Telex.IsVowel(c))) return null;
            if (Loans.Contains(composed)) return null;
            if (Telex.Valid(composed)) return name && char.IsUpper(raw[0]) ? null : Misspelled(raw, low, before, margin);
            // hơng, for hông and không, is spelled that way on purpose.
            if (Untone(composed).EndsWith("ơng", StringComparison.Ordinal)) return null;
            // tesst and forr: the mark was cancelled to get the word now on screen.
            // In boss or lesson the doubled letter belongs to the word.
            bool cancelled = Escaped(low) && IsAscii(composed);
            if (cancelled && (low.Length <= 3 || Foreign.Contains(composed) || Shared.Contains(composed)))
                return name && char.IsUpper(raw[0]) && Doubled.IsMatch(low) ? raw : null;
            if (Slang(low, composed)) return null;
            // Hmoong, Cuoor: a name need not be a word.
            string fix = Repaired(raw, low, composed, before, margin + (name && char.IsUpper(raw[0]) ? Named : 0));
            if (fix != null) return fix;
            if (cancelled && new[] { "xx", "jj", "ww", "ddd" }.Any(low.Contains)) return null;
            return Intended(raw, low, composed) ? null : raw;
        }
        internal static double Named = 4;
        // Janssen, Gerrard: the doubled letter belongs to the name. Tesst: it was pressed again.
        static readonly System.Text.RegularExpressions.Regex Doubled = new System.Text.RegularExpressions.Regex("(ss|rr)[aeiouy]");

        // Vietnamese spellings that are not single syllables: loanwords written as one
        // word, and names of places and peoples.
        internal static readonly HashSet<string> Loans = Telex.Words(@"
            điốt điôt hmông niê đak cuôr mlô êban ayun kpă kbuôr rơchăm triôt pênixilin ximen cuôr tẻh păh pắk matít okê đrô brô rađiô radiô phibrô xtăng xtơnhơ glixêrin
            rôma phanxicô bàlamôn nơtron prôton êlectron xyclôtrôn giêsu balô ôtô ôtômat môtô kilô kilôgam kilômét kilômet kilôoát lôgic lôgô lôcôt môtip môbilet
            micrô viđêô catalô garô carô cafê càfê lavabô gôrila rônêô đôla sôcôla sơmi bêtông prôtêin
            côngtenơ pêđan ghiđông vắcxin vácxin ôxy ôxi hiđrô hyđrô nitơ xôviết xôviêt xichlô ximăng
            xăngđan nôen nêông catôt anôt cactông rôcket rơmooc sôpphơ suplơ tuôcbin tuôcnăng vettông
            êkip ôplêt layơn mayô glôcôm inôc kiôt lacooc foocmica bichcôt bitcôt biptêt vitcô bazơ
            batoong boongke bupbê búpbê bupphê têtanôt viôlông vazơlin yôga amiđan guđron cuaroa bôđê
            blông blốc brôm crôm glucôzơ xenlulôzơ alô balê balông bancông batinê batê blô bombê bulông bêta
            bôbin băngca calô camnhông canô canông clê comlê commăng culông côngtơ côtang côtông côve căngtin
            cơlê gatô gilê giămbông kitô khơme lanhtô lintô litô lăclê lơgo lênin macô manơcanh minơ
            môngtagiơ môtơ măngtô nilông niutơn nivô panô patinê patê phidê phôtô rivê rulô rôti rơle
            rơnghen sâmbanh sôvanh tigôn tipô tulơkhơ tôtem tăngbo tănggô tăngten vagông vinilông vôlăng
            xabôchê xalông xenlô xinê xiphông xơcua êcu êga êke êta êtô ôboa ôkê ôliu ôtôca ôvăng ăcquy ăngten
            krông plông kông hrê xtiêng mơnông xơđăng brâu rơmăm bhnôong gliêng plây plei êđê bahnar
            ễng đrăng drăng đrê đăkglei cưmgar mđrăk eakar lăk đăk đắk lắk búk pôcô sêsan sêrêpôk");

        static bool IsAscii(string word) => word.All(c => c < 128);

        // Chat spelling is deliberate: zậy, kưng, dzô, àh, fải, nkà.
        static readonly HashSet<string> Chat = Telex.Words(@"
            gòi gòy ròi òi òy rùi ùi zòi hơm hêm hẽm hem hổng hỏng hông hôg khôg khum lày nài nì cụa cóa nóa ngừi trùi chùi chời tềnh mềnh bợn chụy chuỵ thía đỵt nồn wá bít bik bít
            mún bùn lun thui thoy hoy hoi iu iêu dìa zìa dzìa dị dzị dới zới dậy dzậy nhìu nhiu chìu hỉu bít cí nhoa nhé nha nhen hén nghen ún dỗi đíu đếu đách gét gề quớ chòi");
        static bool Slang(string low, string composed)
        {
            if (Chat.Contains(Telex.Compose(low))) return true;
            if (composed.Length == 2 && composed[1] == 'h' && Untone(composed) != composed) return true;
            string rest = low.Substring(1);
            bool Reads(string keys) => Lexicon.Means(Telex.Compose(keys));
            return low.StartsWith("dz", StringComparison.Ordinal) && Reads("v" + low.Substring(2)) || low.StartsWith("dz", StringComparison.Ordinal) && Reads("d" + low.Substring(2)) ||
                low[0] == 'z' && (Reads("v" + rest) || Reads("d" + rest) || Reads("gi" + rest)) || low[0] == 'k' && Reads("c" + rest) || low[0] == 'f' && low.Length > 3 && !Apart.IsMatch(low) && Reads("ph" + rest) && Lexicon.Score(Telex.Compose("ph" + rest)) < Rare ||
                low.Length > 2 && low[1] == 'k' && "cntgp".IndexOf(low[0]) >= 0 && Reads(low[0] + "h" + low.Substring(2));
        }

        // Keys no English word has: what is on screen, even misspelled, is closer to
        // what was meant than the bare keys.
        bool Intended(string raw, string low, string composed)
        {
            int dd = low.IndexOf("dd", StringComparison.Ordinal);
            if (dd >= 0 && !low.Substring(0, dd).Any(c => Telex.IsVowel(c)) && composed.IndexOf('đ') >= 0) return true;
            if (low.Contains("uow") || low.Contains("uwow")) return true;
            // Only the tone is missing (biêt, đươc): it can still be added by going back.
            // Not Sapa, coto and WC, nor SATA and GAAP.
            if (low.Length > 2 && !Apart.IsMatch(low) && !(raw.Length < 5 && raw == raw.ToUpperInvariant()) &&
                "cpth".IndexOf(composed[composed.Length - 1]) >= 0 && Untone(composed) == composed &&
                "sj".Any(mark => Lexicon.Means(Telex.Accent(composed, mark, false)))) return true;
            return false;
        }

        // Two vowel groups around a plain consonant: one syllable only if a mark was
        // typed very late. Together with a slip that is no longer credible.
        internal static readonly System.Text.RegularExpressions.Regex Apart =
            new System.Text.RegularExpressions.Regex("[aeiouy][sfrxjw]*[^aeiouysfrxjw]+[sfrxj]*[aeiouy]|([aeo])[sfrxj]\\1");
    }
}

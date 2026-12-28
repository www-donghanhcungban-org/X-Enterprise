using System;
using System.Collections.Generic;
using System.IO;

namespace XTyping
{
    // English words that Telex would otherwise rewrite. F9 gives the Vietnamese
    // reading, and the personal dictionary overrides this list.
    internal sealed partial class Bilingual
    {
        // Kept whatever the Vietnamese reading is: computer terms, names of products,
        // and words whose Vietnamese twin (rết, tét, ứa) is far less common.
        // Lowercase var, trans, quest, hasn, mono and ups are vả, trán, quét, hán, môn and úp.
        static readonly HashSet<string> Chosen = Telex.Words(@"
            reset resets test tests testing tester text next user users username
            server servers service services system systems windows window word words
            software hardware driver drivers folder folders file files profile profiles
            browser password passwords offline online website websites web wifi
            network networks download downloads upload uploads update updates
            upgrade setup startup backup restore restart release releases version
            versions install installer setting settings search share screen
            keyboard mouse monitor printer camera message messages messenger
            account accounts address press express access process success
            class classes pass passed office offer off staff coffee
            support report reports export import imports review reviews preview
            view views new news few show shows showroom slow flow follow
            power powerpoint tower answer answers workflow
            data database state status start starts smart chart
            design designs desktop laptop template templates temp
            case cases base phase phrase care square
            core score store stores more sale sales save saved same safe cause pause
            use used uses close closed choose loose
            where were was war
            worker workers work works world order orders border
            error errors mirror sorry carry marry sort short sport sports port
            form forms format forward from after offset effect effective default defaults
            first owner lower allow below yellow
            fix fixed fixes expert extra
            project projects object objects subject
            feedback full fill free fresh friday
            source resource resources course courses
            manager managers customer customers number numbers member members
            paper layer player players prefer
            sheet sheets drive drives
            google facebook youtube zoom github gitlab outlook macbook airdrop dropbox
            autocad revit excel onedrive sharepoint wordpress photoshop chrome firefox
            android playstore appstore netflix shopee lazada tiktok instagram messenger
            www dvd usb iso aws ios css https rss sms gps cpu isp ips pos sys sims phys pix ex mins vips reps
            days term town down cost charm chest corn horn born burn turn trust virus visa usa asian photos
            best most must boost guest queens adam mary gary refer honor norm parts taxi sofa hero
            nasa casa iran arab host hosts const corp
            mafia apps xmas diff asians cafe cafes asus asin espn exp bios meters metres kids rolex casio boston
            howto homepage hometown chinatown karma paris rosa morse beethoven
            wi moto motos oreo meme memes sos hex ajax trojan trojans porn porno homos er erm piss sis perm pisa poser moran norse dias nora dora cora
            lira kira paso pero tux tox nix pax sox rosen susi asif isa por
            her here room past harm lose loser losers laura lisa mama per chose dawn boom dust sons wars
            exe or mere choir tore gown gowns surf doris pets tens loans liars ops gas sense verse
            foo fifa oxi
            doesn wasn isn aren weren wouldn couldn shouldn didn hadn haven ain mustn needn");

        // From src/english.txt: words that Telex changes into something Vietnamese
        // does not use, and (Shared) words it changes into real Vietnamese ones.
        internal static readonly HashSet<string> Foreign = new HashSet<string>(Chosen, StringComparer.OrdinalIgnoreCase);
        internal static readonly HashSet<string> Shared = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Abbreviations only when typed in capitals: VAR is not vả.
        static readonly HashSet<string> Capitalised = new HashSet<string> {
            "VAR", "UPS", "US", "OS", "MOS", "MW", "KW", "GW", "IMF", "OIF", "VAST", "NIST", "GIS", "DOS", "FAST", "WHO",
            "AFF", "SARS", "ARN", "ASAP", "ORM", "MITS", "XOR", "FIFA", "REST", "COO" };
        // Thế kỷ XIX: the numerals that Telex would read as an i with a tone.
        static readonly System.Text.RegularExpressions.Regex Roman = new System.Text.RegularExpressions.Regex("^(X{0,3}|XL|LX{0,3}|XC)IX$");
        // A web compound cannot start a Vietnamese syllable. Keep the prefix and
        // its suffix literal even before a separator (webhook, webchat, ...).
        internal static bool IsForeign(string raw) => raw.StartsWith("web",StringComparison.OrdinalIgnoreCase) ||
            Foreign.Contains(raw) || Capitalised.Contains(raw) || Unit(raw) || Camel(raw) || Roman.IsMatch(raw);
        // SoCs, PoE, JavaScript: a capital, small letters and a capital again. A tone or w at the end
        // may just have been typed before Shift was released.
        static bool Camel(string raw)
        {
            if (raw.Length < 3 || !char.IsUpper(raw[0])) return false;
            bool small = false;
            for (int i = 1; i < raw.Length; i++)
                if (char.IsLower(raw[i])) small = true;
                else if (small && (i < raw.Length - 1 || "SFRXJW".IndexOf(raw[i]) < 0)) return true;
            return false;
        }
        // iOS, kW, eSIM: one small letter and then only capitals.
        static bool Unit(string raw)
        {
            if (raw.Length < 2 || raw.Length > 4 || !char.IsLower(raw[0])) return false;
            for (int i = 1; i < raw.Length; i++) if (!char.IsUpper(raw[i])) return false;
            return true;
        }
        // bánh test, bọ chest: after this word the keys are the Vietnamese word they also spell.
        public bool Paired(string raw, string before)
        {
            if (!Foreign.Contains(raw) || Chosen.Contains(raw) && raw.Length < 4 || custom.ContainsKey(raw)) return false;
            string low = raw.ToLowerInvariant(), word = Telex.Compose(low);
            return Lexicon.Means(word) && Lexicon.Follows(before, word) || Twins.Contains(before + "+" + low);
        }
        // Pairs too rare to be counted: dơ dáy, lay dơn, phấn rôm.
        static readonly HashSet<string> Twins = Telex.Words("dơ+days lay+down phấn+room nổi+room mọc+room bột+room");
        // Right before an apostrophe (hasn't, here's) the word is English even if it has a Vietnamese twin.
        // Few words only: the apostrophe may also close a quotation, 'cháo'.
        static readonly HashSet<string> Stems = Telex.Words("hasn here there how who");
        public static bool Contracted(string raw) => Stems.Contains(raw);
        // How letters follow each other in English words and names.
        static readonly int[] triples = new int[27 * 27 * 27], doubles = new int[27 * 27];
        static IEnumerable<int> Letters(string word)
        {
            int a = 0, b = 0;
            foreach (char c in word + "`")
            {
                int n = c == '`' ? 0 : c - 'a' + 1;
                yield return (a * 27 + b) * 27 + n;
                a = b;
                b = n;
            }
        }
        static void Learn(string word)
        {
            foreach (int i in Letters(word))
            {
                triples[i]++;
                doubles[i / 27]++;
            }
        }
        // -4 ln(probability) that an English word or a foreign name is spelled with these keys.
        internal static double Strangeness(string low)
        {
            double sum = 0;
            foreach (int i in Letters(low)) sum -= 4 * Math.Log((triples[i] + 0.1) / (doubles[i / 27] + 2.7));
            return sum;
        }
        static Bilingual()
        {
            Lexicon.Has(""); // read now, not while the first key is waiting
            Shared.UnionWith(new[] { "hasn", "quest", "var", "trans", "mono", "ups", "max", "docs" });
            using (var stream = typeof(Bilingual).Assembly.GetManifestResourceStream("XTyping.english.txt"))
            using (var reader = new StreamReader(stream))
                for (string line; (line = reader.ReadLine()) != null; )
                {
                    if (line.Length == 0 || line[0] == '#') continue;
                    if (line[0] == '=') Shared.Add(line.Substring(1));
                    else Foreign.Add(line);
                    Learn(line.TrimStart('='));
                }
        }
    }
}

namespace XTyping
{
    // English words that Telex would otherwise rewrite. F9 gives the Vietnamese
    // reading, and the personal dictionary overrides this list. A word whose tone
    // key comes last (this, bus, mix) is ordinary Telex and must never be listed.
    internal sealed partial class Bilingual
    {
        internal static readonly System.Collections.Generic.HashSet<string> Foreign = Telex.Words(@"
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
            case cases base release phase phrase care software square
            core score store stores more sale sales save saved same safe cause pause
            use used uses close closed choose loose
            where were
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
            sheet sheets drive drives");
    }
}

using System.Text.RegularExpressions;

namespace SonkinRecipes.UI;

/// <summary>
/// Guesses tags from the words of a recipe, in Norwegian and English: the meat, the equipment and where it is from.
/// These are only offered, never added, since a recipe can mention things that it is not about.
/// </summary>
public static class TagGuess
{
    /// <param name="Names">What the tag can be called. The first is used unless the household already uses another.</param>
    /// <param name="Words">What to look for, from the start of a word.</param>
    /// <param name="Dishes">Dishes that say the same when they are in the title.</param>
    sealed record Kind(string[] Names, string Words, string Dishes = "");

    // Stock, sauce and seasoning do not make a dish of what they are named after, and neither does an imitation.
    const string NotReally = @"(?<!\b(?:vegan|vegansk\w*|vegetarian|vegetarisk\w*|plant-based|plantebasert\w*|mock)[\s-]+)"
        + @"(?!\w*(?:buljong|kraft|fond|saus|krydder|tomat|rogn|ost\b))";
    const string NotJustFlavour = @"(?!\s+(?:stock|broth|bouillon|sauce|powder|seasoning|flavou?r|tomato|roe)|-\s+(?:eller|og)\s+\w*(?:kraft|buljong|fond))";

    static readonly Kind[] Meats =
    [
        new(["Chicken", "Kylling"], @"kylling\w*|chicken|høne(?:kjøtt)?\b"),
        new(["Beef", "Storfe", "Oksekjøtt", "Okse", "Biff"],
            @"okse\w*|storfe\w*|biff\w*|bankekjøtt|høyrygg\w*|entrec[oô]te|roastbiff|karbonadedeig|kjøttdeig(?!\s+av\s+(?:svin|kylling|lam|kalkun|vilt|elg|hjort))|beef|sirloin|rib-?eye|brisket"),
        new(["Pork", "Svin", "Svinekjøtt"], @"svin\w*|medister\w*|nakkekotelett\w*|(?:tynn)?ribbe\b|pork"),
        new(["Lamb", "Lam", "Lammekjøtt"], @"lam\b|lamme\w*|fårekjøtt|fårikål\w*|pinnekjøtt|lamb|mutton"),
        new(["Turkey", "Kalkun"], @"kalkun\w*|turkey"),
        new(["Duck", "And"], @"ande(?:bryst|lår|kjøtt)\w*|duck"),
        new(["Game", "Vilt"], @"vilt(?:kjøtt|gryte)\w*|elg\w*|hjort(?!etakk)\w*|reinsdyr\w*|reinskav|rådyr\w*|rype\w*|hare(?:kjøtt|lår|rygg)\w*|venison|moose|elk|reindeer|grouse|pheasant|wild boar"),
        new(["Fish", "Fisk"],
            @"fisk\w*|laks\w*|torsk\w*|sei(?:filet\w*)?\b|ørret\w*|kveite\w*|makrell\w*|tunfisk\w*|hyse\w*|steinbit\w*|breiflabb\w*|sild(?:e\w+)?\b|røye\w*|fish|salmon|cod|trout|halibut|haddock|mackerel|tuna|sea ?bass|herring"),
        new(["Seafood", "Sjømat", "Skalldyr"],
            @"reker?\b|reke\w*|scampi|blåskjell\w*|kamskjell\w*|krabbe\w*|hummer\w*|kreps\w*|blekksprut\w*|østers(?!sopp)\w*|shrimps?|prawns?|mussels?|scallops?|crab|lobster|squid|octopus|clams?|oysters?(?!\s+mushroom)"),
    ];

    static readonly Kind[] Equipment =
    [
        new(["Slow cooker", "Slowcooker", "Crockpot", "Crock-Pot", "Langtidskoker", "Saktekoker"], @"slow[\s-]?cook(?:er|ers|ing|ed)?|crock-?\s?pot|langtidskok\w*|sakte-?kok\w*"),
        new(["Air fryer", "Airfryer", "Varmluftsfrityr"], @"air[\s-]?fry(?:er|ers|ing)?|air[\s-]?fried|airfryer\w*|varmluftsfrit\w*|luftfrit\w*"),
        new(["Pressure cooker", "Trykkoker", "Instant Pot"], @"pressure[\s-]?cook(?:er|ing|ed)?|instant pot|trykkok\w*"),
        new(["Sous vide", "Sousvide"], @"sous[\s-]?vide"),
        new(["Bread machine", "Bakemaskin", "Brødbakemaskin"], @"bread (?:machine|maker)|brødbakemaskin\w*"),
        new(["Grill", "BBQ", "Barbecue"], @"grill(?!krydder|element|panne|funksjon|olje|\s+pan)\w*|barbecue(?!\s+sauce)|bbq(?![\s-]*sau)"),
        new(["Wok"], @"wok(?!grønn|bland|saus)\w*"),
    ];

    static readonly Kind[] Places =
    [
        new(["Norwegian", "Norsk", "Norge"], @"norwegian|norsk[et]?\b", @"fårikål|lapskaus|kjøttkaker|fiskekaker|fiskeboller|raspeball\w*|komler?|rømmegrøt|pinnekjøtt|lutefisk|lefser?|smalahove|sodd|finnbiff"),
        new(["Italian", "Italiensk", "Italia"], @"italian|italiensk\w*", @"risotto\w*|carbonara|bolognese|lasagn\w+|cacciatore|osso ?buco|gnocchi|saltimbocca|parmigiana|tiramis[uù]|focaccia|panna ?cotta|minestrone|pizza\w*"),
        new(["Mexican", "Meksikansk", "Mexico"], @"mexican|meksikansk\w*", @"taco\w*|burritos?|enchiladas?|quesadillas?|fajitas?|guacamole|chilaquiles|pozole"),
        new(["Indian", "Indisk", "India"], @"indian|indisk\w*", @"tikka|masala|korma|vindaloo|tandoori|biryani|butter chicken|dhal|daal|samosas?|naan\w*|paneer|madras"),
        new(["Thai", "Thailandsk", "Thailand"], @"thai|thailandsk\w*", @"tom yum|tom kha|massaman|panang|larb"),
        new(["Chinese", "Kinesisk", "Kina"], @"chinese|kinesisk\w*|szechuan\w*|sichuan\w*", @"kung pao|mapo|chow mein|char siu|wontons?|dim sum"),
        new(["Japanese", "Japansk", "Japan"], @"japanese|japansk\w*", @"ramen|teriyaki\w*|sushi|katsu|udon|okonomiyaki|gyoza|tempura|donburi|yakitori"),
        new(["Korean", "Koreansk", "Korea"], @"korean|koreansk\w*", @"kimchi|bibimbap|bulgogi|japchae"),
        new(["Vietnamese", "Vietnamesisk", "Vietnam"], @"vietnamese|vietnamesisk\w*", @"pho|b[aá]nh m[iì]"),
        new(["Greek", "Gresk", "Hellas"], @"greek(?!\s+yog)|gresk\w*(?!\s+yog)", @"moussaka|tzatziki|souvlaki|gyros|spanakopita"),
        new(["French", "Fransk", "Frankrike"], @"french(?!\s+(?:fries|toast|press|beans|bread))|fransk[et]?\b", @"coq au vin|bourguignon\w*|ratatouille|cassoulet|bouillabaisse|quiche|cr[eè]me br[uû]l[eé]e|tarte tatin"),
        new(["Spanish", "Spansk", "Spania"], @"spanish(?!\s+onion)|spansk[et]?\b", @"paella|gazpacho|patatas bravas"),
        new(["Moroccan", "Marokkansk", "Marokko"], @"moroccan|marokkansk\w*", @"tagine|tajine|harira"),
        new(["Lebanese", "Libanesisk", "Libanon"], @"lebanese|libanesisk\w*", @"tabbouleh|fattoush|kibbeh"),
        new(["Turkish", "Tyrkisk", "Tyrkia"], @"turkish(?!\s+(?:yog|pepper))|tyrkisk\w*(?!\s+(?:yog|pepper))", "lahmacun"),
        new(["American", "Amerikansk", "USA"], @"american|amerikansk\w*", @"pulled pork|mac (?:and|'?n'?|&) cheese|gumbo|jambalaya|sloppy joes?|cornbread"),
        new(["British", "Britisk", "Engelsk", "English"], @"british|britisk\w*", @"shepherd['’]?s pie|fish (?:and|&) chips|yorkshire pudding"),
        new(["Swedish", "Svensk", "Sverige"], @"swedish|svensk[et]?\b", @"köttbullar|janssons?"),
        new(["Hungarian", "Ungarsk", "Ungarn"], @"hungarian|ungarsk\w*", @"gulasj\w*|goulash"),
        new(["Asian", "Asiatisk"], @"asian|asiatisk\w*"),
        new(["African", "Afrikansk"], @"african(?!\s+american)|afrikansk\w*"),
        new(["Vegetarian", "Vegetar", "Vegetarisk"], @"vegetarian|vegetar(?:isk\w*|rett\w*|\w*gryte)?\b"),
        new(["Vegan", "Vegansk"], @"vegan|vegansk\w*"),
    ];

    /// <summary>So common that it is offered after everything else.</summary>
    static readonly Kind Oven = new(["Oven", "Ovn", "Stekeovn"], @"(?<!dutch )oven|ovn(?:en|er)?\b|ovns(?:bak|stek)\w*|stekeovn\w*");

    static readonly Dictionary<string, Kind> KindOf = Meats.Concat(Equipment).Concat(Places).Append(Oven)
        .SelectMany(k => k.Names.Select(n => (n, k))).ToDictionary(p => p.n, p => p.k, StringComparer.CurrentCultureIgnoreCase);

    static readonly Dictionary<string, Regex> Patterns = [];

    /// <summary>Whether <see cref="Read"/> knows better than a plain search when a recipe is about this tag.</summary>
    public static bool Knows(string tag) => KindOf.ContainsKey(tag);

    /// <summary>Whether the tags already say this, perhaps in the other language.</summary>
    public static bool IsSaid(string tag, IEnumerable<string> tags) =>
        KindOf.TryGetValue(tag, out var kind) && tags.Any(t => KindOf.GetValueOrDefault(t) == kind);

    /// <summary>The tags that seem to fit, by the names in <paramref name="known"/> when the household already has some.</summary>
    /// <param name="known">The tags already in use, the most used first.</param>
    public static List<string> Read(RecipeWords recipe, IReadOnlyCollection<string> known)
    {
        // A list of ingredients is the best sign of what is in it. Without one, everything there is has to do.
        var contents = recipe.Ingredients == "" ? $"{recipe.Title}\n{recipe.About}" : $"{recipe.Title}\n{recipe.Ingredients}";
        var told = $"{recipe.Title}\n{recipe.About}";
        return Meats.Where(k => Has(contents, $"{NotReally}(?:{k.Words}){NotJustFlavour}"))
            .Concat(Equipment.Where(k => Has($"{told}\n{recipe.Steps}", k.Words)))
            .Concat(Places.Where(k => Has(told, k.Words) || (k.Dishes != "" && Has(recipe.Title, k.Dishes))))
            .Concat(Has($"{told}\n{recipe.Steps}", Oven.Words) ? [Oven] : [])
            .Select(k => known.FirstOrDefault(t => KindOf.GetValueOrDefault(t) == k) ?? k.Names[0])
            .ToList();
    }

    static bool Has(string text, string words)
    {
        if (!Patterns.TryGetValue(words, out var pattern))
            Patterns[words] = pattern = new($@"\b(?:{words})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return pattern.IsMatch(text);
    }
}

/// <summary>The words of a recipe, by what they are about.</summary>
/// <param name="About">The description, which is the whole recipe when it is only a description.</param>
public sealed record RecipeWords(string Title, string About = "", string Ingredients = "", string Steps = "");

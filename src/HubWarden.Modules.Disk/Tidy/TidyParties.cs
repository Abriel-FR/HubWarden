namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// Common suppliers, banks and insurers, matched on this PC only. A name counts only once the file is known
/// to be an invoice, a statement or a contract: "free" alone is just an English word.
/// </summary>
public static class TidyParties
{
    // The first name is the folder name, the others are spellings seen in file names.
    private static readonly string[][] Suppliers =
    [
        ["EDF"], ["Engie"], ["TotalEnergies", "Total Direct Energie"], ["Eni"], ["Ekwateur"], ["Octopus Energy"], ["Vattenfall"],
        ["Veolia"], ["Suez"], ["Saur"],
        ["Free", "Free Mobile"], ["Orange"], ["Sosh"], ["SFR"], ["RED by SFR"], ["Bouygues Telecom", "Bouygues"],
        ["Amazon"], ["Cdiscount"], ["Fnac"], ["Darty"], ["Boulanger"], ["LDLC"], ["Ikea"], ["Leroy Merlin"], ["Castorama"], ["Decathlon"],
        ["Apple"], ["Google"], ["Microsoft"], ["Steam"], ["OVH", "OVHcloud"], ["Netflix"], ["Spotify"], ["Canal+", "Canal Plus"],
        ["SNCF"], ["Navigo"], ["Airbnb"], ["Booking"], ["Doctolib"],

        // UK, then US.
        ["British Gas"], ["E.ON"], ["OVO Energy"], ["Scottish Power"], ["Thames Water"], ["Severn Trent"], ["BT"], ["EE"], ["O2"], ["Vodafone"], ["Sky"],
        ["Virgin Media"], ["Argos"], ["Currys"], ["John Lewis"], ["Tesco"], ["Sainsbury's"],
        ["Verizon"], ["AT&T"], ["T-Mobile"], ["Comcast"], ["Xfinity"], ["Con Edison", "ConEd"], ["PG&E"], ["Duke Energy"], ["National Grid"],
        ["Walmart"], ["Best Buy"], ["Costco"], ["Home Depot"], ["Lowe's"], ["eBay"],
    ];

    private static readonly string[][] Banks =
    [
        ["BNP Paribas", "BNP"], ["Crédit Agricole"], ["Crédit Mutuel"], ["CIC"], ["Société Générale", "SocGen"], ["LCL"],
        ["La Banque Postale", "Banque Postale", "LBP"], ["Caisse d'Épargne"], ["Banque Populaire"], ["BoursoBank", "Boursorama"], ["Fortuneo"],
        ["Hello bank", "Hellobank"], ["Monabanq"], ["Revolut"], ["N26"], ["Qonto"], ["PayPal"],
        ["HSBC"], ["Barclays"], ["Lloyds Bank", "Lloyds"], ["NatWest"], ["Santander"], ["Nationwide"], ["Monzo"], ["Starling Bank", "Starling"],
        ["Chase", "JPMorgan Chase"], ["Bank of America"], ["Wells Fargo"], ["Citibank"], ["Capital One"], ["American Express", "Amex"], ["US Bank"], ["PNC Bank"], ["TD Bank"],
    ];

    private static readonly string[][] Insurers =
    [
        ["MAIF"], ["MACIF"], ["MATMUT"], ["MMA"], ["GMF"], ["AXA"], ["Allianz"], ["Groupama"], ["Generali"], ["Direct Assurance"], ["MGEN"],
        ["Harmonie Mutuelle"], ["Malakoff Humanis"], ["April Assurances", "April Santé"], // "April" alone is a month.
        ["Aviva"], ["Admiral"], ["Direct Line"], ["Legal & General"], ["Bupa"],
        ["State Farm"], ["GEICO"], ["Allstate"], ["Liberty Mutual"], ["Aetna"], ["Cigna"], ["Blue Cross"], ["UnitedHealthcare"], ["MetLife"],
    ];

    public static string? Find(TidyKind kind, TidyWords words, IReadOnlyList<TidyParty> extra)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(extra);
        var known = Known(kind);

        // The longest match wins: "RED by SFR" before "SFR". The user's own names come first.
        return known is null
            ? null
            : extra.Where(e => IsFolderName(e.Folder) && words.Spells(e.Words)).MaxBy(e => e.Words.Length)?.Folder
                ?? known.SelectMany(names => names.Where(words.Spells).Select(spelling => (Folder: names[0], spelling.Length))).OrderByDescending(m => m.Length).FirstOrDefault().Folder;
    }

    private static string[][]? Known(TidyKind kind) => kind switch
    {
        TidyKind.Invoice => [.. Suppliers, .. Insurers],
        TidyKind.BankStatement => Banks,
        TidyKind.Contract => [.. Insurers, .. Suppliers, .. Banks],
        _ => null,
    };

    // Common words, or companies that many documents mention: in a text, only these longer spellings count.
    private static readonly Dictionary<string, string[]> TextSpellings = new()
    {
        ["Free"] = ["free.fr", "Free Mobile", "Free SAS", "Freebox"],
        ["Orange"] = ["orange.fr", "Orange SA", "Orange France", "Livebox"],
        ["Eni"] = ["eni.com", "Eni Gas", "Eni Plenitude"],
        ["Amazon"] = ["amazon.fr", "amazon.com", "Amazon EU", "Amazon Services"],
        ["Apple"] = ["apple.com", "Apple Distribution"],
        ["Google"] = ["Google Ireland", "Google Commerce", "Google Cloud"],
        ["Microsoft"] = ["Microsoft Ireland", "microsoft.com"],
        ["Steam"] = ["steampowered.com", "Valve Corporation"],
        ["Booking"] = ["booking.com"],
        ["CIC"] = ["cic.fr", "Banque CIC"],
        ["MMA"] = ["mma.fr", "MMA IARD"],
        ["BT"] = ["bt.com", "British Telecommunications"],
        ["EE"] = ["ee.co.uk", "EE Limited"],
        ["O2"] = ["o2.co.uk", "Telefonica UK"],
        ["Sky"] = ["sky.com", "Sky UK"],
        ["E.ON"] = ["eonenergy.com", "E.ON Next", "E.ON UK"],
        ["AT&T"] = ["att.com", "AT&T Mobility", "AT&T Services"],
        ["Nationwide"] = ["nationwide.co.uk", "Nationwide Building Society"],
        ["Chase"] = ["chase.com", "JPMorgan Chase", "Chase Bank"],
        ["US Bank"] = ["usbank.com", "U.S. Bank National Association"],
        ["Admiral"] = ["admiral.com", "Admiral Insurance"],
        ["April Assurances"] = ["april.fr", "April Assurances", "April Santé"],
    };

    /// <summary>
    /// The organisation that made a document: named near the top, or several times. The first one named wins, as a letterhead comes first.
    /// </summary>
    /// <param name="head">How many words are the top of the document.</param>
    public static string? FindInText(TidyKind kind, TidyWords words, int head, IReadOnlyList<TidyParty> extra)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(extra);
        return Known(kind) is not { } known
            ? null
            : First(extra.Where(e => IsFolderName(e.Folder)).Select(e => (e.Folder, new[] { e.Words })))
                ?? First(known.Select(names => (names[0], TextSpellings.GetValueOrDefault(names[0], names))));

        string? First(IEnumerable<(string Folder, string[] Names)> parties) => parties
            .SelectMany(p => p.Names.Select(name => (p.Folder, name.Length, Place: words.PlaceOf(name), Name: name)))
            .Where(p => p.Place >= 0 && (p.Place < head || words.CountOf(p.Name) > 1))
            .OrderBy(p => p.Place).ThenByDescending(p => p.Length).FirstOrDefault().Folder;
    }

    public static bool IsBank(TidyWords words) => Find(TidyKind.BankStatement, words, []) is not null;

    /// <summary>A name typed by the user becomes a folder: it must not lead anywhere else.</summary>
    public static bool IsFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && name.Length <= 60 && !name.EndsWith('.') && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !name.Any(char.IsControl);
}

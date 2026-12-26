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
    ];

    private static readonly string[][] Banks =
    [
        ["BNP Paribas", "BNP"], ["Crédit Agricole"], ["Crédit Mutuel"], ["CIC"], ["Société Générale", "SocGen"], ["LCL"],
        ["La Banque Postale", "Banque Postale", "LBP"], ["Caisse d'Épargne"], ["Banque Populaire"], ["BoursoBank", "Boursorama"], ["Fortuneo"],
        ["Hello bank", "Hellobank"], ["Monabanq"], ["Revolut"], ["N26"], ["Qonto"], ["PayPal"],
    ];

    private static readonly string[][] Insurers =
    [
        ["MAIF"], ["MACIF"], ["MATMUT"], ["MMA"], ["GMF"], ["AXA"], ["Allianz"], ["Groupama"], ["Generali"], ["Direct Assurance"], ["MGEN"],
        ["Harmonie Mutuelle"], ["Malakoff Humanis"], ["April"],
    ];

    public static string? Find(TidyKind kind, TidyWords words, IReadOnlyList<TidyParty> extra)
    {
        ArgumentNullException.ThrowIfNull(words);
        ArgumentNullException.ThrowIfNull(extra);
        string[][]? known = kind switch
        {
            TidyKind.Invoice => [.. Suppliers, .. Insurers],
            TidyKind.BankStatement => Banks,
            TidyKind.Contract => [.. Insurers, .. Suppliers, .. Banks],
            _ => null,
        };

        // The longest match wins: "RED by SFR" before "SFR". The user's own names come first.
        return known is null
            ? null
            : extra.Where(e => IsFolderName(e.Folder) && words.Spells(e.Words)).MaxBy(e => e.Words.Length)?.Folder
                ?? known.SelectMany(names => names.Where(words.Spells).Select(spelling => (Folder: names[0], spelling.Length))).OrderByDescending(m => m.Length).FirstOrDefault().Folder;
    }

    public static bool IsBank(TidyWords words) => Find(TidyKind.BankStatement, words, []) is not null;

    /// <summary>A name typed by the user becomes a folder: it must not lead anywhere else.</summary>
    public static bool IsFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name == name.Trim() && name.Length <= 60 && !name.EndsWith('.') && name.IndexOfAny(['\\', '/', ':', '*', '?', '"', '<', '>', '|']) < 0
        && !name.Any(char.IsControl);
}

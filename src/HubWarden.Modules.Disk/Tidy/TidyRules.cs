using System.Globalization;
using System.Text.RegularExpressions;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>Recognises a file from its name and type. In doubt it answers nothing and the file stays in place.</summary>
public static partial class TidyRules
{
    // "Screenshot 2026-08-12", "Capture d'écran (3)", "Capture001".
    [GeneratedRegex(@"^(screenshot|screen shot|capture d.?.?cran|capture ?\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScreenshotName();

    // "IMG-20260812-WA0001", "WhatsApp Image 2026-08-12 at 10.00".
    [GeneratedRegex(@"^(IMG-\d{8}-WA\d+|WhatsApp Image )", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WhatsAppName();

    // Names given by cameras and phones: "IMG_1234", "DSC01234", "PXL_20260812_...", "20260812_101500".
    [GeneratedRegex(@"^(IMG_\d{3,}|DSC[NF_]?\d{3,}|PXL_\d{8}|\d{8}_\d{6})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CameraName();

    [GeneratedRegex(@"(?<!\d)(20\d\d)[-_. ]?(0[1-9]|1[0-2])(?:[-_. ]?(0[1-9]|[12]\d|3[01]))?(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonth();

    [GeneratedRegex(@"(?<!\d)(20\d\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearOnly();

    /// <summary>The kind of the file and the words that decided, or null.</summary>
    public static (TidyKind Kind, string? Match)? Recognize(string fileName, bool hasPhotoDate)
    {
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var name = Path.GetFileNameWithoutExtension(fileName);
        var words = new TidyWords(name);
        var family = FileFamilies.Of(fileName);

        if (extension is ".msi" or ".msix" or ".appx")
        {
            return (TidyKind.Installer, null);
        }

        if (extension == ".exe")
        {
            // Other programs may be portable apps still in use.
            return name.Contains("setup", StringComparison.OrdinalIgnoreCase) || name.Contains("install", StringComparison.OrdinalIgnoreCase)
                ? (TidyKind.Installer, null)
                : null;
        }

        // Source code and notes also use these types, not paperwork.
        var isPaper = family == FileFamily.Document && extension is not (".md" or ".epub");
        var isScan = extension is ".jpg" or ".jpeg" or ".png" or ".heic" or ".tif" or ".tiff";
        if ((isPaper || isScan) && Paperwork(words) is { } paper)
        {
            return paper;
        }

        // The name says nothing about the content: suggested, never ticked in advance.
        if ((isScan || extension == ".pdf") && words.First is "scan" or "scans" or "scanned" or "numerisation" or "numerisations")
        {
            return (TidyKind.Scan, words.First);
        }

        if (extension is ".ppt" or ".pptx" or ".pps" or ".ppsx" or ".odp")
        {
            return (TidyKind.Presentation, null);
        }

        if (extension is ".epub" or ".mobi" or ".azw3")
        {
            return (TidyKind.Book, null);
        }

        return family switch
        {
            FileFamily.Image when ScreenshotName().IsMatch(name) => (TidyKind.Screenshot, null),
            FileFamily.Image when WhatsAppName().IsMatch(name) => (TidyKind.WhatsAppImage, null),
            FileFamily.Image when hasPhotoDate || CameraName().IsMatch(name) => (TidyKind.Photo, null),
            FileFamily.Image when extension is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" or ".heic" or ".tif" or ".tiff" => (TidyKind.Picture, null),
            FileFamily.Video when extension != ".ts" => (TidyKind.Video, null), // .ts is also TypeScript code.
            FileFamily.Audio => (TidyKind.Music, null),
            FileFamily.Archive => (TidyKind.Archive, null),
            _ => null,
        };
    }

    /// <summary>Files that programs, games and web sites are made of.</summary>
    public static bool IsProgramFile(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() is
        ".jar" or ".dll" or ".exe" or ".winmd" or ".sys" or ".ini" or ".cfg" or ".json" or ".xml" or ".yml" or ".yaml" or ".html" or ".htm" or ".css" or ".js" or ".ts" or ".php"
        or ".py" or ".ps1" or ".bat" or ".cmd" or ".ico" or ".svg";

    /// <summary>Date written in the name: year and month, or the year alone (then month 1). Null if there is none or it is in the future.</summary>
    public static DateTime? DateInName(string fileName, DateTime now)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        foreach (Match m in YearMonth().Matches(name))
        {
            var date = new DateTime(Number(m.Groups[1]), Number(m.Groups[2]), 1);
            if (date <= now)
            {
                return date;
            }
        }

        foreach (Match m in YearOnly().Matches(name))
        {
            if (Number(m.Groups[1]) <= now.Year)
            {
                return new DateTime(Number(m.Groups[1]), 1, 1);
            }
        }

        return null;
    }

    private static int Number(Group group) => int.Parse(group.ValueSpan, CultureInfo.InvariantCulture);

    private static (TidyKind Kind, string? Match)? Paperwork(TidyWords words)
    {
        if (words.FirstOf("modele", "vierge", "template", "exemple", "example", "sample") is not null)
        {
            return null; // A blank form, not a paper to file.
        }

        // From the most precise to the most general.
        if (words.FirstOf("payslip", "payslips") is { } payslip)
        {
            return (TidyKind.Payslip, payslip);
        }

        if (words.FirstOf("bulletin", "bulletins", "fiche", "fiches") is { } slip && words.FirstOf("paie", "paye", "salaire") is { } pay)
        {
            return (TidyKind.Payslip, $"{slip} {pay}");
        }

        if (words.First is "paie" or "paies" or "paye" or "payes" or "salaire" or "salaires")
        {
            return (TidyKind.Payslip, words.First);
        }

        if (words.FirstOf("impot", "impots", "imposition", "dgfip") is { } tax)
        {
            return (TidyKind.Tax, tax);
        }

        if (words.Has("taxe") && words.FirstOf("fonciere", "habitation") is { } local)
        {
            return (TidyKind.Tax, $"taxe {local}");
        }

        if (words.FirstOf("recu", "recus") is { } receipt && words.FirstOf("fiscal", "fiscaux") is { } taxed)
        {
            return (TidyKind.Tax, $"{receipt} {taxed}");
        }

        if (words.FirstOf("facture", "factures", "invoice", "invoices", "quittance", "quittances", "receipt", "receipts") is { } invoice)
        {
            return (TidyKind.Invoice, invoice);
        }

        if (words.First is "recu" or "recus")
        {
            return (TidyKind.Invoice, words.First); // Elsewhere in a name, "reçu" often means "received".
        }

        if (words.FirstOf("releve", "releves", "statement") is { } statement
            && (words.FirstOf("compte", "comptes", "bancaire", "bancaires", "bank") is not null || TidyParties.IsBank(words)))
        {
            return (TidyKind.BankStatement, statement);
        }

        if (words.Has("rib"))
        {
            return (TidyKind.BankStatement, "rib");
        }

        if (words.Has("mandat") && words.FirstOf("sepa", "prelevement") is { } debit)
        {
            return (TidyKind.BankStatement, $"mandat {debit}");
        }

        // Paid to a town hall or to the tax office; proof that a parcel was posted.
        if (words.FirstOf("justificatif", "preuve", "ticket") is { } proof && words.FirstOf("paiement", "reglement", "depot", "payfip") is { } done)
        {
            return (TidyKind.Invoice, $"{proof} {done}");
        }

        if (words.FirstOf("caf", "apl", "rsa") is { } benefit)
        {
            return (TidyKind.Benefits, benefit);
        }

        if (words.FirstOf("ameli", "cpam") is { } health)
        {
            return (TidyKind.HealthInsurance, health);
        }

        return Property(words) is { } property ? (TidyKind.Property, property)
            : Personal(words) is { } personal ? personal
            : Training(words) is { } training ? (TidyKind.Training, training)
            : words.FirstOf(
                "contrat", "contrats", "contract", "contracts", "assurance", "assurances", "mutuelle",
                "resiliation", "resiliations", "avenant", "avenants", "souscription") is { } contract ? (TidyKind.Contract, contract)
            : words.FirstOf(
                "courrier", "courriers", "lettre", "lettres", "letter", "letters", "attestation", "attestations", "reclamation", "justificatif", "justificatifs") is { } letter
                ? (TidyKind.Letter, letter)
            : words.Has("commande") && !words.Has("ligne") ? (TidyKind.Invoice, "commande") // "Ligne de commande" is about computers.
            : null;
    }

    /// <summary>Papers of everyday life: family, health, car, trips, job.</summary>
    private static (TidyKind Kind, string Match)? Personal(TidyWords words)
    {
        if (words.FirstOf("pacs", "pacse", "cni", "passeport", "passeports", "passport", "succession", "testament", "divorce") is { } identity)
        {
            return (TidyKind.Identity, identity);
        }

        if (words.Has("livret") && words.Has("famille"))
        {
            return (TidyKind.Identity, "livret famille");
        }

        if (words.Has("carte") && words.Has("identite"))
        {
            return (TidyKind.Identity, "carte identite");
        }

        if (words.FirstOf("acte", "certificat", "extrait") is { } deed && words.FirstOf("naissance", "mariage", "deces") is { } happened)
        {
            return (TidyKind.Identity, $"{deed} {happened}");
        }

        // A building permit was recognised before.
        if (words.Has("permis") && words.FirstOf("amenager", "demolir", "louer", "feu", "peche", "chasse") is null)
        {
            return (TidyKind.Identity, "permis");
        }

        if (words.FirstOf(
            "ordonnance", "ordonnances", "echographie", "echographies", "radiographie", "irm", "vaccin", "vaccins", "vaccination", "medical", "medicale", "medicaux", "dispense", "veterinaire", "prescription", "prescriptions") is { } health)
        {
            return (TidyKind.Health, health);
        }

        // Short for an ultrasound scan, but also a loudspeaker.
        if (words.Has("echo") && words.FirstOf("amazon", "alexa", "dot", "show", "studio") is null)
        {
            return (TidyKind.Health, "echo");
        }

        if (words.FirstOf("contravention", "contraventions", "immatriculation", "constat") is { } vehicle)
        {
            return (TidyKind.Vehicle, vehicle);
        }

        if (words.FirstOf("urssaf", "kbis", "sirene", "autoentrepreneur") is { } business)
        {
            return (TidyKind.Business, business);
        }

        if (words.FirstOf("retraite", "retraites", "agirc", "arrco", "carsat") is { } retirement)
        {
            return (TidyKind.Retirement, retirement);
        }

        if (words.FirstOf("scolarite", "scolaire", "scolaires", "baccalaureat", "parcoursup", "crous") is { } school)
        {
            return (TidyKind.School, school);
        }

        if (words.FirstOf("devis", "quotation") is { } quote)
        {
            return (TidyKind.Quote, quote);
        }

        if (words.FirstOf("adhesion", "adhesions", "association", "associations", "benevole", "benevoles") is { } club)
        {
            return (TidyKind.Association, club);
        }

        if (words.FirstOf("recette", "recipe", "recipes") is { } recipe) // "Recettes" is also the income of a business.
        {
            return (TidyKind.Recipe, recipe);
        }

        foreach (var (kind, name) in new[]
        {
            (TidyKind.Health, "arret travail"), (TidyKind.Health, "arret de travail"), (TidyKind.Health, "arret maladie"),
            (TidyKind.Tax, "ifu"), (TidyKind.Tax, "tax return"), (TidyKind.HealthInsurance, "carte vitale"), (TidyKind.Invoice, "utility bill"),
            (TidyKind.Property, "lease agreement"), (TidyKind.Health, "analyses labo"), (TidyKind.Health, "analyses medicales"),
            (TidyKind.Identity, "titre sejour"), (TidyKind.Identity, "titre de sejour"), (TidyKind.Identity, "birth certificate"), (TidyKind.Identity, "driving licence"),
            (TidyKind.Identity, "driving license"), (TidyKind.Health, "analyses sang"), (TidyKind.Health, "analyse de sang"), (TidyKind.Health, "bilan sanguin"),
            (TidyKind.BankStatement, "tableau amortissement"), (TidyKind.BankStatement, "tableau d'amortissement"), (TidyKind.BankStatement, "offre de pret"),
            (TidyKind.Employment, "contrat travail"), (TidyKind.Employment, "contrat de travail"), (TidyKind.Employment, "certificat travail"),
            (TidyKind.Employment, "certificat de travail"), (TidyKind.Employment, "attestation employeur"), (TidyKind.Employment, "solde de tout compte"),
            (TidyKind.Employment, "rupture conventionnelle"), (TidyKind.Employment, "france travail"), (TidyKind.Employment, "pole emploi"),
            (TidyKind.Employment, "note de frais"), (TidyKind.Employment, "notes de frais"), (TidyKind.Employment, "expense report"),
            (TidyKind.School, "releve notes"), (TidyKind.School, "releve de notes"), (TidyKind.School, "carte etudiant"), (TidyKind.School, "report card"),
            (TidyKind.Business, "micro entreprise"), (TidyKind.Business, "auto entrepreneur"), (TidyKind.Association, "licence sportive"),
            (TidyKind.Manual, "mode emploi"), (TidyKind.Manual, "mode d'emploi"), (TidyKind.Manual, "notice"), (TidyKind.Manual, "manuel utilisation"),
            (TidyKind.Manual, "manuel d'utilisation"), (TidyKind.Manual, "manuel utilisateur"), (TidyKind.Manual, "guide utilisateur"), (TidyKind.Manual, "manual"),
            (TidyKind.Manual, "user guide"), (TidyKind.Manual, "warranty"), (TidyKind.Manual, "certificat garantie"), (TidyKind.Manual, "certificat de garantie"),
            (TidyKind.Manual, "bon de garantie"),
            (TidyKind.Vehicle, "carte grise"), (TidyKind.Vehicle, "controle technique"), (TidyKind.Vehicle, "certificat de cession"),
            (TidyKind.Travel, "boarding pass"), (TidyKind.Travel, "carte embarquement"), (TidyKind.Travel, "carte d'embarquement"),
            (TidyKind.Travel, "billet avion"), (TidyKind.Travel, "billet d'avion"), (TidyKind.Travel, "billet train"), (TidyKind.Travel, "billet de train"),
            (TidyKind.Resume, "curriculum vitae"), (TidyKind.Resume, "lettre motivation"), (TidyKind.Resume, "lettre de motivation"),
        })
        {
            if (words.Spells(name))
            {
                return (kind, name);
            }
        }

        return words.Has("cv") ? (TidyKind.Resume, "cv") : null;
    }

    private static string? Property(TidyWords words)
    {
        if (words.FirstOf(
            "acquereur", "acquereurs", "notaire", "immobilier", "immobiliere", "bail", "loyer", "loyers", "copropriete", "copro", "syndic", "dpe",
            "cadastre", "cadastral", "hypotheque", "mortgage") is { } word)
        {
            return word;
        }

        return words.FirstOf("compromis", "promesse", "acte") is { } deed && words.Has("vente") ? $"{deed} vente"
            : words.Has("etat") && words.Has("lieux") ? "etat lieux"
            : words.Has("permis") && words.Has("construire") ? "permis construire"
            : words.FirstOf("diagnostic", "diagnostics", "diag") is { } survey
                && words.FirstOf("gaz", "electricite", "electrique", "amiante", "plomb", "termites", "energetique", "immobiliers") is { } about ? $"{survey} {about}"
            : null;
    }

    private static string? Training(TidyWords words)
    {
        if (words.FirstOf("formation", "formations", "training", "diplome", "diplomes", "diploma", "certification", "certifications") is { } word)
        {
            return word;
        }

        if (words.Has("stage") && words.FirstOf("rapport", "convention", "memoire") is { } internship)
        {
            return $"{internship} stage";
        }

        // Well-known exams, often saved under their own name.
        foreach (var exam in new[] { "scrum master", "scrum product owner", "psm", "pspo", "itil", "prince2", "toeic", "toefl" })
        {
            if (words.Spells(exam))
            {
                return exam;
            }
        }

        // A certificate can also be about health, work, a car, a sale or a web site.
        return words.FirstOf("certificat", "certificats", "certificate", "certificates") is { } certificate
            && words.FirstOf(
                "medical", "travail", "immatriculation", "cession", "gage", "conformite", "garantie", "naissance", "birth", "deces", "death",
                "urbanisme", "ssl", "energie", "energy", "vaccination") is null
            ? certificate
            : null;
    }
}

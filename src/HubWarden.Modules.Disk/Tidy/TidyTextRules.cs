using System.Globalization;
using System.Text.RegularExpressions;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// Recognises a document from the start of its text. A text mentions many things, so one word is never enough:
/// a title near the top and at least two other clues of the same kind are needed. In doubt it answers nothing.
/// </summary>
public static partial class TidyTextRules
{
    /// <summary>A title or a letterhead is within the first words.</summary>
    private const int HeadLength = 120;

    private const int MinClues = 2;
    private const int MaxWordsShown = 3;

    // From the most precise to the most general: the first that matches wins. Accents and case do not matter.
    private static readonly Rule[] Rules =
    [
        new(TidyKind.Payslip,
            ["bulletin de paie", "bulletin de paye", "bulletin de salaire", "fiche de paie", "payslip"],
            ["salaire brut", "net à payer", "net imposable", "net social", "cotisations", "congés payés", "employeur", "urssaf", "convention collective", "gross pay", "net pay"]),
        new(TidyKind.Tax,
            ["avis d'impôt", "avis d'imposition", "avis de taxe foncière", "taxe foncière", "taxe d'habitation", "déclaration de revenus", "reçu fiscal", "imprimé fiscal unique", "avis de situation déclarative"],
            ["finances publiques", "revenu fiscal de référence", "numéro fiscal", "impots.gouv", "centre des finances", "foyer fiscal", "réduction d'impôt", "donateur", "dons", "code général des impôts", "référence de l'avis"]),
        new(TidyKind.BankStatement,
            ["relevé de compte", "relevé de comptes", "relevé bancaire", "relevé d'identité bancaire", "extrait de compte", "mandat de prélèvement SEPA", "tableau d'amortissement", "offre de prêt", "bank statement", "account statement"],
            ["iban", "bic", "ancien solde", "nouveau solde", "solde créditeur", "solde débiteur", "titulaire", "créancier", "débiteur", "référence unique du mandat", "emprunteur", "taux", "capital restant dû", "mensualité", "échéances", "débit", "crédit", "opening balance", "closing balance"]),
        new(TidyKind.Benefits,
            ["caisse d'allocations familiales", "allocations familiales"],
            ["allocataire", "quotient familial", "prestations", "caf.fr", "numéro allocataire"]),
        new(TidyKind.HealthInsurance,
            ["assurance maladie", "cpam", "caisse primaire"],
            ["attestation de droits", "sécurité sociale", "remboursement", "remboursements", "feuille de soins", "ameli", "indemnités journalières", "assuré"]),
        new(TidyKind.Identity,
            ["livret de famille", "pacte civil de solidarité", "acte de naissance", "acte de mariage", "compte de succession", "déclaration de succession", "acte de notoriété", "carte nationale d'identité", "permis de conduire", "passeport", "titre de séjour",
                "jugement de divorce", "testament", "birth certificate", "driving licence"],
            ["état civil", "partenaires", "né le", "née le", "nationalité", "préfecture", "mairie", "tribunal d'instance", "greffe", "époux", "épouse", "notaire", "héritier", "héritiers", "défunt", "défunte", "actif", "passif", "juge", "enfants", "nationality", "date of birth", "république française", "délivré"]),
        new(TidyKind.Employment,
            ["contrat de travail", "certificat de travail", "attestation employeur", "solde de tout compte", "rupture conventionnelle", "avenant au contrat de travail", "attestation de travail",
                "note de frais", "France Travail", "Pôle emploi", "employment contract"],
            ["salarié", "salariée", "employeur", "période d'essai", "convention collective", "rémunération", "durée du travail", "demandeur d'emploi", "allocation", "allocations", "indemnité",
                "remboursement", "fonctions", "employee", "employer"]),
        new(TidyKind.Retirement,
            ["relevé de carrière", "assurance retraite", "retraite complémentaire", "Agirc-Arrco", "titre de pension", "estimation indicative globale"],
            ["trimestres", "points", "pension", "carrière", "âge légal", "taux plein", "carsat", "retraité", "retraitée", "régime général"]),
        new(TidyKind.School,
            ["bulletin scolaire", "bulletin trimestriel", "relevé de notes", "certificat de scolarité", "attestation de scolarité", "carte d'étudiant", "report card", "transcript of records"],
            ["élève", "étudiant", "étudiante", "classe", "trimestre", "semestre", "moyenne", "collège", "lycée", "école", "université", "année scolaire", "année universitaire", "ECTS",
                "conseil de classe", "professeur", "rectorat", "student"]),
        new(TidyKind.Business,
            ["extrait Kbis", "avis de situation au répertoire sirene", "déclaration de chiffre d'affaires", "statuts de la société", "registre du commerce et des sociétés",
                "attestation de vigilance", "déclaration de TVA"],
            ["urssaf", "siren", "siret", "greffe", "gérant", "capital social", "code APE", "auto-entrepreneur", "micro-entrepreneur", "siège social", "cotisations", "chiffre d'affaires"]),
        new(TidyKind.Property,
            ["contrat de location", "bail d'habitation", "contrat de bail", "compromis de vente", "promesse de vente", "acte de vente", "état des lieux", "permis de construire", "appel de fonds",
                "diagnostic de performance énergétique", "installation intérieure de gaz", "installation intérieure d'électricité", "diagnostic technique", "syndicat des copropriétaires",
                "assemblée générale des copropriétaires"],
            ["bailleur", "locataire", "notaire", "loyer", "copropriété", "surface habitable", "acquéreur", "vendeur", "syndic", "dépôt de garantie", "cadastre", "parcelle",
                "propriétaire", "donneur d'ordre", "anomalie", "anomalies", "logement", "résolution"]),
        new(TidyKind.Invoice,
            ["facture", "invoice", "quittance de loyer", "reçu de paiement", "receipt",
                "confirmation de commande", "bon de commande", "récapitulatif de commande", "votre commande", "bon de livraison", "order confirmation",
                "justificatif de paiement", "ticket de paiement", "confirmation de paiement", "PayFiP", "preuve de dépôt"],
            ["TTC", "TVA", "total HT", "date de facture", "numéro de facture", "montant à payer", "net à payer", "référence client", "numéro client", "siret", "date de paiement",
                "loyer", "invoice number", "invoice date", "amount due", "amount paid", "subtotal", "bill to", "VAT",
                "numéro de commande", "adresse de livraison", "mode de livraison", "mode de paiement", "quantité", "prix unitaire", "montant", "référence de la transaction", "numéro de transaction",
                "carte bancaire", "commerçant", "numéro de suivi", "colis", "expéditeur", "destinataire", "order number", "quantity", "shipping"]),
        new(TidyKind.Quote,
            ["devis", "proposition commerciale", "quotation"],
            ["TTC", "TVA", "total HT", "bon pour accord", "validité", "valable", "acompte", "quantité", "prix unitaire", "main d'oeuvre", "siret", "travaux", "subtotal"]),
        new(TidyKind.Vehicle,
            ["avis de contravention", "constat amiable", "certificat d'immatriculation", "certificat provisoire d'immatriculation", "carte grise", "contrôle technique", "certificat de cession"],
            ["infraction", "amende", "amende forfaitaire", "véhicule", "numéro d'immatriculation", "kilométrage", "conducteur", "vitesse", "antai", "titulaire", "accident", "véhicules", "assureur", "genre national"]),
        new(TidyKind.Travel,
            ["boarding pass", "votre billet", "billet d'avion", "billet de train", "billet d'entrée", "e-billets", "carte d'embarquement", "billet électronique", "e-billet", "e-ticket", "electronic ticket", "confirmation de réservation", "booking confirmation"],
            ["gate", "porte", "seat", "siège", "flight", "vol", "passenger", "passager", "passagers", "voyageur", "departure", "départ", "arrivée", "terminal", "rang", "place", "check-in", "bagage",
                "nuits", "nights", "référence de réservation"]),
        new(TidyKind.Health,
            ["ordonnance", "échographie", "carnet de vaccination", "certificat de vaccination", "dossier médical", "certificat médical", "avis d'arrêt de travail", "arrêt de travail", "certificat de dispense", "dispense", "résultats d'analyses", "laboratoire de biologie", "radiographie", "bilan sanguin", "carnet de santé",
                "compte rendu d'examen", "compte rendu de consultation", "compte rendu d'hospitalisation", "compte rendu opératoire"],
            ["patient", "patiente", "docteur", "médecin", "posologie", "comprimé", "comprimés", "grossesse", "hôpital", "clinique", "antécédents", "traitement", "biologiste",
                "prélèvement", "sage-femme", "RPPS", "foetus", "vétérinaire", "vaccination", "vaccin", "rappel"]),
        new(TidyKind.Resume,
            ["curriculum vitae", "CV", "expériences professionnelles", "expérience professionnelle", "parcours professionnel", "work experience", "professional experience"],
            ["compétences", "formation", "formations", "langues", "centres d'intérêt", "loisirs", "permis B", "diplômes", "baccalauréat", "anglais", "skills", "education", "languages"]),
        new(TidyKind.Training,
            ["attestation de formation", "attestation de fin de formation", "certificat de réalisation", "certificat de formation", "diplôme", "certificate of completion", "certificate of achievement",
                "rapport de stage", "mémoire de stage", "convention de stage", "internship report"],
            ["stagiaire", "organisme de formation", "formateur", "durée de la formation", "action de formation", "session", "université", "académie", "has successfully completed", "awarded",
                "maître de stage", "tuteur", "remerciements", "sommaire", "année universitaire", "année scolaire", "lycée", "BTS", "licence", "master"]),
        new(TidyKind.Association,
            ["bulletin d'adhésion", "statuts de l'association", "assemblée générale", "licence sportive", "carte d'adhérent", "certificat d'adhésion"],
            ["association", "adhérent", "adhérents", "membre", "membres", "cotisation", "bureau", "président", "présidente", "trésorier", "secrétaire", "loi 1901", "club", "fédération", "saison",
                "bénévoles"]),
        new(TidyKind.Manual,
            ["mode d'emploi", "notice d'utilisation", "manuel d'utilisation", "guide d'utilisation", "guide de démarrage", "certificat de garantie", "bon de garantie",
                "user manual", "user guide", "instruction manual", "quick start guide", "limited warranty"],
            ["avertissement", "avertissements", "consignes de sécurité", "installation", "caractéristiques techniques", "dépannage", "appareil", "nettoyage", "garantie", "numéro de série",
                "date d'achat", "safety", "warranty", "troubleshooting", "warning", "specifications", "serial number"]),
        new(TidyKind.Recipe,
            ["recette", "recipe", "ingrédients", "ingredients"],
            ["préparation", "cuisson", "four", "farine", "beurre", "sucre", "oeufs", "sel", "ingrédients", "preheat", "flour", "butter", "sugar", "servings", "tablespoon"]),
        new(TidyKind.Contract,
            ["contrat", "conditions particulières", "avenant", "résiliation", "contract"],
            ["souscripteur", "assuré", "garanties", "numéro de contrat", "date d'effet", "prise d'effet", "préavis", "cotisation", "les parties", "échéance", "durée du contrat", "effective date", "the parties"]),
        new(TidyKind.Letter,
            ["objet", "attestation sur l'honneur", "je soussigné", "je soussignée", "madame monsieur", "lettre recommandée", "dear sir"],
            ["salutations distinguées", "veuillez agréer", "je vous prie", "cordialement", "pour servir et valoir ce que de droit", "fait à", "sincerely", "pièces jointes"]),
    ];

    private static readonly string[] Months =
        ["janvier", "fevrier", "mars", "avril", "mai", "juin", "juillet", "aout", "septembre", "octobre", "novembre", "decembre"];

    private static readonly string[] EnglishMonths =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    // The address of a customer often ends with the name of a supplier: "@free.fr", "@orange.fr".
    [GeneratedRegex(@"\S+@\S+", RegexOptions.CultureInvariant)]
    private static partial Regex MailAddress();

    // "12/08/2026", "12.08.2026", "12-08-2026".
    [GeneratedRegex(@"(?<!\d)(0?[1-9]|[12]\d|3[01]) ?[/.-] ?(0?[1-9]|1[0-2]) ?[/.-] ?((?:19|20)\d\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DayMonthYear();

    // "2026-08-12".
    [GeneratedRegex(@"(?<!\d)((?:19|20)\d\d)-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex YearMonthDay();

    // "12 août 2026", "1er août 2026", "août 2026".
    [GeneratedRegex(@"(?:(?<!\d)(\d{1,2})(?:er)? )?\b(janvier|fevrier|mars|avril|mai|juin|juillet|aout|septembre|octobre|novembre|decembre) ((?:19|20)\d\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex FrenchDate();

    // "August 12, 2026", "August 2026".
    [GeneratedRegex(@"\b(january|february|march|april|may|june|july|august|september|october|november|december)(?: (\d{1,2})(?:st|nd|rd|th)?,?)? ((?:19|20)\d\d)(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex EnglishDate();

    // Written just before the date of the document itself.
    [GeneratedRegex(@"\b(date de facture|date de la facture|date d.emission|date d.edition|facture du|releve du|arrete au|emise? le|etablie? le|edite le|fait a [^\d\n]{1,40}|invoice date|date of issue|issued on)[ :]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OwnDate();

    // A birth, a due date or a period says nothing about when the document was made.
    [GeneratedRegex(@"\b(nee?(?:\(e\))? le|naissance|birth|echeance|avant le|au plus tard le|prelevee? le|valable jusqu.au|due(?: date)?)[ :]*$", RegexOptions.CultureInvariant)]
    private static partial Regex OtherDate();

    /// <summary>What the document is, or null when the text does not say enough.</summary>
    /// <param name="isOcr">The text comes from a picture: a few wrong letters are accepted in long names.</param>
    public static TidyContent? Recognize(string text, IReadOnlyList<TidyParty> extraParties, DateTime now, bool isOcr = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(extraParties);
        var plain = MailAddress().Replace(text, " ");
        var words = new TidyWords(plain, isOcr);
        foreach (var rule in Rules)
        {
            // The longest title says the most: "quittance de loyer" rather than "facture".
            var title = rule.Titles.Where(t => words.PlaceOf(t) is >= 0 and < HeadLength).MaxBy(t => t.Length);
            if (title is null)
            {
                continue;
            }

            var clues = rule.Clues.Where(c => !title.Contains(c, StringComparison.OrdinalIgnoreCase) && words.PlaceOf(c) >= 0).ToList();
            if (clues.Count >= MinClues)
            {
                return new TidyContent(rule.Kind, [title, .. clues.Take(MaxWordsShown - 1)], TidyParties.FindInText(rule.Kind, words, HeadLength, extraParties), DateIn(plain, now));
            }
        }

        return null;
    }

    /// <summary>The date the document gives itself, else the first one that is not something else. Never in the future.</summary>
    public static DateTime? DateIn(string text, DateTime now)
    {
        var plain = string.Join('\n', TidyWords.Plain(text).ToLowerInvariant().Split('\n').Select(l => string.Join(' ', l.Split([' ', '\t', '\r', '\u00A0', '\u202F'], StringSplitOptions.RemoveEmptyEntries))));
        var dates = DayMonthYear().Matches(plain).Select(m => (m.Index, Date: Make(Number(m, 3), Number(m, 2), Number(m, 1))))
            .Concat(YearMonthDay().Matches(plain).Select(m => (m.Index, Date: Make(Number(m, 1), Number(m, 2), Number(m, 3)))))
            .Concat(FrenchDate().Matches(plain).Select(m => (m.Index, Date: Make(Number(m, 3), Array.IndexOf(Months, m.Groups[2].Value) + 1, m.Groups[1].Success ? Number(m, 1) : 1))))
            .Concat(EnglishDate().Matches(plain).Select(m => (m.Index, Date: Make(Number(m, 3), Array.IndexOf(EnglishMonths, m.Groups[1].Value) + 1, m.Groups[2].Success ? Number(m, 2) : 1))))
            .Where(d => d.Date is { Year: >= 1990 } date && date <= now)
            .Select(d => (d.Index, d.Date, Before: plain[Math.Max(0, d.Index - 60)..d.Index].Replace('\n', ' ')))
            .Where(d => !OtherDate().IsMatch(d.Before))
            .OrderBy(d => d.Index)
            .ToList();
        return dates.Find(d => OwnDate().IsMatch(d.Before)).Date ?? dates.FirstOrDefault().Date;
    }

    private static int Number(Match match, int group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);

    private static DateTime? Make(int year, int month, int day) => day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateTime(year, month, day) : null;

    private sealed record Rule(TidyKind Kind, string[] Titles, string[] Clues);
}

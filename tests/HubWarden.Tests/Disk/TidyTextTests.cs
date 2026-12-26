using HubWarden.Core.Documents;
using HubWarden.Modules.Disk.Tidy;

namespace HubWarden.Tests.Disk;

/// <summary>Invented documents only.</summary>
public sealed class TidyTextTests
{
    private static readonly DateTime Now = new(2026, 12, 26);

    private static TidyContent? Recognize(string text, params TidyParty[] extra) => TidyTextRules.Recognize(text, extra, Now);

    [Theory]
    [InlineData("EDF Service clients\nFacture n° 123 du 12 août 2026\nTotal HT 70,00 TVA 14,00\nMontant à payer 84,20 € TTC", TidyKind.Invoice, "EDF", 2026)]
    [InlineData("Free Mobile\nVotre facture\nNuméro de facture 55\nDate de facture : 01/05/2025\nTotal TTC 19,99", TidyKind.Invoice, "Free", 2025)]
    [InlineData("INVOICE\nInvoice number 88\nInvoice date: August 12, 2024\nAmount due $20\nVAT 0", TidyKind.Invoice, null, 2024)]
    [InlineData("BNP PARIBAS\nRELEVE DE COMPTE\nIBAN FR76 BIC BNPAFRPP\nAncien solde 10,00\n03.02.2026 PRLV FACTURE EDF TTC TVA\nPAIEMENT PAYPAL\nVIR PAYPAL", TidyKind.BankStatement, "BNP Paribas", 2026)]
    [InlineData("Bulletin de paie\nEmployeur Exemple SARL\nSalaire brut 2 000\nCotisations\nNet à payer 1 500\nPériode : mars 2026", TidyKind.Payslip, null, 2026)]
    [InlineData("Direction générale des finances publiques\nAvis d’impôt 2025 sur les revenus 2024\nNuméro fiscal 12\nRevenu fiscal de référence", TidyKind.Tax, null, null)]
    [InlineData("État des lieux d'entrée\nEntre le bailleur et le locataire\nFait à Lyon, le 3 juin 2023", TidyKind.Property, null, 2023)]
    [InlineData("MAIF\nConditions particulières\nNuméro de contrat 12\nSouscripteur M. Exemple\nDate d'effet 01/01/2026", TidyKind.Contract, "MAIF", 2026)]
    [InlineData("Attestation de formation\nLe stagiaire a suivi la session du 4 mai 2022\nOrganisme de formation Exemple", TidyKind.Training, null, 2022)]
    [InlineData("Objet : votre demande\nMadame, Monsieur,\nVeuillez agréer nos salutations distinguées", TidyKind.Letter, null, null)]
    public void Recognises_usual_documents(string text, TidyKind kind, string? party, int? year)
    {
        var content = Recognize(text);
        Assert.Equal((kind, party, year), (content?.Kind, content?.Party, content?.Date?.Year));
        Assert.InRange(content!.Words.Count, 2, 3);
    }

    [Theory]
    [InlineData("Recette de la tarte aux pommes : 3 pommes, 100 g de sucre")]
    [InlineData("Pensez à payer la facture demain")]
    [InlineData("Mode d'emploi. TVA, TTC et siret sont expliqués page 3")]
    [InlineData("")]
    public void Leaves_what_is_not_sure(string text) => Assert.Null(Recognize(text));

    [Fact]
    public void A_title_far_from_the_top_does_not_count() =>
        Assert.Null(Recognize(string.Concat(Enumerable.Repeat("mot ", 200)) + "facture TVA TTC siret"));

    [Fact]
    public void Survives_the_usual_mistakes_of_a_scan() =>
        Assert.Equal(TidyKind.Invoice, Recognize("Énergie Exemple SA Facture dtélectricité no 123 Date de facture : 12 aoüt 2026 Montant å payer : 84,20 € TTC")?.Kind);

    [Theory]
    [InlineData("Facture TTC TVA client@orange.fr et client@free.fr")]
    [InlineData("Invoice VAT subtotal feel free to call")]
    public void The_address_of_the_customer_or_a_common_word_is_not_a_supplier(string text) => Assert.Null(Recognize(text)?.Party);

    [Fact]
    public void The_suppliers_of_the_user_come_first() =>
        Assert.Equal("Garage", Recognize("Facture TTC TVA EDF Dupont et fils", new TidyParty("Dupont", "Garage"))?.Party);

    [Theory]
    [InlineData("Né le 02/03/1995. Fait à Lille, le 4 mai 2024", "2024-05-04")]
    [InlineData("Échéance : 01/02/2026. Date de facture : 12/01/2026", "2026-01-12")]
    [InlineData("Document signé le 5 avril 2021", "2021-04-05")]
    [InlineData("1er août 2026", "2026-08-01")]
    [InlineData("2026-08-12", "2026-08-12")]
    [InlineData("31/02/2026 puis 12/2027 puis 01/01/2031", null)]
    public void Finds_the_date_of_the_document(string text, string? date) =>
        Assert.Equal(date is null ? null : DateTime.Parse(date, System.Globalization.CultureInfo.InvariantCulture), TidyTextRules.DateIn(text, Now));
}

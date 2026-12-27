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
    [InlineData("Livret de famille\nMairie de Lyon\nOfficier de l'état civil", TidyKind.Identity, null, null)]
    [InlineData("Convention de pacte civil de solidarité\nLes partenaires\nEnregistré au greffe du tribunal d'instance", TidyKind.Identity, null, null)]
    [InlineData("État de l'installation intérieure de gaz\nPropriétaire M. Exemple\nAnomalies : aucune", TidyKind.Property, null, null)]
    [InlineData("Confirmation de commande\nNuméro de commande 12\nQuantité 1\nMode de livraison : relais", TidyKind.Invoice, null, null)]
    [InlineData("Avis de contravention\nVéhicule AA-000-AA\nAmende forfaitaire", TidyKind.Vehicle, null, null)]
    [InlineData("Boarding pass\nPassenger Example\nFlight XX12 Gate 4 Seat 12A", TidyKind.Travel, null, null)]
    [InlineData("Échographie du 2e trimestre\nPatiente : Mme Exemple\nDocteur Exemple", TidyKind.Health, null, null)]
    [InlineData("Camille Exemple\nExpériences professionnelles\nFormation : diplôme, université\nLangues : anglais", TidyKind.Resume, null, null)]
    [InlineData("Mandat de prélèvement SEPA\nCréancier Exemple\nIBAN FR76", TidyKind.BankStatement, null, null)]
    [InlineData("Ticket de paiement PayFiP\nMontant : 12,00\nCarte bancaire", TidyKind.Invoice, null, null)]
    [InlineData("Votre billet\nConcert Exemple\nPorte B Rang 4 Place 12", TidyKind.Travel, null, null)]
    [InlineData("Contrat de travail à durée indéterminée\nEntre l'employeur et le salarié\nPériode d'essai : 2 mois", TidyKind.Employment, null, null)]
    [InlineData("Votre relevé de carrière\nAssurance retraite\nTrimestres : 80", TidyKind.Retirement, null, null)]
    [InlineData("Collège Exemple\nBulletin trimestriel\nÉlève : Camille\nMoyenne 14", TidyKind.School, null, null)]
    [InlineData("Extrait Kbis\nGreffe du tribunal de commerce\nCapital social 1 000", TidyKind.Business, null, null)]
    [InlineData("DEVIS n° 12\nTravaux de peinture\nTotal HT 100\nBon pour accord", TidyKind.Quote, null, null)]
    [InlineData("Facture n° 9, devis n° 12\nTotal HT 100 TVA 20", TidyKind.Invoice, null, null)]
    [InlineData("Bulletin d'adhésion\nClub Exemple\nCotisation 20", TidyKind.Association, null, null)]
    [InlineData("Reçu fiscal au titre des dons\nDonateur : M. Exemple\nArticle 200 du code général des impôts", TidyKind.Tax, null, null)]
    [InlineData("Notice d'utilisation\nConsignes de sécurité\nNettoyage de l'appareil", TidyKind.Manual, null, null)]
    [InlineData("Recette des crêpes\nIngrédients : farine, oeufs, lait", TidyKind.Recipe, null, null)]
    [InlineData("Rapport de stage\nRemerciements\nMon maître de stage\nSommaire", TidyKind.Training, null, null)]
    [InlineData("British Gas\nYour electricity bill\nBill date: 12 August 2025\nAccount number 12\nTotal due £84.20", TidyKind.Invoice, "British Gas", 2025)]
    [InlineData("Barclays\nBank statement\nSort code 00-00-00\nStatement period 1 to 31 Mar 2026", TidyKind.BankStatement, "Barclays", 2026)]
    [InlineData("Chase Bank\nCredit card statement\nStatement date: 08/25/2025\nMinimum payment $20\nPrevious balance $100", TidyKind.BankStatement, "Chase", 2025)]
    [InlineData("Earnings Statement\nPay period 03/01/2026 - 03/15/2026\nGross earnings 2,000\nDeductions 300", TidyKind.Payslip, null, 2026)]
    [InlineData("Form W-2 Wage and Tax Statement\nEmployer identification number 00\nSocial security number 00\nInternal Revenue Service", TidyKind.Tax, null, null)]
    [InlineData("Council Tax 2025\nValuation band C\nDate issued: 3 March 2025\nTax year 2025", TidyKind.Tax, null, 2025)]
    [InlineData("RESIDENTIAL LEASE\nThe landlord and the tenant agree\nSecurity deposit $500\nDated Jan 5, 2024", TidyKind.Property, null, 2024)]
    [InlineData("State Farm\nInsurance policy\nPolicy number 12\nPolicyholder: J. Example\nPremium $300", TidyKind.Contract, "State Farm", null)]
    [InlineData("Dear Ms Example,\nPlease find the form enclosed.\nKind regards", TidyKind.Letter, null, null)]
    [InlineData("Blood test\nHospital Example\nDOB: 12 May 1990\nReference range 1-2", TidyKind.Health, null, null)]
    [InlineData("Penalty Charge Notice\nVehicle AA00 AAA\nRegistration number AA00 AAA", TidyKind.Vehicle, null, null)]
    [InlineData("Jane Example\nEmployment history\nSkills: welding\nReferences on request", TidyKind.Resume, null, null)]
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

    [Fact]
    public void Accepts_a_wrong_letter_in_long_words_of_a_scan_only()
    {
        const string text = "Avis de contraventlon\nlnfraction\nAmende forfaitoire\nVéhlcule";
        Assert.Null(Recognize(text));
        Assert.Equal(TidyKind.Vehicle, TidyTextRules.Recognize(text, [], Now, true)?.Kind);
        Assert.Null(TidyTextRules.Recognize("Fracture : TTP TVB", [], Now, true));
    }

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

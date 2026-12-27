using System.Buffers.Binary;
using System.Text;
using HubWarden.Core.Documents;
using HubWarden.Core.Settings;
using HubWarden.Modules.Disk.Tidy;

namespace HubWarden.Tests.Disk;

public class TidyTests
{
    private static readonly DateTime Now = DateTime.UtcNow.AddDays(60);

    private static TidyFolders Folders(TempTree t, params string[] cloud) => new(
        [Path.Join(t.Root, "Downloads")], Path.Join(t.Root, "Documents"), Path.Join(t.Root, "Pictures"), Path.Join(t.Root, "Videos"), Path.Join(t.Root, "Music"), cloud);

    private static Task<TidyPlan> Plan(TempTree t, TidyOptions? options = null, DateTime? now = null, params string[] cloud) =>
        TidyPlanner.PlanAsync(Folders(t, cloud), options ?? TidyOptions.Default, now ?? Now, null, TestContext.Current.CancellationToken);

    private static string? FolderOf(TidyPlan plan, TempTree t, string file) =>
        plan.Moves.Single(m => Path.GetFileName(m.Path) == file).Folder is { } folder ? Path.GetRelativePath(t.Root, folder).Replace('\\', '/') : null;

    [Theory]
    [InlineData("Facture_EDF_2026-11.pdf", TidyKind.Invoice)]
    [InlineData("FactureFree.pdf", TidyKind.Invoice)]
    [InlineData("Reçu don 2025.pdf", TidyKind.Invoice)]
    [InlineData("invoice-88213.pdf", TidyKind.Invoice)]
    [InlineData("facture garage.jpg", TidyKind.Invoice)]
    [InlineData("Relevé de compte LCL.pdf", TidyKind.BankStatement)]
    [InlineData("releve_boursorama_03.pdf", TidyKind.BankStatement)]
    [InlineData("Avis d'imposition 2025.pdf", TidyKind.Tax)]
    [InlineData("taxe foncière.pdf", TidyKind.Tax)]
    [InlineData("attestation CAF.pdf", TidyKind.Benefits)]
    [InlineData("bulletin de paie mars.pdf", TidyKind.Payslip)]
    [InlineData("Contrat MAIF.pdf", TidyKind.Contract)]
    [InlineData("Résiliation_LCL.odt", TidyKind.Contract)]
    [InlineData("contrat de bail.pdf", TidyKind.Property)]
    [InlineData("état des lieux.pdf", TidyKind.Property)]
    [InlineData("compromis_de_vente.pdf", TidyKind.Property)]
    [InlineData("assurance habitation.pdf", TidyKind.Contract)]
    [InlineData("Attestation de formation.pdf", TidyKind.Training)]
    [InlineData("Certificate-ITIL4.pdf", TidyKind.Training)]
    [InlineData("TOEIC-score.pdf", TidyKind.Training)]
    [InlineData("lettre mairie.docx", TidyKind.Letter)]
    [InlineData("courrier reçu.pdf", TidyKind.Letter)]
    [InlineData("contrat.pptx", TidyKind.Contract)]
    [InlineData("téléchargement (4).jpeg", TidyKind.Picture)]
    [InlineData("logo.webp", TidyKind.Picture)]
    [InlineData("roman.epub", TidyKind.Book)]
    [InlineData("arrêt de travail.pdf", TidyKind.Health)]
    [InlineData("paye mars.pdf", TidyKind.Payslip)]
    [InlineData("mandat_SEPA_12.pdf", TidyKind.BankStatement)]
    [InlineData("preuve-de-dépôt_12.pdf", TidyKind.Invoice)]
    [InlineData("justificatif_reglement_12.pdf", TidyKind.Invoice)]
    [InlineData("justificatif domicile.pdf", TidyKind.Letter)]
    [InlineData("compte de succession.pdf", TidyKind.Identity)]
    [InlineData("scanner manual.pdf", TidyKind.Manual)]
    [InlineData("Echo Dot manual.pdf", TidyKind.Manual)]
    [InlineData("mode d’emploi four.pdf", TidyKind.Manual)]
    [InlineData("relevé de notes.pdf", TidyKind.School)]
    [InlineData("certificat de scolarité.pdf", TidyKind.School)]
    [InlineData("contrat de travail.pdf", TidyKind.Employment)]
    [InlineData("attestation employeur.pdf", TidyKind.Employment)]
    [InlineData("relevé retraite.pdf", TidyKind.Retirement)]
    [InlineData("déclaration-URSSAF.pdf", TidyKind.Business)]
    [InlineData("devis toiture.pdf", TidyKind.Quote)]
    [InlineData("reçu fiscal don.pdf", TidyKind.Tax)]
    [InlineData("bulletin adhésion judo.pdf", TidyKind.Association)]
    [InlineData("recette crêpes.docx", TidyKind.Recipe)]
    [InlineData("tableau d'amortissement.pdf", TidyKind.BankStatement)]
    [InlineData("certificat médical.pdf", TidyKind.Health)]
    [InlineData("DossierMedical-2020.pdf", TidyKind.Health)]
    [InlineData("2eme echo.png", TidyKind.Health)]
    [InlineData("certificat de cession.pdf", TidyKind.Vehicle)]
    [InlineData("certificat-immatriculation.pdf", TidyKind.Vehicle)]
    [InlineData("contravention.jpg", TidyKind.Vehicle)]
    [InlineData("acte de naissance.pdf", TidyKind.Identity)]
    [InlineData("PACSE Dupont0001.jpg", TidyKind.Identity)]
    [InlineData("livret de famille.pdf", TidyKind.Identity)]
    [InlineData("permis.jpg", TidyKind.Identity)]
    [InlineData("permis de construire.pdf", TidyKind.Property)]
    [InlineData("diag gaz 12.pdf", TidyKind.Property)]
    [InlineData("travaux copro.odt", TidyKind.Property)]
    [InlineData("BoardingPass.pdf", TidyKind.Travel)]
    [InlineData("CV - 2017.odt", TidyKind.Resume)]
    [InlineData("lettre de motivation.docx", TidyKind.Resume)]
    [InlineData("rapport de stage.docx", TidyKind.Training)]
    [InlineData("commande clavier_12.pdf", TidyKind.Invoice)]
    [InlineData("holiday slides.ppsx", TidyKind.Presentation)]
    [InlineData("Scan_0042.jpg", TidyKind.Scan)]
    [InlineData("scan facture.pdf", TidyKind.Invoice)]
    [InlineData("IMG_1234.jpg", TidyKind.Photo)]
    [InlineData("IMG-20260812-WA0001.jpg", TidyKind.WhatsAppImage)]
    [InlineData("Capture d’écran 2026-08-12.png", TidyKind.Screenshot)]
    [InlineData("vlc-3.0-setup.exe", TidyKind.Installer)]
    [InlineData("photos.zip", TidyKind.Archive)]
    public void Recognises_usual_files(string name, TidyKind kind) => Assert.Equal(kind, TidyRules.Recognize(name, false)?.Kind);

    [Theory]
    [InlineData("Chase statement 2026-03.pdf", TidyKind.BankStatement)]
    [InlineData("credit card statement.pdf", TidyKind.BankStatement)]
    [InlineData("pay_stub_march.pdf", TidyKind.Payslip)]
    [InlineData("W-2 2025.pdf", TidyKind.Tax)]
    [InlineData("P60_2025.pdf", TidyKind.Tax)]
    [InlineData("Council Tax Bill.pdf", TidyKind.Tax)]
    [InlineData("invoice 1099.pdf", TidyKind.Invoice)]
    [InlineData("electricity-bill.pdf", TidyKind.Invoice)]
    [InlineData("British Gas bill.pdf", TidyKind.Invoice)]
    [InlineData("car insurance certificate.pdf", TidyKind.Contract)]
    [InlineData("Tenancy Agreement.pdf", TidyKind.Property)]
    [InlineData("Drivers_License.jpg", TidyKind.Identity)]
    [InlineData("driver's license.jpg", TidyKind.Identity)]
    [InlineData("marriage certificate.pdf", TidyKind.Identity)]
    [InlineData("blood test.pdf", TidyKind.Health)]
    [InlineData("MOT certificate.pdf", TidyKind.Vehicle)]
    [InlineData("P45.pdf", TidyKind.Employment)]
    [InlineData("401k 2025.pdf", TidyKind.Retirement)]
    [InlineData("Academic Transcript.pdf", TidyKind.School)]
    [InlineData("certificate of incorporation.pdf", TidyKind.Business)]
    [InlineData("gym membership.pdf", TidyKind.Association)]
    [InlineData("Jane Doe Resume 2026.docx", TidyKind.Resume)]
    [InlineData("cover letter.docx", TidyKind.Resume)]
    [InlineData("hotel booking.pdf", TidyKind.Travel)]
    [InlineData("complaint.docx", TidyKind.Letter)]
    public void Recognises_usual_files_in_US_and_UK_English(string name, TidyKind kind) => Assert.Equal(kind, TidyRules.Recognize(name, false)?.Kind);

    [Theory]
    [InlineData("Bill Example.pdf")]
    [InlineData("résumé du livre.pdf")]
    [InlineData("mot de passe.txt")]
    [InlineData("blank invoice.docx")]
    [InlineData("mission statement.docx")]
    [InlineData("menu cafe.pdf")]
    [InlineData("free ebook.pdf")]
    [InlineData("recettes 2025.xlsx")]
    [InlineData("Manuel vacances.pdf")]
    [InlineData("ligne de commande.pdf")]
    [InlineData("permis de feu.pdf")]
    [InlineData("rapport final.docx")]
    [InlineData("gaz.pdf")]
    [InlineData("scan results.txt")]
    [InlineData("newsletter.pdf")]
    [InlineData("modele facture vierge.docx")]
    [InlineData("logo.svg")]
    [InlineData("mod-1.2.jar")]
    [InlineData("bulletin salarié.pdf")]
    [InlineData("invoice.ts")]
    [InlineData("portable-tool.exe")]
    [InlineData("facture.exe")]
    public void Leaves_what_is_not_sure(string name) => Assert.Null(TidyRules.Recognize(name, false));

    [Theory]
    [InlineData("facture free 01.pdf", "Free")]
    [InlineData("FactureCreditAgricole.pdf", null)] // A bank is not a supplier.
    [InlineData("facture-RED-by-SFR.pdf", "RED by SFR")]
    [InlineData("facture_leroymerlin.pdf", "Bricolage")]
    [InlineData("facture freeze.pdf", null)]
    [InlineData("AT&T invoice.pdf", "AT&T")]
    [InlineData("t-mobile_invoice.pdf", "T-Mobile")]
    [InlineData("invoice skyline.pdf", null)]
    [InlineData("invoice april 2026.pdf", null)]
    [InlineData("facture plombier Dupont.pdf", "Dupont")]
    public void Finds_the_supplier(string name, string? party) =>
        Assert.Equal(party, TidyParties.Find(TidyKind.Invoice, new TidyWords(Path.GetFileNameWithoutExtension(name)), TidyParty.Parse("Dupont\nfree = ..\\secret\nLeroy Merlin=Bricolage\n = x")));

    [Theory]
    [InlineData("facture 2026-11.pdf", 2026, 11)]
    [InlineData("IMG_20250812_101500.jpg", 2025, 8)]
    [InlineData("facture 2024.pdf", 2024, 1)]
    public void Reads_the_date_in_the_name(string name, int year, int month) =>
        Assert.Equal(new DateTime(year, month, 1), TidyRules.DateInName(name, new DateTime(2026, 12, 26)));

    [Theory]
    [InlineData("facture 88213.pdf")]
    [InlineData("facture 2099.pdf")]
    [InlineData("facture 120260.pdf")]
    public void Ignores_numbers_that_are_not_dates(string name) => Assert.Null(TidyRules.DateInName(name, new DateTime(2026, 12, 26)));

    [Fact]
    public async Task A_supplier_gets_a_folder_from_three_files_on()
    {
        using var t = new TempTree();
        foreach (var name in new[] { "facture EDF 2026-01", "facture EDF 2026-02", "Facture_EDF_2025-12", "facture free 2026-01" })
        {
            t.File($"Downloads/{name}.pdf", 10);
        }

        var plan = await Plan(t);

        Assert.Equal("Documents/Invoices/EDF/2026", FolderOf(plan, t, "facture EDF 2026-01.pdf"));
        Assert.Equal("Documents/Invoices/EDF/2025", FolderOf(plan, t, "Facture_EDF_2025-12.pdf"));
        Assert.Equal("Documents/Invoices/2026", FolderOf(plan, t, "facture free 2026-01.pdf"));
        Assert.All(plan.Moves, m => Assert.False(m.FolderExists));
        Assert.False(Directory.Exists(Path.Join(t.Root, "Documents"))); // Only a suggestion.

        var byYear = await Plan(t, new TidyOptions(false, []));
        Assert.Equal("Documents/Invoices/2026", FolderOf(byYear, t, "facture EDF 2026-01.pdf"));
    }

    [Theory]
    [InlineData("Plan TERRASSE 2.pdf", "Garden", "terrasse")]
    [InlineData("terrasses.png", "Garden", "terrasse")]
    [InlineData("Facture_jardin.pdf", "Garden", "Jardin")] // Before our own rules.
    [InlineData("credit-agricole.pdf", "Bank", "crédit agricole")]
    [InlineData("export.CSV", "Tables", null)]
    [InlineData("jardinier.pdf", null, null)] // Whole words only.
    [InlineData("csv.pdf", null, null)]
    public void The_rules_of_the_user_match_words_and_types(string name, string? folder, string? word)
    {
        TidyUserRule[] rules = [new("Jardin, terrasse", "Garden"), new("crédit agricole;jardin", "Bank"), new("*.csv, !", "Tables")];
        var found = TidyUserRules.Find(rules, name);
        Assert.Equal(folder, found?.Rule.Folder);
        Assert.Equal(word, found?.Word);
    }

    [Fact]
    public async Task The_rules_of_the_user_come_first_without_a_year()
    {
        using var t = new TempTree();
        t.File("Downloads/facture jardin 2026-01.pdf", 10);
        t.File("Downloads/jardin-setup.exe", 10);
        t.File("Downloads/facture free 2026-01.pdf", 10);
        Directory.CreateDirectory(Path.Join(t.Root, "Garden"));

        var plan = await Plan(t, TidyOptions.Default with { Rules = [new TidyUserRule("jardin", Path.Join(t.Root, "Garden"))] });

        Assert.Equal("Garden", FolderOf(plan, t, "facture jardin 2026-01.pdf"));
        Assert.Equal("Garden", FolderOf(plan, t, "jardin-setup.exe")); // Not the Recycle Bin.
        Assert.Equal("Documents/Invoices/2026", FolderOf(plan, t, "facture free 2026-01.pdf"));
        Assert.All(plan.Moves.Where(m => m.Kind == TidyKind.Custom), m => Assert.True(m is { SelectedByDefault: true, FolderExists: true }));
    }

    [Fact]
    public async Task Existing_folders_are_reused_in_any_language()
    {
        using var t = new TempTree();
        t.File("Downloads/facture free 2026-01.pdf", 10);
        Directory.CreateDirectory(Path.Join(t.Root, "Documents", "factures", "FREE", "2026"));

        var plan = await Plan(t);

        Assert.Equal("Documents/factures/FREE/2026", FolderOf(plan, t, "facture free 2026-01.pdf"));
        Assert.True(plan.Moves[0].FolderExists);
    }

    [Fact]
    public async Task Doubtful_files_and_subfolders_stay()
    {
        using var t = new TempTree();
        t.File("Downloads/project/facture.pdf", 10);
        t.File("Downloads/game.lnk", 10);
        t.File("Downloads/film.mp4.crdownload", 10);
        t.File("Downloads/notes.txt", 10);
        t.File("Downloads/desktop.ini", 10);
        t.File("Downloads/secret.txt", 10);
        t.File("Documents/target.pdf", 10);
        File.SetAttributes(Path.Join(t.Root, "Downloads", "secret.txt"), FileAttributes.Hidden);
        if (!OperatingSystem.IsWindows())
        {
            File.Move(Path.Join(t.Root, "Downloads", "secret.txt"), Path.Join(t.Root, "Downloads", ".secret.txt"));
            File.CreateSymbolicLink(Path.Join(t.Root, "Downloads", "facture lien.pdf"), Path.Join(t.Root, "Documents", "target.pdf"));
        }

        var plan = await Plan(t);

        Assert.Empty(plan.Moves);
        var reasons = plan.Kept.GroupBy(k => k.Reason).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal((1, 1, 1), (reasons[TidyKeepReason.Shortcut], reasons[TidyKeepReason.Unfinished], reasons[TidyKeepReason.Unknown]));
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 2, reasons[TidyKeepReason.HiddenOrLink]);
    }

    [Fact]
    public async Task What_was_read_decides_only_when_the_name_does_not()
    {
        using var t = new TempTree();
        TidyReading Reading(string name, DocumentStatus status, TidyContent? content = null)
        {
            var file = new FileInfo(t.File($"Downloads/{name}", 10));
            return new TidyReading(file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc, 10, status, content);
        }

        var invoice = new TidyContent(TidyKind.Invoice, ["facture", "TTC"], "EDF", new DateTime(2024, 5, 1));
        var stale = Reading("changed.pdf", DocumentStatus.Read, invoice) with { Size = 9 };
        var readings = new Dictionary<string, TidyReading>
        {
            ["document(3).pdf"] = Reading("document(3).pdf", DocumentStatus.Read, invoice),
            ["scan 2023-02.pdf"] = Reading("scan 2023-02.pdf", DocumentStatus.Read, invoice),
            ["contrat.pdf"] = Reading("contrat.pdf", DocumentStatus.Read, invoice),
            ["changed.pdf"] = stale,
            ["story.pdf"] = Reading("story.pdf", DocumentStatus.Read),
            ["locked.pdf"] = Reading("locked.pdf", DocumentStatus.Protected),
        }.ToDictionary(r => Path.Join(t.Root, "Downloads", r.Key), r => r.Value);

        var plan = await Plan(t, TidyOptions.Default with { Readings = readings });

        Assert.Equal("Documents/Invoices/2024", FolderOf(plan, t, "document(3).pdf"));
        Assert.Equal("Documents/Invoices/2023", FolderOf(plan, t, "scan 2023-02.pdf")); // The date in the name first.
        Assert.Equal("Documents/Contracts", FolderOf(plan, t, "contrat.pdf"));
        Assert.All(plan.Moves, m => Assert.Equal(m.Content is null, m.SelectedByDefault));
        Assert.Equal(2, plan.Moves.Count(m => m.Content is not null));
        Assert.Equal(
            [("changed.pdf", TidyKeepReason.Unknown), ("locked.pdf", TidyKeepReason.Protected), ("story.pdf", TidyKeepReason.ReadButUnknown)],
            plan.Kept.Select(k => (Path.GetFileName(k.Path), k.Reason)).Order());
    }

    [Fact]
    public async Task Recent_files_stay_and_old_installers_are_never_ticked()
    {
        using var t = new TempTree();
        t.File("Downloads/facture.pdf", 10);
        t.File("Downloads/app-setup.exe", 10);

        Assert.All((await Plan(t, now: DateTime.UtcNow)).Kept, k => Assert.Equal(TidyKeepReason.Recent, k.Reason));
        var tenDays = await Plan(t, now: DateTime.UtcNow.AddDays(10));
        Assert.Equal(TidyKind.Invoice, Assert.Single(tenDays.Moves).Kind);

        var installer = (await Plan(t)).Moves.Single(m => m.Kind == TidyKind.Installer);
        Assert.True(installer.ToRecycleBin);
        Assert.False(installer.SelectedByDefault);
    }

    [Fact]
    public async Task Files_known_by_their_type_only_are_suggested_but_not_ticked()
    {
        using var t = new TempTree();
        t.File("Downloads/slides 2025.pptx", 10);
        t.File("Downloads/scan 2025.pdf", 10);
        t.File("Downloads/formation 2025.pdf", 10);

        var plan = await Plan(t);

        Assert.Equal("Documents/Presentations/2025", FolderOf(plan, t, "slides 2025.pptx"));
        Assert.Equal("Documents/Scans/2025", FolderOf(plan, t, "scan 2025.pdf"));
        Assert.Equal("Documents/Training", FolderOf(plan, t, "formation 2025.pdf"));
        Assert.Equal(TidyKind.Training, Assert.Single(plan.Moves, m => m.SelectedByDefault).Kind);
    }

    [Fact]
    public async Task A_move_into_or_out_of_OneDrive_is_not_ticked()
    {
        using var t = new TempTree();
        t.File("Downloads/IMG_1234.jpg", 10);
        t.File("Downloads/facture.pdf", 10);

        var enters = await Plan(t, cloud: Path.Join(t.Root, "Pictures"));
        Assert.Equal(TidyCloud.Enters, enters.Moves.Single(m => m.Kind == TidyKind.Photo).Cloud);
        Assert.False(enters.Moves.Single(m => m.Kind == TidyKind.Photo).SelectedByDefault);
        Assert.True(enters.Moves.Single(m => m.Kind == TidyKind.Invoice).SelectedByDefault);

        var leaves = await Plan(t, cloud: Path.Join(t.Root, "Downloads"));
        Assert.All(leaves.Moves, m => Assert.Equal(TidyCloud.Leaves, m.Cloud));
        Assert.All((await Plan(t, cloud: t.Root)).Moves, m => Assert.Equal(TidyCloud.None, m.Cloud));
    }

    [Fact]
    public async Task Photos_go_by_the_date_they_were_taken()
    {
        using var t = new TempTree();
        var photo = t.File("Downloads/holiday.jpg", 1);
        await File.WriteAllBytesAsync(photo, Jpeg("2024:07:14 10:00:00"), TestContext.Current.CancellationToken);

        Assert.Equal("Pictures/Photos/2024/2024-07", FolderOf(await Plan(t), t, "holiday.jpg"));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_read_is_reported()
    {
        using var t = new TempTree();
        Assert.Single((await Plan(t)).UnreadableFolders);
    }

    [Fact]
    public void A_damaged_photo_never_fails()
    {
        var jpeg = Jpeg("2024:07:14 10:00:00");
        Assert.Equal(new DateTime(2024, 7, 14, 10, 0, 0), PhotoDate.Parse(jpeg));
        for (var length = 0; length < jpeg.Length; length++)
        {
            PhotoDate.Parse(jpeg.AsSpan(0, length));
        }

        for (var i = 0; i < jpeg.Length; i++)
        {
            foreach (var value in new byte[] { 0x00, 0x7F, 0xFF })
            {
                var damaged = (byte[])jpeg.Clone();
                damaged[i] = value;
                PhotoDate.Parse(damaged);
            }
        }
    }

    /// <summary>The smallest JPEG header that holds a date: one table pointing at the Exif table, itself pointing at the text.</summary>
    private static byte[] Jpeg(string date)
    {
        var tiff = new byte[64];
        "II"u8.CopyTo(tiff);
        tiff[2] = 42;
        void Table(int at, ushort tag, uint value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 2), tag);
            BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(at + 10), value);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), 8);
        Table(8, 0x8769, 26);
        Table(26, 0x9003, 44);
        Encoding.ASCII.GetBytes(date).CopyTo(tiff, 44);
        var length = tiff.Length + 8;
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. "Exif\0\0"u8, .. tiff, 0xFF, 0xD9];
    }
}

using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Help;

/// <summary>
/// Text of the built-in help. Screen guides name the buttons as they appear in the app:
/// when a label changes in a view, change it here too.
/// </summary>
internal static class HelpContent
{
    private static string G => HelpViewModel.GuideGroup;

    public static IEnumerable<HelpTopic> All =>
    [
        new(G, T("Getting started"), T("HubWarden is a health centre for this PC. Everything is checked on this PC: nothing about it is sent anywhere."), [
            Steps(T("Your first check, in five minutes"),
                T("Open Home and choose Refresh: HubWarden reads your Windows security, disks and hardware."),
                T("Open Vulnerabilities and choose Check for vulnerabilities. The first time, the public flaw lists are downloaded (a few minutes)."),
                T("Open Drivers and choose Check for updates: Windows Update tells which drivers have a newer version."),
                T("Open Registry: the analysis starts by itself and is read-only."),
                T("Back on Home, the score and the three suggested actions show where to start.")),
            Bullets(T("The window"),
                T("The menu on the left opens each tab. A coloured dot shows the state of each area, a number shows what needs attention."),
                T("Help and Settings are at the bottom of the menu, under the \"100% local\" reminder."),
                T("Zoom the whole window with Ctrl + and Ctrl - (or Ctrl + mouse wheel), Ctrl 0 to reset."),
                T("The theme follows Windows. You can force light or dark, or choose the language, in Settings > Appearance.")),
            Bullets(T("Before any change"),
                T("HubWarden creates a Windows restore point. If it cannot, it stops and changes nothing."),
                T("Windows asks for administrator permission only for the change itself. HubWarden never stays elevated.")),
        ], []),

        new(G, T("Home: PC health"), T("Home sums up the state of the PC and suggests what to do first."), [
            Bullets(T("What you see"),
                T("Overall score out of 100, with the detail of the calculation."),
                T("One tile per area (Storage, Drivers, Vulnerabilities, Registry) with its own score and a shortcut to the tab."),
                T("Windows security: antivirus, firewall, account control (UAC), Windows Update and Secure Boot, as reported by Windows. Open Windows Security takes you to the Windows settings."),
                T("Drive health, on the Storage tile: Healthy, or the drive to watch or to back up. The details are in the Storage tab."),
                T("Disks: used space per drive. Largest folders of the system drive, plus other drives from their last scan in Storage."),
                T("Your hardware: processor, graphics, memory, with live load.")),
            Bullets(T("How the score works"),
                T("It starts at 100 and only drops for findings HubWarden is sure about. Items marked \"To check\" never cost points."),
                T("Windows security weighs most: no active antivirus -20, firewall off -10, UAC off -10, Windows Update off -5, Secure Boot off -4. A warning costs half."),
                T("Each area has a ceiling, so one problem cannot hide all the others."),
                T("Results older than 14 days are marked \"to refresh\" instead of being counted.")),
            Bullets(T("Actions"),
                T("Refresh runs every check again on this PC. Nothing is downloaded or sent."),
                T("The suggested actions (Free up space, Review drivers, See vulnerabilities, Review entries) open the right tab.")),
            Steps(T("Export a health report"),
                T("Choose Refresh first if the last check is old: the report contains what Home shows."),
                T("Choose Export report, then the version. Complete, for me has every detail. To share leaves out the names of the PC, programs, devices and folders."),
                T("Choose where to save it. The file opens in your browser: print it from there, or save it as a PDF."),
                T("HubWarden keeps no copy and sends nothing. Keep the complete version for yourself: it lists the flaws of this PC.")),
        ], []),

        new(G, T("Storage: space, duplicates and clean-up"), T("Find what takes up space, like a map of your drives, remove duplicate files and clean up old temporary files safely."), [
            Steps(T("Analyse a drive or a folder (Space tab)"),
                T("Pick a drive card at the top (green under 75 %, yellow up to 90 %, red above), or Choose folder at the top right."),
                T("Choose Scan (Rescan once it has been analysed). A drive of several hundred GB takes about a minute, without administrator rights."),
                T("Browse the tree on the left: sizes and share of the parent folder. The map on the right draws each file as a box, coloured by type (see the legend)."),
                T("Hover the map to see a path, click a box to find it in the list. The Up arrow above the list goes back one level."),
                T("On a folder line, the Analyze this folder button scans only that folder.")),
            Bullets(T("Drive health (on each drive card)"),
                T("Healthy, Worth watching or Back up your files now: choose it to see the details. It is read on this PC, without administrator rights."),
                T("NVMe SSDs give their temperature, wear, hours of use, data written and errors. For SATA drives, Windows only gives its verdict."),
                T("Health not reported is normal for USB drives and memory cards: they usually hide this information."),
                T("Back up your files now appears only when the drive or Windows itself reports a serious problem. No tool can predict every failure: keep a backup.")),
            Bullets(T("Useful actions"),
                T("Drag the bar between the tree and the map to share the space. HubWarden keeps your choice."),
                T("In a narrow list, columns are hidden one by one (date, gauge, share, files). Name and size always stay."),
                T("Show in File Explorer opens the folder with the item selected."),
                T("Export CSV (in the ... menu) saves the result for Excel. Text that could act as a formula is neutralised."),
                T("Refresh drives (in the ... menu) reads the drive list again, for example after plugging in a USB drive.")),
            Steps(T("Remove duplicates (Duplicates tab)"),
                T("Set Ignore files under (MB) to skip small files, then choose Find duplicates."),
                T("Files are grouped only when they have the same size and the same content (SHA-256 fingerprint), never by name alone."),
                T("Select files one by one, or use Select all but the newest / Select all but the oldest. Clear selection starts again."),
                T("Move selected to Recycle Bin. Nothing is deleted for good: you can restore from the Recycle Bin.")),
            Steps(T("Clean up temporary files (Clean-up tab)"),
                T("Open the tab: HubWarden lists old temporary files by type. This only reads, nothing is moved."),
                T("Choose a type to see its folder and its largest items on the right."),
                T("Tick the types you accept. HubWarden remembers them, except the Recycle Bin, which starts unticked every time."),
                T("Choose Clean up, then confirm. The files go to the Recycle Bin: the space is freed when you empty it."),
                T("Empty Recycle Bin deletes its content for good, on all drives. HubWarden always asks first.")),
            Bullets(T("What the clean-up leaves alone"),
                T("Temporary files, crash files and error reports changed in the last 7 days, and files in use by an app."),
                T("Browser data: it sits next to your saved passwords. Use the browser's own settings to clear its cache."),
                T("Documents and Downloads. Windows Update leftovers need administrator rights: use Open storage settings."),
                T("Graphics caches are safe to clean, but games may load slowly the first time. That is why they start unticked.")),
            Bullets(T("Good to know"),
                T("Drives without a Recycle Bin are refused for removal."),
                T("Cloud-only OneDrive files are never downloaded by a scan or a duplicate search. System files are left out of duplicates.")),
        ], []),

        new(G, T("Drivers: updates and roll back"), T("See every driver of the PC, install the updates Windows Update offers and undo one if needed."), [
            Bullets(T("What you see"),
                T("Counters: drivers installed, up to date, updates on Windows Update, older than 5 years with no update, devices with a problem."),
                T("Each line: device, category, publisher, version and date, with its status on the right."),
                T("Search drivers and the filters narrow the list. Select a line to see its details: INF file, Hardware ID, source and device status.")),
            Steps(T("Update drivers"),
                T("Choose Check for updates. Windows asks Windows Update, as in Settings: HubWarden sends nothing itself."),
                T("Tick the updates you want, or open one and choose Install this update."),
                T("Choose Install N updates and accept the administrator prompt. A restore point is created first; if it fails, nothing is changed."),
                T("Restart if Windows asks for it.")),
            Bullets(T("If something goes wrong"),
                T("Select the device and choose Roll back driver: Windows puts back the driver the device used before, if it kept it."),
                T("\"Old\" means older than 5 years with nothing newer on Windows Update. The link opens the maker's general drivers page; nothing about your PC is added to it."),
                T("Open Device Manager gives the full Windows tool.")),
        ], []),

        new(G, T("Vulnerabilities: flaws in your programs"), T("Compare your programs with the public lists of known security flaws (CVE), on this PC only."), [
            Steps(T("Check your programs"),
                T("Choose Check for vulnerabilities. HubWarden downloads the full public lists (NVD, and CISA for flaws attackers use today), then compares them with your programs locally."),
                T("Read the counters: programs installed, with known flaws, actively exploited, to check."),
                T("The coloured stripe at the start of each line gives the severity. \"Exploited\" comes first.")),
            Bullets(T("Understand a program"),
                T("Select it to see its flaws, their score, whether they are exploited, and the Recommended action."),
                T("Match confidence tells how sure the match is. \"To check\" means the name looks like a product with known flaws but HubWarden is not certain: it is not counted until you check it."),
                T("Each flaw links to its public NVD page. Its description comes from there, in English: translating it would need an online service.")),
            Bullets(T("Act"),
                T("Update with winget: a restore point first, then winget installs the latest version from its official catalogue."),
                T("Not relevant for me hides the current flaws of this program, on this PC only. A new flaw shows again. Show them again undoes it."),
                T("Refresh reads the installed programs again without downloading anything.")),
        ], []),

        new(G, T("Registry: security clean-up"), T("Find leftover entries that point to files that no longer exist, in places Windows uses to start programs."), [
            Bullets(T("What is listed"),
                T("Startup entries, services, drivers, Explorer extensions, COM objects and persistence points that point to a missing file."),
                T("\"Safe to remove\": the file is gone, removing the entry has no effect. Ticked by default."),
                T("\"To check before removing\": services, drivers and persistence. Never ticked for you."),
                T("\"In a folder malware could use\": the missing file is in a folder anyone can write to. Another program could drop a file there and Windows would run it. Handle these first."),
                T("Entries Windows protects are never shown, since they cannot be removed.")),
            Steps(T("Clean up"),
                T("Select an entry to read Why it matters, its registry location and value."),
                T("Tick or untick entries, then choose Remove N entries."),
                T("One administrator prompt: restore point, .reg backup, then removal. If the restore point fails, nothing is changed."),
                T("Analyse again to check the result.")),
            Bullets(T("Undo"),
                T("Backups puts back entries removed by HubWarden, from their .reg backup."),
                T("Windows System Restore can also go back to the restore point named after HubWarden.")),
        ], []),

        new(G, T("Settings"), T("Each section of Settings, in the order of the menu."), [
            Bullets(T("Appearance"),
                T("Theme: System follows Windows, or force Light or Dark."),
                T("Language: System follows Windows, or force English or French. Close HubWarden and open it again to see the change.")),
            Bullets(T("Privacy and network"),
                T("Offline mode: no download at all. Scans keep working with the last data downloaded."),
                T("Sites HubWarden contacts: the only sites allowed. Any other is refused, redirects included."),
                T("Download log: date, site, file and result of every download, kept on this PC.")),
            Bullets(T("Security databases"),
                T("Size, content and age of the local flaw lists. Update now downloads the latest. Reset deletes them; the next update downloads everything again.")),
            Bullets(T("System protection"),
                T("Create now makes a restore point by hand. Registry backups shows the backups and opens their folder.")),
            Bullets(T("About"),
                T("Check now looks for a new HubWarden version, only when you ask. The installer is checked against the checksum published on GitHub before it runs."),
                T("Logs: kept 7 days on this PC, never sent. Reset all settings: back to defaults; scans, backups and logs are kept.")),
        ], []),

        new(G, T("Report a problem"), T("HubWarden sends no crash report. If something goes wrong, you decide what to share."), [
            Steps(T("Open an issue on GitHub"),
                T("Choose Report a problem at the bottom of this page: GitHub opens in your browser (a free GitHub account is needed)."),
                T("Describe what you did, what you expected and what happened, with the HubWarden version (Settings > About)."),
                T("If useful, open Settings > About > Logs and copy the lines around the problem. Read them first and remove anything you do not want to share.")),
            Bullets(T("Other links"), T("GitHub project: source code and licence. Release notes: what changed in each version.")),
        ], []),

        new(HelpViewModel.FaqGroup, T("Frequent questions"), T("Short answers to the most common questions."), [], [
            new(T("Does HubWarden send anything about my PC?"), T("No. It only downloads public data (flaw lists, the new HubWarden version when you ask) and compares it on this PC. Your programs, drivers, files and PC name never leave it. There is no telemetry, no account and no online AI.")),
            new(T("Can I use HubWarden without internet?"), T("Yes. Turn on Offline mode in Settings. Storage, Registry and Home work as usual; Vulnerabilities uses the last lists downloaded. Driver updates need Windows Update.")),
            new(T("Why does HubWarden ask for administrator rights?"), T("Only to change Windows: install or roll back a driver, remove registry entries, create a restore point, update a program. The window itself never runs as administrator.")),
            new(T("How do I undo a change?"), T("Drivers: Roll back driver. Registry: Backups. Programs and anything else: Windows System Restore, with the restore point HubWarden created before the change. Deleted files are in the Recycle Bin.")),
            new(T("Why is the restore point refused?"), T("System Protection is off for drive C:. Turn it on in Windows: Start, type \"Create a restore point\", select drive C:, Configure, Turn on system protection. HubWarden then works normally.")),
            new(T("Will cleaning the registry make my PC faster?"), T("No, and HubWarden never promises it. The Registry tab removes broken entries that could be abused by malware. It is about security, not speed.")),
            new(T("What does \"To check\" mean?"), T("HubWarden is not sure. It shows the item so you can look, but it does not count it in the score and never ticks it for you.")),
            new(T("A program is flagged but I already updated it."), T("Choose Refresh in Vulnerabilities: the installed version is read again. If it still shows, mark it Not relevant for me and report it on GitHub so the match can be improved.")),
            new(T("Why is my score not changing after a fix?"), T("Choose Refresh on Home: the score is computed from the last results of each tab.")),
            new(T("Does HubWarden run in the background or at startup?"), T("No. Nothing runs when the window is closed: no service, no scheduled task, no startup entry.")),
            new(T("How do I update HubWarden?"), T("Settings > About > Check now. If a version is available, Download and verify checks the installer against the checksum published on GitHub, then Install starts it.")),
            new(T("Why does Windows warn me when I install HubWarden?"), T("Versions before code signing are not yet known by SmartScreen. Download only from the GitHub releases page and compare the SHA-256 shown there.")),
            new(T("How much space does HubWarden use?"), T("The app itself is small. The flaw lists take the most: their size is shown in Settings > Security databases, where you can also reset them.")),
            new(T("How do I uninstall HubWarden?"), T("Windows Settings > Apps > Installed apps > HubWarden > Uninstall. Your settings and data stay in %LOCALAPPDATA%\\HubWarden and registry backups in %ProgramData%\\HubWarden: delete those folders to remove everything.")),
        ]),
    ];

    private static HelpSection Bullets(string heading, params string[] points) =>
        new(heading, string.Empty, [.. points.Select(p => new HelpPoint("•", p))]);

    private static HelpSection Steps(string heading, params string[] steps) =>
        new(heading, string.Empty, [.. steps.Select((s, i) => new HelpPoint($"{i + 1}.", s))]);
}

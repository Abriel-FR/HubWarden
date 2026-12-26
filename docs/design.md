# HubWarden design

Validated with the client on 2026-12-16 (design workshop). Mockups: home, Disk, Drivers, CVE, Registry,
Settings, Help, light theme and logo, on the project's design canvas. XAML tokens: `src/HubWarden.App/Themes/HubWardenTheme.xaml`.

## Principles
- Windows 11 first: left `NavigationView`, Fluent controls, keyboard and high contrast work everywhere.
- "Pro with punch": dark Titanium surfaces, one brand colour (Azur), status colours used only for status.
- Medium-high density: cards with real data, no empty dashboards.
- Theme follows Windows (Settings can force Light or Dark).
- Text contrast at least 4.5:1 in both themes (checked for every token below).

## Colours
| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| Background | `#17191D` Titanium Black | `#F4F5F7` Ice White | Window |
| Nav background | `#15171B` | `#FFFFFF` | Left menu |
| Card | `#30343C` Graphite | `#FFFFFF` + stroke `#E3E7ED` | Panels, cards |
| Card inset | `#262A31` | `#EEF1F5` | Tiles inside cards, selected row |
| Stroke | `#3A3F48` | `#E3E7ED` | Separators |
| Text primary | `#F4F5F7` | `#17191D` | |
| Text secondary | `#A3ABB8` | `#5B6472` | Labels, metadata |
| Icon muted | `#747D8B` Steel Grey | `#747D8B` | Icons and disabled only, never body text |
| Brand (Azur) | `#52A9D6` | `#286C9A` | Primary buttons, links, selection, main score ring |
| Status good | `#3DDC97` | `#0E7750` | "Up to date", "Clean" |
| Status warning | `#F5C451` | `#8F5A06` | "Needs attention", "Update available", "Orphan" |
| Status critical | `#FF5C6C` (text `#FF8A95`) | `#C92F42` | "At risk", "Critical", "Exploited", "Hijackable" |

Primary button: Azur background with dark text `#0B1A22` (dark theme) or white text (light theme).
Signal Orange `#F39A43` is kept in the palette but unused for now (it reads as a warning next to status colours).

Treemap file families (both themes): Video `#E8604F`, Image `#2F9E5B`, Audio `#A97BEA`, Archive `#E8A93A`,
Document `#4F86F0`, Program `#35CFE0`, Disk image `#F29BD0`, System `#B9D93A`, Other `#858C97`.
Chosen to be told apart at a glance: closest pair 11.9 in OKLab distance x100 (4.4 before). Never rely on colour alone:
the legend and the hover text name each family.

## Typography
- Segoe UI Variable (Windows default): body 14 px, page titles 26 px semibold, card titles 16 px semibold.
- Big numbers (scores, counters): Segoe UI Variable Display semibold. No extra font is bundled.
- The "HubWarden" wordmark (Rajdhani bold, "Warden" in Azur) is exported as a vector with the logo.

## Shapes and layout
- Cards: corner radius 12, padding 16 to 20, gap 16 between cards.
- Pills (status, filters): fully rounded, 12 px semibold text on the status colour at about 15% opacity.
- KPI cards can be filters (Drivers): the active card gets a 2 px Azur outline, clicking it again goes back to "All". A card for an error state (e.g. Problems) only shows when its count is above zero.
- Lists: two lines per row (name + status on the right, then grey metadata), selected row = inset fill + 2 px Azur bar.
- Score rings: 0-69 critical, 70-84 warning, 85-100 good. Main home ring in Azur on the score card gradient
  (`HwScoreCardBrush`); each home card has a small ring coloured by its state (`ScoreRing` control).
- Home adapts to the window width (ultra-wide, from 1500 view px: a 1920 px screen at 100 %, or zoomed out: flaws and folders in a side column; wide: mockup layout; medium: score and machine stacked; narrow: cards 2 x 2;
  Windows security tiles wrap). No card may be cut off.

## Health report (exported file)
One HTML page (`Presentation/Report/HealthReport.cs`), always in the light palette because it is made for paper (A4) too.
- Order: score and actions, summary per tab, programs to update, devices in error, Windows security, drives, largest folders.
- Same words, pills and score as Home. No script, link or outside file: styles and logo are inside the page.
- Two versions: complete, and to share (no name of the PC, a program, a device or a folder; no antivirus name).

## Shell
- Title bar (60 px): logo mark 38 px + "Hub" / "Warden" (Azur) wordmark at 32 px (doubled at the client's request). No Mica: flat `HwNavBackgroundBrush` behind the pane, `HwBackgroundBrush` behind pages.
- Left menu in mockup order (Home, Storage, Drivers, CVE, Registry); Home opens at launch. Selected item = inset fill + Azur bar.
  Menu icons in Azur, 18 px (client feedback after the first real-PC test).
- Zoom for the whole app: Ctrl + / Ctrl - / Ctrl 0 and Ctrl + wheel, 50 % to 150 % by 10 %, remembered between runs.
  The content frame is laid out at width / zoom then scaled, so pages reflow; Home picks its layout from the page width.
- Tab counters use `InfoBadge` (e.g. driver updates found). Health dots per tab come with the health score (sprint 5).
- "100% local" card above Settings. NavigationView brushes are overridden in `HubWardenTheme.xaml`.

## Storage page (called "Disk" before 1.5)
Reference: "Disk" board of the design canvas (client feedback 22/12). List and map get all the height left.
- Header: title + scan status on the left; Choose folder, Scan / Rescan (accent) and a "..." menu (Refresh drives, Export CSV) on the right.
- Drive cards: independent `HwCard` blocks of equal width (`DriveCardLayout`), no shared background; selected = 2 px Azur outline.
- Tabs (`SelectorBar`) under the cards. The list and the map (with its legend) each sit in their own card.
- Narrow list: columns are hidden in this order: modified date, gauge, share %, files (`DiskColumns`). Name and size always stay.
- Line under the map: always one line (a second line would resize the map under the pointer); long paths become `J:\...\folder\file` (`PathShortener`).
- Clean-up tab (`CleanupView`): one box per type of data on the left, content of the highlighted type on the right, total and button at the bottom.
- Tidy up tab (`TidyView`): one box per kind of file on the left with its destination; each file, its destination and the reason on the right. Boxes that delete, involve OneDrive or rest on the file type alone (slide shows, scans) are never ticked in advance.
  Kinds recognised by the content of the files come last under their own header, with a "Read in the text" pill, never ticked in advance.
  Earlier tidy-ups are in the History flyout; the user's own suppliers are typed in a small dialog, one per line.
- Gauges: `GaugeBar`, 6 px, track `HwGaugeTrackBrush`.

## Settings pages
Sections, not cards (like GitHub or Office settings). Reference: "Paramètres v2" board of the design canvas.
- Left sub-menu with one entry per section, selected entry = inset fill + 3 px Azur bar; the content scrolls in one column (max 720 px).
- Section header: small Azur diamond (10 px, echoes the logo eye) + title 20 px semibold, one grey line of explanation,
  then a 2 px separator: Azur for the first 72 px, `HwCardStroke` for the rest.
- Rows: title + grey description on the left, control on the right (toggle, segmented choice, button), 1 px hairline between rows.
- Destructive buttons (reset) use the critical text colour with a faint critical border, and ask for confirmation. No cards inside a section.
- XAML: `Controls/SettingsSectionHeader` and `Controls/SettingRow` (set `IsFirst` on the row right under the rule).

## Help page
User guide + FAQ (client feedback 17/12). Menu card (300 px) with a search box and two groups ("User guide", "Questions"),
group name in Azur above its first topic. Guides: sections with a small Azur diamond, numbered steps or bullets.
FAQ: one `Expander` per question. Links at the bottom: GitHub project, Release notes, Report a problem.
Text in `Presentation/Help/HelpContent.cs`, using the button labels of each view: update it when a label changes.

## Logo
"Guardian shield" mark: a two-part shield around an H whose crossbar is a watching eye (replaces the H-Gate mark).
Shield and eye in Azur gradients, H in silver (dark) or Graphite (light). The blue eye works because the H is no longer
blue. Logotype: Rajdhani Bold, "Hub" + "Warden" in Azur.
- Sources in `docs/logo/`: `geometry.py` holds the points and palettes and writes every SVG (transparent, 64-unit grid).
- Two cuts: full from 32 px up, `*-small.svg` at 24 px and below (closed ring, solid eye) so the H stays readable.
- In-app title bar: `Assets/HubWarden-dark.png` / `HubWarden-light.png`, no background, swapped with the app theme in `MainWindow`.
- App icon (`Assets/HubWarden.ico`, 16 to 256 px, sources `hubwarden-icon.svg` and `hubwarden-icon-small.svg`): dark mark on
  a Titanium Black `#17191D` rounded tile. An unpackaged app gets a single taskbar icon, so it must read on light and dark taskbars.
- Installer: `installer/images/` (side image and header image, one BMP per display scale).

## Wording
- English and French UI, plain words ("Opening a crafted archive can run code on your PC").
- Never promise speed gains from registry cleaning: the Registry tab is security hygiene (orphan references in
  startup, services, drivers, COM, shell extensions).

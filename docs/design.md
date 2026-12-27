# HubWarden design

Validated with the client on 2026-12-16 (design workshop). Mockups: home, Disk, Drivers, CVE, Registry,
Settings, Help, light theme and logo, on the project's design canvas. Redesigned for 2.0 ("Control tower",
chosen by the client on 2026-12-27). XAML tokens: `src/HubWarden.App/Themes/HubWardenTheme.xaml`.

## Principles
- Windows 11 first: Fluent controls, keyboard and high contrast work everywhere.
- "Pro with punch": night blue surfaces, one brand colour (Azur) for actions, links and selection.
- Health always uses traffic light colours, never Azur: green = fine, yellow = to watch, red = act, grey = nothing to do or unknown.
- Medium-high density: cards with real data, no empty dashboards.
- Theme follows Windows (Settings can force Light or Dark).
- Text contrast at least 4.5:1 in both themes (checked for every token below).

## Colours
| Token | Dark | Light | Use |
| --- | --- | --- | --- |
| Background | `#0A1019` | `#F1F5F9` | Window, title bar, menu |
| Card | `#111A27` | `#FFFFFF` + stroke `#D3DEE9` | Panels, cards |
| Card inset | `#182638` | `#E4EDF5` | Tiles inside cards, selected row or menu entry |
| Stroke | `#22304A` | `#D3DEE9` | Separators |
| Gauge track | `#20324B` | `#D3DEE9` | Empty part of gauges and rings |
| Text primary | `#F2F6FB` | `#12202E` | |
| Text secondary | `#9DB0C8` | `#4C5D70` | Labels, metadata |
| Icon muted | `#6F839F` | `#6F839F` | Icons and disabled only, never body text |
| Brand (Azur) | `#52A9D6` | `#1F6592` | Primary buttons, links, selection |
| Status good | `#3DDC97` | `#0E7750` | "Up to date", "Healthy", "No known flaw", "Safe to remove", "Clean" |
| Status warning | `#F5C451` | `#8F5A06` | "Needs attention", "Known flaws", "To check" (registry), drive from 75 % full. Bars, dots and arcs use `HwArcWarning` (`#D69500` in light): brighter, never for text |
| Status critical | `#FF5C6C` (text `#FF8A95`) | `#C92F42` | "At risk", "Update available" and "Device problem" (drivers), "Exploited", "Exposed" (registry), drive above 90 % full |

Primary button: Azur background with dark text `#0B1A22` (dark theme) or white text (light theme).
Signal Orange `#F39A43` is kept in the palette but unused for now (it reads as a warning next to status colours).

Treemap file families (both themes): Video `#E8604F`, Image `#2F9E5B`, Audio `#A97BEA`, Archive `#E8A93A`,
Document `#4F86F0`, Program `#35CFE0`, Disk image `#F29BD0`, System `#B9D93A`, Other `#858C97`.
Chosen to be told apart at a glance: closest pair 11.9 in OKLab distance x100 (4.4 before). Never rely on colour alone:
the legend and the hover text name each family.

## Typography
- Segoe UI Variable (Windows default): body 14 px, page titles 26 px semibold, card titles 16 px semibold.
- Big numbers (scores, counters): Rajdhani SemiBold through `HwNumberFont`, bundled in `Assets/Fonts` with its
  licence (SIL OFL 1.1). Never for sentences.
- The "HubWarden" wordmark (Rajdhani bold, "Warden" in Azur) is exported as a vector with the logo.

## Shapes and layout
- Cards: corner radius 12, padding 16 to 20, gap 16 between cards.
- Pills (status, filters): fully rounded, 12 px semibold text on the status colour at about 15% opacity.
- Counters that filter (`KpiCardStyle` + `Controls/KpiContent`): 40 px figure and its label; the active one gets the inset fill + 3 px Azur bar of the drive cards, clicking it again goes back to "All". A zero is always grey: amber or red means there is something to look at. A card for an error state (e.g. Problems) only shows when its count is above zero.
- Header of a tab: the home ring in small (`Controls/AreaRing`, 64 px) with the sector of the tab lit and its score, then title and status, actions on the right.
- Lists: two lines per row (name + status on the right, then grey metadata), selected row = inset fill + 2 px Azur bar.
- Scores: 0-69 critical, 70-84 warning, 85-100 good.
- Home (`Controls/HealthChip`): a ring of five sectors (Storage, Drivers, Vulnerabilities, Registry, Security, clockwise from
  12 o'clock), each filled to its score and wired to the chip in the middle, which carries the overall score. The chip is dark in both themes.
  Areas are listed on the left, the three best actions on the right. Pointing at an area brings out its sector, the chip never changes; a click opens the tab.
  Current runs along the traces only while a check runs, and never when Windows animations are off.
- Home adapts to the window width (ultra-wide, from 1500 view px: a 1920 px screen at 100 %, or zoomed out: flaws and folders in a side column; wide: areas, ring and actions side by side; medium: actions under the ring; narrow: one column;
  Security tiles wrap: six at most, the points to improve first). No card may be cut off.
- Security: In place green, To improve amber, To fix red, Optional and Unknown grey. Optional is a choice of the user: it never counts in the score.
  Each point says what it is, why it matters and what to know first, then opens the right Windows screen. HubWarden changes nothing there.

## Health report (exported file)
One HTML page (`Presentation/Report/HealthReport.cs`), always in the light palette because it is made for paper (A4) too.
- Order: score and actions, summary per tab, programs to update, devices in error, security, drives, largest folders.
- Same words, pills, score and five-sector ring as Home. No script, link or outside file: styles and logo are inside the page.
- Two versions: complete, and to share (no name of the PC, a program, a device or a folder; no antivirus name).

## Shell
- Title bar (56 px): logo mark 34 px + "Hub" / "Warden" (Azur) wordmark at 29 px, "100% local" reminder on the right. No Mica: flat `HwBackgroundBrush` everywhere.
- Icon rail (`Controls/NavRail`, 104 px): Home, Storage, Drivers, Vulnerabilities, Registry, then Help and Settings at the bottom.
  Icon in Azur above its label; selected entry = inset fill + Azur bar. Always the same width, so no page loses room.
- Zoom for the whole app: Ctrl + / Ctrl - / Ctrl 0 and Ctrl + wheel, 50 % to 150 % by 10 %, remembered between runs.
  The content frame is laid out at width / zoom then scaled, so pages reflow; Home picks its layout from the page width.
- On each entry: a counter (e.g. driver updates found) or an amber or red dot when the tab needs attention. No dot when all is well.

## Storage page (called "Disk" before 1.5)
Reference: "Disk" board of the design canvas (client feedback 22/12). List and map get all the height left.
- Header: title + scan status on the left; Choose folder, Scan / Rescan (accent) and a "..." menu (Refresh drives, Export CSV) on the right.
- Drive cards: independent `HwCard` blocks of equal width (`DriveCardLayout`), used share in large Rajdhani figures (green, amber from 75 %, red above 90 %); selected = inset fill + 3 px Azur bar under the card.
- Tabs (`SelectorBar`) under the cards. The list and the map (with its legend) each sit in their own card.
- Narrow list: columns are hidden in this order: modified date, gauge, share %, files (`DiskColumns`). Name and size always stay.
- Line under the map: always one line (a second line would resize the map under the pointer); long paths become `J:\...\folder\file` (`PathShortener`).
- Clean-up tab (`CleanupView`): one box per type of data on the left, content of the highlighted type on the right, total and button at the bottom.
- Tidy up tab (`TidyView`): one box per kind of file on the left with its destination; each file, its destination and the reason on the right. Boxes that delete, involve OneDrive or rest on the file type alone (slide shows, scans) are never ticked in advance.
  Kinds recognised by the content of the files come last under their own header, with a "Read in the text" pill, never ticked in advance.
  Earlier tidy-ups are in the History flyout; the user's own suppliers are typed in a small dialog, one per line.
- Gauges: `GaugeBar`, 6 px, track `HwGaugeTrackBrush`.

- Map: files large enough carry their name in dark ink; the selected one gets a 3 px outline in the text colour (Azur would blend into the map).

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

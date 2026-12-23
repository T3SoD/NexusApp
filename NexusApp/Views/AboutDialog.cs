using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Navigation;
using NexusApp.Services;

namespace NexusApp.Views;

public class AboutDialog : Window
{
    private static readonly (string Label, string[] Changes)[] Changelog =
    [
        ("App  6.16.1  -  Dec 22, 2026",
        [
            "Reference data moves to Star Citizen 5.0 with 105 new craftable blueprints, among them the Skarnov, Model-K2 and Verdict energy weapons, the Hellion pistol, the Raider Camo armor sets and six more Metamaterial Tests. Blueprint unlocks grow by 161 rows, among them the Mercenary Guild, United Resource Workers, the Interstellar Transport Guild and new InterSec, Bounty Hunters Guild and Wikelo contracts. Log receipts for these blueprints now mark owned instead of reading as unrecognized",
            "The Blueprint Library gains two categories: Attachments for barrels, optics and underbarrel lights and lasers, and Utility for mining gadgets and the MaxLift tractor beam. Mission Items now appears in the browse list, and recipes show their salvage, plant and creature ingredients such as Recycled Material Composite and Pouchweed",
            "The lowest contractor rank now reads Applicant, as it does in the game. Nyx I is a mining location for the 23 ores found there, the trade planner lists the Hammerhead at 64 SCU, and the new Interstellar Transport Guild hauling contracts carry their container caps",
        ]),
        ("App  6.16.0  -  Oct 25, 2026",
        [
            "The Mining Codex LOCATIONS list now ranks each body by how often the ore spawns there, from the game's own spawn tables. Each row carries a share bar and a tag: PRIMARY for the ore's own rock, BYPRODUCT (a hollow bar) for ore carried inside another rock, ROC and HAND for gem deposits. Cave sites stay as plain rows",
            "The Starmap selection panel gains a MINING block for planets and moons: primary rocks with their byproducts folded underneath, ROC gems, hand gems and the plant count. Clicking a row opens that ore in the Codex. Pyro moons such as Fuego now carry a mining pin",
            "Reference data 1.5.1 adds the per-body spawn tables. The Codex ROC filter now includes dual-method ores, the method pill reads HAND, and the Key lists the location tags",
        ]),
        ("App  6.15.0  -  Oct 22, 2026",
        [
            "The Blueprint Library forecasts how ore quality changes a crafted item. Each blueprint's detail now has a Sourcing view (how to unlock, bill of materials, where to mine) and a Crafting view, where a slider or a typed number per ore sets the quality you hold and every affected stat reads against a stock craft at Q500, from the game's own crafting curves",
            "A quality bands graph shows how the refined quality you hold maps to the value the bench crafts with, per ore. The results column can collapse to give the detail more room, and the nine starter blueprints now say so instead of showing no unlock information",
            "Reference data 1.5.0 adds the crafting slots, stat curves and quality bands for every blueprint with modifiers",
        ]),
        ("App  6.14.7  -  Oct 19, 2026",
        [
            "Reference data moves to Star Citizen 4.10.2. Thirteen new craftable blueprints arrive, among them the DayBreak and Goliath weapons, the F55 Shadowflux LMG and the Monolith heavy armor set, along with new blueprint unlocks for the Pyro fuel tank contracts, Wikelo missions and the renamed Bounty Hunters Guild bounty tiers",
            "The trade planner lists the Constellation Mk V Centaurus with its 240 SCU hold. Component labels cover the RSI Discovery Month components, and the Iasi hauling contracts carry their container caps",
        ]),
        ("App  6.14.6  -  Sep 4, 2026",
        [
            "Fourteen craftable blueprints the game defines without a type now import: the collector materials (Metamaterial Tests, Probe, TH-01 Propulsor) under a new Mission Items category, and the ore pods and cutter modules under Ship Components. Their log receipts now mark owned instead of reading as unrecognized",
        ]),
        ("App  6.14.5  -  Sep 4, 2026",
        [
            "Component names can now carry their size, class and grade, so Mirage reads Mirage - S1 - Stealth - A. A three-way Settings choice starts Off, labels the Blueprint Library only, or labels every surface that names a component, and takes effect the moment you flip it",
        ]),
        ("App  6.14.3  -  Sep 4, 2026",
        [
            "Reference data moves to Star Citizen 4.10. Eight new craftable blueprints arrive, among them the SecondWind and Snow Camo armor sets and the Comer and Hart scraper modules, along with 241 new blueprint unlocks covering the new Foxwell contracts, United Wayfarers Club refueling work and Wikelo missions",
            "The RS Decoder keeps up with 4.10 rock packs. Packs now spawn far past the old per-rarity rock counts, so a large ping used to decode to nothing; the decoder now reads any pack size and ranks every candidate by fit, with the rock count beside each match",
        ]),
        ("App  6.14.2  -  Aug 20, 2026",
        [
            "Nexus now runs on .NET 10, the long-term supported platform through 2028. Every bundled dependency moves to its current security-patched version, clearing a known vulnerability in the bundled SQLite component. Nothing to install: Nexus keeps bundling its own runtime",
            "Hauling missions from Headhunters, Ling Family Hauling and Covalex Independent Contractors now show their company, route shape and container size instead of an Unknown company card",
            "Levski is on the starmap. The landing zone anchors in the Glaciem Ring fifteen million kilometres from the Nyx star, distances to it read as real numbers, and every refinery in the game now places",
        ]),
        ("App  6.14.1  -  Aug 17, 2026",
        [
            "The Operations tab is rebuilt as a SYSTEM VIEW. A live starmap holds the centre of the page with a YOU ARE HERE locator, and the refinery queue, auto-load countdown, hangar, wallet and profit trend stand around it as instruments rather than tables",
            "The overlay HUB tab is rebuilt as VITALS - a session line reading LIVE or OFFLINE with your channel and location, three mini cards for refinery, auto-load and hangar, and a LEDGER holding your wallet, session profit and a seven-day bar strip",
            "Where you are now has exactly two states everywhere. While the game runs a location reads live, and once it closes the same surface dims to a grey Last known, so history is never dressed up as a live fact",
            "Distances step back when the game is closed. Anything measured from your position - sell distances, proximity tags, nearest-first ordering - withdraws instead of measuring from a stale place, and returns the moment a session is live. Stop lists order by place in the meantime",
            "The dedicated starmap opens on the same tilt and slow drift as the Operations view, and hands you the controls the moment you touch the map",
        ]),
        ("App  6.14.0  -  Aug 10, 2026",
        [
            "Trade and Cargo Hauling are now two halves of one job. Trade is where you find work: the planner, SELL LOAD and MARKET. Cargo Hauling is where you do it, holding your accepted routes alongside your contracts, the auto-load countdown, and the money",
            "Pinning a route became ACCEPTING one. An accepted route is work you have taken on, and it corrects itself: accept 750 SCU of scrap, buy only 680, and the route rewrites its own quantity and profit from what the game actually recorded. Selling the cargo closes it out, or you can delete it yourself",
            "Money reads as a conversion instead of a loss. A LIQUID / IN CARGO / EXPECTED bar shows that the money you spent is sitting in your hold, not gone, so buying well no longer makes the session look like it lost money",
            "Cargo Hauling gained a merged STOPS list, where every place shows everything that happens there at once - collect, deliver and sell - plus THIS RUN PAYS and a COMMITTED figure for the SCU your accepted work needs against the ship you fly",
            "Auto-load timers. Buying or selling with auto-load opens a countdown showing the commodity, the amount, where you bought it, and how long is left. Timings were calibrated against real kiosk readings, and entries survive restarting Nexus",
            "Non-commodity kiosk spending now reaches the ledger, so buying a ship, armour or components shows up as a named purchase rather than an unexplained drop in your wallet",
            "Trade filters became a row of chips, one per setting, each opening just that control. A chip shows its value and lights amber only when it is actually narrowing your results, so a setting doing nothing can no longer look like one that is",
            "USE WALLET is now a switch. Leave it on and your planner budget follows your wallet as it moves, instead of needing to be pushed across by hand",
            "Route planning uses the box sizes each kiosk actually stocks, read from the game as you open the counter, rather than one list per commodity that assumed every terminal was the same",
            "The X button can minimize or hide Nexus to the notification area instead of closing it, set on the Interface tab",
            "New Export Game.log on the Diagnostics tab, for attaching to a bug report. Pick a date range, and past sessions are included, with your handle, account ids and IP addresses removed unless you say otherwise",
        ]),
        ("App  6.13.4  -  Aug 6, 2026",
        [
            "New aUEC wallet - open your mobiGlas in game and Nexus reads your balance, then keeps a running estimate between reads using the kiosk trades it already tracks. Set the scan region in Settings, the same way you set the RS and contract regions, with an optional on-screen box so you can see what is being read",
            "Money that arrives or leaves without a matching commodity trade is listed as Untracked Income or Untracked Purchase, so a contract payout or a ship purchase is visible in the ledger. These rows are never counted into session or all-time trading profit, which stay pure trading figures",
            "When a contract completes shortly before a wallet read, the untracked income row carries that contract's name instead of a bare amount, so payouts are identifiable at a glance",
            "The wallet reads out in three places - a WALLET pill in the header (replacing the auto-scan pill), a wallet card on Operations, and a wallet line on the overlay TRADE tab - each showing a state light for tracking, aging, or game offline",
            "New SESSION PROFIT card on the TRADE tab - Nexus reads your commodity buys and sells from the game log and shows what the session actually made, with an ALL-TIME TRADING PROFIT card and a daily history behind it",
            "Ledger rows name the commodity you traded, carry aUEC units, and stamp where the trade happened",
            "Route cards are rebuilt around a financial rail, and a new RANK BY ROI mode ranks routes by return on the money you put in, on both the desktop and overlay planners",
            "Trade data pills share one age grammar, routes re-rank when you move in game, and the pills show an offline light when the game is not running",
        ]),
        ("App  6.13.3  -  Aug 3, 2026",
        [
            "Routes rank on the quantity a terminal can actually supply, so a listing with almost no stock no longer ranks as though it could fill your hold",
            "Refreshed trade data sources, a fuller ship list for the planner, and container-planner cleanup",
        ]),
        ("App  6.13.2  -  Aug 2, 2026",
        [
            "The overlay TRADE tab gets a PLANNER mode - a mini route planner with the MANIFEST layout, so you can rank and pick a run without leaving the game",
            "Commodity fields across the trade tabs are type-or-browse, and the planner gains a commodity filter",
            "The LOCATION readout moved into the dock operator panel, where it stays visible across tabs",
        ]),
        ("App  6.13.1  -  Aug 1, 2026",
        [
            "Maintenance release - repository and documentation housekeeping only, with no changes to how the app behaves",
        ]),
        ("App  6.13.0  -  Aug 1, 2026",
        [
            "New MAP tab - an interactive starmap of Stanton and Pyro with a player marker driven by your live in-game position, orbit rings, zoom, and location search",
            "Map layers for MY HAULS and MY ORDERS, and guides, planner legs, and Mining Codex entries can all open their place on the map",
            "Pinned trade routes persist between sessions, several routes can be pinned at once, and each pin can be closed from the overlay itself",
            "The overlay gains a TRADE tab with its own dock icon and Flight Band cards, and it follows your live location as you fly",
            "Routes can rank by profit per gigameter, and price surfaces know where a price is so you can click through to it",
            "Operations says where you are and sorts haul stops nearest first, and the REMAINING column ticks down live",
            "The update check now runs on every launch instead of once a day, so a new version is offered as soon as it exists",
            "Blueprint names still resolve when a text mod reorders the words, and the Blueprint Library shows how many people in your network own each one",
        ]),
        ("App  6.12.1  -  Jul 31, 2026",
        [
            "The route planner has a ROUTE section - pick a starting location and a destination from the same list, with a LIVE button that snaps the start to where you are standing",
            "New DEMAND AT DESTINATION filter - keep only routes where the buyer wants at least one full trip, or twice a full trip, so a stale listing is less likely to waste the run",
            "New RANK BY toggle - rank routes by total profit, or by profit per SCU to surface high-margin runs that need only a small hold, with an aUEC/SCU tag on every row",
            "Planner filters stay pinned in place while you scroll the results, and the budget re-ranks routes as you type instead of waiting for you to click away",
            "Trade rows show the largest container size a terminal sells, and warn when it is smaller than your ship's best box",
            "The origin picker lists only locations that actually trade, and the location chip now reads your in-game position by its real name",
            "The UEX and SC Trade Tools freshness pills moved above the tab strip, where they stay visible on every trade view",
        ]),
        ("App  6.12.0  -  Jul 30, 2026",
        [
            "New TRADE tab - plan commodity runs three ways: a route planner that ranks what a trip really pays with your ship and budget, a sell lookup that ranks buyers for the cargo you are carrying, and a sortable price browser; built on UEX community data behind the same market-data consent as prices",
            "Trade rows carry trip-coverage bars (green covers your full trip, amber at least half, red under half), proximity tiers, star-system tags, and real distances in gigameters read from the game's own map data",
            "Your in-game position feeds the planner - FROM HERE ranks only routes you can start from where you stand, ANYWHERE is one click away, and one click fills the sell lookup from your latest completed refinery work order",
            "Optional SC Trade Tools cross-check, off by default - a Settings toggle compares UEX prices against SC Trade Tools community listings, marks agreeing rows CORROBORATED and conflicts SOURCES DISAGREE, and surfaces SCT-only buyers, refreshing about every six hours",
            "The price browser shows the game's real inventory levels (OUT OF STOCK through MAX INVENTORY), and the UEX and SCT pills carry a freshness light - green under a day old, amber older, red before the first data arrives",
            "Nexus now follows the game channel you actually launch - LIVE, HOTFIX, or PTU - switching automatically, tagging sessions and shards with their channel, and keeping blueprint recording to installs you have approved",
            "Launching Nexus while it is already running brings the existing window back to the front instead of opening a second copy",
            "The TRADE tab gets its own balance-scale dock icon, and typed text, open menus, and expanded rows now survive the hourly market refresh",
        ]),
        ("App  6.11.0  -  Jul 28, 2026",
        [
            "Import owned blueprints from SCMDB - the Blueprint Library's new Import from SCMDB reads an SCMDB export file, previews exactly which blueprints will be marked owned, and applies only when you confirm",
            "Overlay quick settings everywhere - a gear in the overlay header opens the same quick settings the ghost rail has (ghost mode, click-through, opacity, rail size), and the opacity and rail sliders nudge with the mouse wheel",
            "Ghost mode's rail can now be sized on its own, 75 to 150 percent, separate from the panels; the collapsed rail no longer pulses or counts scans",
            "Settings has a new UPDATES tab holding app updates and market data, leaving Diagnostics to the troubleshooting tools",
            "The SESSION chip warns in amber when no Game.log can be found and clicks through straight to the Game settings",
            "Ready-to-collect work orders now show the same green everywhere - the dashboard used to show amber",
            "Faster and steadier under the hood - one shared Game.log reader instead of three, settings keep a backup and recover from corruption, diagnostic snapshots scrub your Windows user folder, and database hiccups no longer crash the app",
            "Small polish throughout - clickable dashboard tiles, hover feedback on chips and links, brighter placeholder text, a wider grab area for the scan history divider, and a two-tap confirm on clearing scan history",
        ]),
        ("App  6.10.2  -  Jul 27, 2026",
        [
            "Ghost mode - a new Settings toggle collapses the overlay to a slim icon rail; click a glyph to slide that tab out beside it, click it again to collapse back",
            "Scans that land while the rail is collapsed pulse the SCAN glyph with a count instead of opening anything, and the rail's gear opens quick settings in-game (ghost mode and opacity)",
            "Executive hangar timer - the contested zone guides and the overlay GUIDES tab show the hangar lights and an opens-in / closes-in countdown, with a re-anchor button for after game patches",
            "All contested zone guide maps replaced with sharper versions, plus two new guides: PYAM-EXHANG-0-1 and PYAM-SUPVISR-3-4/5",
            "Settings descriptions now sit flush left instead of drifting toward center",
        ]),
        ("App  6.10.1  -  Jul 27, 2026",
        [
            "The overlay tabs are redesigned - each tab is now an icon, and the active one expands into an amber pill with its name",
            "Ready-order and haul counts now sit as small chips on the REFINERY and HAULING icons instead of widening the tab titles",
            "Point at any overlay icon to see its name in a small chip below it",
            "The overlay switches tabs with a short animation - Reduce animations in Settings turns it off",
        ]),
        ("App  6.10.0  -  Jul 27, 2026",
        [
            "Live market prices, off by default - turn them on and Nexus shows refined sell prices from UEX community data on the RS decoder, the Mining Codex, the Refinery Tracker, and the overlay scan cards, refreshed about once an hour",
            "Every price carries its age, and prices from an older game patch are grayed with a patch tag - Nexus never presents stale community data as current",
            "The Mining Codex dossier leads with a value section - best sell price and refinery yields together, with the longer sections collapsed until you need them",
            "A market chip in the top strip shows the last price refresh at a glance, and an optional sell column in the Codex list can be switched on for comparing ores",
            "Prices are cached on your computer - Nexus works offline from the last snapshot and says how old it is",
        ]),
        ("App  6.9.0  -  Jul 26, 2026",
        [
            "The portable version now installs updates itself - click Install update and Nexus verifies the files again, swaps them in place, and restarts as the new version",
            "Every update file is checked against the signed manifest before it lands, and an interrupted update is undone automatically the next time Nexus starts",
            "Locations that do not allow the self-swap (a protected folder, a network drive) get a guided manual update - Nexus unpacks the new version and opens both folders for one quick copy",
            "The portable README now explains the update flow",
        ]),
        ("App  6.8.1  -  Jul 26, 2026",
        [
            "Clearer update messages - a failed update check now says why, in Settings and in the log: the release is not signed yet, the signature is missing, or the connection failed, instead of a raw error code",
        ]),
        ("App  6.8.0  -  Jul 26, 2026",
        [
            "New: Mission Guides - browse zoomable maps and tactical reference guides right in Nexus, in a new dock page and a GUIDES tab in the in-game overlay",
            "The guide viewer zooms to your cursor with the scroll wheel, drags to pan, and double-clicks back to a full fit; all guides ship inside the app, fully offline",
            "Community guide artwork is credited on the Mission Guides page",
            "Small polish across the status strip and dialogs",
            "Maintainer tooling - the update signing key is now passphrase protected",
        ]),
        ("App  6.7.0  -  Jul 25, 2026",
        [
            "Optional update checks - say yes once and Nexus looks for new versions at every startup and shows a notice when one is out",
            "Every update is verified end to end - nothing downloads or installs without a click, and anything that fails the signature check is refused and deleted",
            "New in Settings > Diagnostics: Updates - the automatic-check switch, a Check now button, and the download or install action",
            "The privacy documents now match - offline by default, GitHub only when you allow it, nothing about you is sent",
        ]),
        ("App  6.6.2  -  Jul 24, 2026",
        [
            "Cleaned the mining reference data - removed duplicate racing blueprint cards, unlock listings for missions that no longer exist in Alpha 4.9, and a stray placeholder faction header",
            "The portable download is reorganized - extracting now gives you one folder with the app and README easy to find, instead of hundreds of loose files",
        ]),
        ("App  6.6.1  -  Jul 24, 2026",
        [
            "Beta feature update - the Cargo Planner's ship hull holograms now ship with the app",
        ]),
        ("App  6.6.0  -  Jul 24, 2026",
        [
            "New in Settings: App scale and Overlay scale - grow the whole interface from 100% up to 150% in 5% steps for high-resolution displays; App scale enlarges the main window and every dialog, Overlay scale enlarges the in-game overlay and its work order flyout",
            "Settings is now organized into tabs - GAME, DIAGNOSTICS, and INTERFACE, with the red DATA tab set apart on the right - so you see one category at a time instead of one long scroll; Nexus reopens the tab you left off on",
            "A small amber dot on the GAME tab warns when Nexus cannot find your Game.log",
            "Clearing saved data now asks with a proper Nexus-styled confirmation instead of a bare Windows dialog",
        ]),
        ("App  6.5.1  -  Jul 21, 2026",
        [
            "Beta program update - expanded the tester roster",
        ]),
        ("App  6.5.0  -  Jul 21, 2026",
        [
            "Nexus now survives the display errors that follow a Star Citizen crash - instead of stacking error dialogs, it quietly restarts itself once and carries on; if the display fails again right away, a plain dialog explains what happened and what to do",
            "New in Settings > Diagnostics: CPU rendering - a compatibility switch for machines where game or driver crashes keep breaking Nexus's window; Nexus draws with the CPU instead of the graphics card at a small CPU cost, taking effect on the next launch",
            "Crash messages now say whose fault it was - a Nexus bug asks you to send the snapshot that fixes it, while a Windows display error points at the game or driver and the CPU rendering switch",
            "The app log tells a fuller story for bug reports - it records your display adapter and driver version at startup, display and power changes, when the Star Citizen process stops running, and a clean-shutdown marker",
            "Nexus now keeps one previous log file when the log resets on its 72-hour cycle, so crash evidence from a few days ago still reaches the diagnostic snapshot",
        ]),
        ("App  6.4.2  -  Jul 18, 2026",
        [
            "Updated for Star Citizen Alpha 4.9 - 59 new craftable blueprints including the SecondWind armor and weapon sets, BUL-H4 superheavy armor, the Hazard-Zone repeaters, Vendetta HMG, CQ7 Rifle, the Strata Levski Edition mining armor, and the Artimex Chairman's Club set",
            "New blueprint sources: Recco Battaglia contracts (mining, salvage, and recovery missions) and the Orison Relief event - six point tiers under Crusader Industries plus fabrication orders under Foxwell Enforcement",
            "Mirai racing flight suits and helmets follow their 4.9 rename to the Neutrino Racing line",
            "Mining reference data verified current for 4.9 - ore stats and scan signatures unchanged; in Nyx, Glaciem Ring no longer spawns Aluminium deposits and Keeger Belt no longer spawns Iron",
            "Hauling contract caps updated, including the Orison Relief hauling missions",
        ]),
        ("App  6.4.1  -  Jul 11, 2026",
        [
            "Fixed: the overlay opened at 20% opacity every launch instead of your saved setting - the slider's startup coercion was overwriting the stored value before it could be restored",
        ]),
        ("App  6.4.0  -  Jul 11, 2026",
        [
            "The Mining Codex ore dossier now opens with a live hologram - a slowly rotating wireframe crystal shaped by the ore's class, ringed by its deposit composition in the ore's rarity color with byproducts in cyan; it pauses while the game has focus and goes fully static under Reduce Animations",
            "Scan results now show what a rock can contain - the RS Decoder (main window and overlay) lists each match's deposit composition under a Can Contain heading, with the best match open automatically and other matches a tap away",
            "Scan results also show the best refinery for each ore with its yield modifier, plus an S to C tier chip, and the overlay cards gained an add-to-cart button",
            "Run your refinery from the overlay - create a quick work order with a running timer without leaving the game, mark ready orders collected, and the REFINERY tab shows a live ready count",
            "The overlay HUB now leads with ready-orders and haul-progress tiles; the session blueprint count lives in the Collection Log header",
            "Hauling: each contract card shows its max container size, a status line explains what the last contract scan found, and Clear All plus per-haul removal now ask Sure? before acting",
            "The overlay remembers itself - opacity, position, size, active tab, and history height all persist across sessions; the shopping tab updates live; Escape clears the scan input instead of hiding the overlay; the Refinery Tracker flyout now matches the overlay's click-through in FPS and flight",
            "Motion polish across the app - scan results lock on with a reticle snap, the Operations dashboard counts up on entry, blueprint drill-down slides directionally, dialogs ease in and out, and every animation honors Reduce Animations (two that ignored it are fixed)",
            "Beta feature improvements, currently in limited testing",
        ]),
        ("App  6.3.1  -  Jul 09, 2026",
        [
            "Blueprint import and auto-track now recognize ship components renamed by any community localization pack, even when your localization file is missing or from a different pack version - the importer finds the official component name inside the custom string",
            "New unmatched_blueprints.log (next to nexus.log) records every blueprint receipt the app could not recognize, with the context needed to fix it - and rides along in the diagnostic snapshot",
            "The unrecognized-blueprints report now shows whether your localization file loaded, how many names it mapped, and where the app looked for it (Settings override or auto-detected next to Game.log)",
            "Changing the localization file path now takes effect immediately for live blueprint tracking, no restart needed",
        ]),
        ("App  6.3.0  -  Jul 05, 2026",
        [
            "Mining Codex now shows, for each ore, where else it turns up as a byproduct (which other ores' rocks also yield it, with the percentage band and spawn chance) and what its own rock yields when you mine it",
            "New Mining Profile in the Mining Codex: the optimal charge window plus instability, resistance, explosion risk, and cluster density for every ship ore, and a metal, mineral, or gem class on each resource",
            "The scan overlay now passes clicks through to the game while the cursor is hidden in FPS and flight, so it no longer blocks interaction; toggle it in Settings",
            "Blueprint Library search now keeps your term visible with a clear button, and results respect the owner filter",
            "Crafting amounts under 1 SCU now display in cSCU so small quantities are readable",
            "The diagnostic snapshot now redacts your Windows username",
        ]),
        ("App  6.2.1  -  Jul 05, 2026",
        [
            "Beta feature improvements - Railen and Constellation Taurus, cargo tilt/rotation",
        ]),
        ("App  6.2.0  -  Jul 04, 2026",
        [
            "Added beta features, currently in limited testing",
        ]),
        ("App  6.1.0  -  Jul 03, 2026",
        [
            "Mining Codex now shows scan signatures for hand-minable and vehicle-minable ores (RS 3,000 hand, RS 4,000 vehicle); the RS Decoder still matches ship ores only, so rock scans decode exactly as before",
            "Two new resources in the codex: Carinite (Pure), hand-minable at Hathor Caves in Nyx, and Pressurized Ice, the refined commodity cooler recipes consume",
            "Event blueprints now show how to unlock them - the XenoThreat 2 reward ladder appears in the blueprint library as six point tiers (18,000 to 120,000 event points) under Foxwell Enforcement, covering all 25 event blueprints including the FR-66 and FR-76 shields and the NDB repeaters",
            "Blueprint unlock listings refreshed for 4.8: system availability corrected on about 140 listings, 38 outdated listings removed for missions that no longer award those blueprints, and the Citizens For Prosperity sabotage mission now shows its proper title",
            "Blueprint identification under community localization presets now covers every craftable item (previously ship components only), so renamed blueprints resolve to their official names across weapons, armor, and gear; multitool attachment names corrected",
            "Fixed: the shard chip could show your previous session's shard as live when Nexus started while the game was closed; shard leave detection also updated for Star Citizen 4.8's session log format",
        ]),
        ("App  6.0.2  -  Jul 02, 2026",
        [
            "Updated the trademark notice in About > Legal, the README, and the release notes to Star Citizen's official Fan Kit wording",
            "Added the Star Citizen Made By The Community mark to the project README and its gameplay screenshots",
        ]),
        ("App  6.0.1  -  Jul 02, 2026",
        [
            "Updated for Star Citizen patch 4.8.3 - blueprint unlock data refreshed: 11 new missions now award blueprints (Rayari, United Wayfarers Club, Vaughn, Citizens For Prosperity, Headhunters, and Wikelo contracts), plus expanded reward pools on existing missions",
            "Shubin's Lrg. and XL ore purchase orders now unlock 57 more blueprints between them, including most mining lasers and scan modules",
            "System availability corrected for several unlock missions",
            "Mining reference data (resources, recipes, locations) verified current for 4.8.3",
        ]),
        ("App  6.0.0  -  Jul 02, 2026",
        [
            "Complete UI overhaul - Nexus is now a MOBIGLAS-style HUD: amber-on-void look, chamfered panels, and every page rebuilt, with an app dock of animated module icons replacing the old sidebar",
            "New Operations dashboard - the landing page shows your last scan, refinery queue, cargo in transit, session blueprints, and network coverage at a glance, with links into every module",
            "Overlay rebuilt around five tabs - HUB (a read-only status glance: scan lights, blueprints collected, server and shard), SCAN, REFINERY, SHOPPING, and HAULING",
            "Session Tracking and blueprint auto-collect are now always on - no toggles to remember; the GAME SESSION and BLUEPRINTS pills in the header show the live state",
            "New welcome tour - a 14-step orientation of the whole app, replayable from Help - plus a rebuilt help guide covering every module, including Cargo Hauling and Operations",
            "The Nexus mark is now animated - the mining beam fires down and sparks fly, in the app header and the overlay",
            "One look - the theme picker is gone; Nexus ships a single design, and the app icon is teal everywhere including the taskbar",
            "Quieter by design - popup notifications removed; feedback lives in the HUB counts, dock pills, and scan-box flashes",
            "Settings is now a module in the dock - Game.log paths, RSI handle detection, diagnostics, reduce animations, and a 24-hour clock",
        ]),
        ("App  5.6.0  -  Jun 27, 2026",
        [
            "New: Cargo Hauling. Nexus reads the hauling contracts you accept from Star Citizen's Game.log and tracks them in a new Hauling tab (main window and overlay), with a consolidation view of what to load and drop at each stop across all your active hauls. Fully automatic, no manual entry.",
            "New: Contract details by screen scan. Point Nexus at the in-game Contracts panel and it reads each contract's reward, contractor, and cargo and shows them on the matching haul. Hauling uses its own yellow scan box, separate from the magenta mining (RS) box, so the two never interfere.",
            "New: Server and shard tracking on the overlay Hub. See your current shard and the recent ones you were on; your hauls clear automatically when you change or leave a shard.",
            "Improved: the overlay's STATS tab is now the Hub, and gathers every auto-scan control in one place. Scan toggles are clearly labelled for mining (RS) versus contracts.",
            "Improved: auto-scans pause while both Nexus and Star Citizen are in the background, and resume when you switch back, so Nexus isn't scanning other apps.",
            "Improved: Settings now lets you set your Game.log and global.ini file locations, and notes which features need them.",
        ]),
        ("App  5.5.2  -  Jun 27, 2026",
        [
            "Fixed the scan region on multi-monitor setups. You can now draw the scan box and read the RS value on any monitor, including a second monitor running at a different display scale from your main one (it previously only worked on your primary monitor). After updating, draw your scan region once.",
            "Fixed \"Set scan region\" stacking dimming layers and darkening the screen when clicked repeatedly. A second click now closes the draw prompt instead.",
            "Fixed the App Log Monitor getting stuck on a single line. It records a full running history again, so the diagnostic snapshots you send when reporting a bug are complete.",
        ]),
        ("App  5.5.1  -  Jun 23, 2026",
        [
            "Improved - Session Tracking now recognizes blueprints even when a localization mod has renamed them in-game. Point Nexus at your global.ini (it auto-detects one sitting next to your Game.log) and renamed names are translated back to their official ones during import, so those blueprints still get marked as owned. Read-only; Nexus never changes the file.",
        ]),
        ("App  5.5.0  -  Jun 22, 2026",
        [
            "New - Blueprint Network: share which blueprints you own with friends or your org by trading offline library files, and see who in your group owns what - per-blueprint coverage, gaps nobody has yet, and the blueprints only one person holds. Group people into Friends/org lists, filter the view to any single person, and (for a whole org) let a coordinator merge everyone into one roster the group imports just once. Fully offline - you exchange the files yourself; nothing syncs, no account, no servers.",
            "Blueprint Network - when you export your library, Nexus shows exactly what the file shares (your owned blueprints, and your RSI handle or a nickname) before you save it; your RSI handle is read from Game.log read-only, and you can use a nickname instead.",
            "Blueprint Network - manage your groups from the scope bar, including deleting groups you no longer need (the people you've imported are kept).",
        ]),
        ("App  5.4.6  -  Jun 22, 2026",
        [
            "Minor backend changes",
        ]),
        ("App  5.4.5  -  Jun 22, 2026",
        [
            "Auto-scan is now opt-in - it starts off and you switch it on in the overlay's SCAN tab, so Nexus only captures the screen when you ask it to; the SCAN tab's controls were redesigned as on/off switches to match the STATS tab",
            "New Diagnostics tools in Settings (cog) - an App Log Monitor shows Nexus's own activity live, and a Save snapshot button bundles app info and the log into one file you can send in when reporting a bug; the crash message now points here",
            "More detailed troubleshooting logs behind the scenes - Nexus notes what you click, which window has focus, and when it's scanning (never any game data or window titles), so problems like being tabbed out mid-session are easier to pin down; the log caps its own size and refreshes every few days",
        ]),
        ("App  5.4.4  -  Jun 22, 2026",
        [
            "Fixed the overlay occasionally tabbing you out of Star Citizen during a session - the \"blueprint collected\" toast no longer steals focus from the game",
            "Session Tracking - the Game.log location you set is now remembered across restarts instead of reverting to the default C: path, so non-default Star Citizen installs stay put (portable and installer alike)",
        ]),
        ("App  5.4.3  -  Jun 22, 2026",
        [
            "Mining data - added the Antium Arms Maroon armor blueprint (it was missing from the source data), so it's now in the Blueprint Library and gets recognized when you import owned blueprints from your logs",
        ]),
        ("App  5.4.2  -  Jun 22, 2026",
        [
            "Session Tracking - importing owned blueprints from past logs now recognizes the painted/skinned weapon variants that were previously skipped, so they get collected too: Arclight, Atzkav, Coda, Devastator, Fresnel, Novian, Parallax, Pulse, Yubarev, and Zenith",
            "Session Tracking - the import summary now lists every blueprint in full (no \"…and X more\"), reliably flags when the StarStrings mod is in use, and the Copy/Export of unrecognized names includes the full log line for each so they can be reported and fixed",
        ]),
        ("App  5.4.1  -  Jun 21, 2026",
        [
            "Session Tracking - when importing owned blueprints from past logs, Nexus now shows the names it couldn't recognize and lets you Copy or Export them, so you can send them in to get them added",
        ]),
        ("App  5.4.0  -  Jun 21, 2026",
        [
            "New Session Tracking (Beta) - Nexus can read Star Citizen's Game.log to automatically mark blueprints Owned the moment you receive them in-game, so your library fills in as you play",
            "Import owned blueprints from past logs - scan your previous sessions in one pass and mark everything you've already collected, after a preview and confirmation",
            "New STATS tab in the overlay - a live THIS SESSION tally of blueprints collected, with a feed of what was just added; start or stop tracking right there",
            "New Settings dialog - a cog button in the top-right now gathers your theme, the Game.log monitor, and the clear-saved-data action in one place",
            "Reads the log read-only - Nexus never writes to or modifies any game file and reads no game memory, so it stays EAC-safe",
        ]),
        ("App  5.3.2  -  Jun 20, 2026",
        [
            "Armor blueprints group cleaner - every paint and skin variant of a piece now collapses into one entry (for example, all Antium Helmet skins), instead of some grouping and some appearing as separate rows",
            "Browse owned and not-owned blueprints by category - the Owned and Not owned filters now use the same Browse → category → blueprint drill-down as All, rather than one long flat list",
            "The breadcrumb trail now stays pinned at the top of the list as you scroll, so you can always see where you are",
        ]),
        ("App  5.3.1  -  Jun 20, 2026",
        [
            "Faster startup - the app no longer fully parses its mining database on every launch, only when the data actually changes",
            "Smoother Mining Codex filtering - the list now updates when you pause typing instead of rebuilding on every keystroke",
            "Friendlier error handling - unexpected errors show a clear message and are written to a local log file (%AppData%\\NexusApp\\logs) for troubleshooting",
            "Updated app icon - the taskbar and installed-app icons now use the teal Nexus logo",
        ]),
        ("App  5.3.0  -  Jun 20, 2026",
        [
            "Redesigned the Blueprint Library - a selected blueprint now opens as a schematic sheet, with a category eyebrow, large title, and quick read-outs for ingredient count and total cost",
            "Ingredients are now a clean Bill of Materials - rarity-coded, with right-aligned quantities and a running total in SCU",
            "New Blueprint Manifest on the landing view - see how many blueprints you own overall and a completion bar for each category",
            "Clearer drill-down - a clickable breadcrumb trail replaces the single back button, carrying each category's colour as you navigate",
            "Calmer ownership in the list - owned blueprints show a quiet green tick at rest, with the full Owned toggle appearing on hover; the detail panel keeps the prominent toggle",
            "Fixed blueprint unlock missions running off the edge - long mission lines now wrap correctly",
        ]),
        ("App  5.2.0  -  Jun 20, 2026",
        [
            "Track which blueprints you own - mark any blueprint as Owned right in the Blueprint Library, with a toggle on each row and a button in its detail panel, so you no longer have to check in-game",
            "Filter the Blueprint Library by All, Owned, or Not owned, with a live owned count; the filtered view groups your blueprints under their categories",
            "New Clear saved data button under About - wipes your owned blueprints, shopping cart, work orders and pinned resources after a confirmation prompt (your theme and the mining reference data are left untouched)",
        ]),
        ("App  5.1.2  -  Jun 19, 2026",
        [
            "Updated for Star Citizen patch 4.8.2 - mining reference data verified current for the new patch",
        ]),
        ("App  5.1.1  -  Jun 11, 2026",
        [
            "Redesigned the welcome tour - a caption now sits beside each control it points at, instead of a centered dialog, in a shorter and clearer walkthrough",
            "Redesigned the in-app User Guide - a searchable two-panel browser with each topic's key controls called out up top",
            "User Guide fixes - corrected the start/stop scanning buttons, updated the Refinery Tracker control reference, and added an Appearance section covering themes",
        ]),
        ("App  5.1.0  -  Jun 11, 2026",
        [
            "Choose your look on first launch - a new welcome picker lets you start in Luxury Gold or Classic teal before the app opens, with no restart",
            "The Refinery Tracker flyout now follows your theme - its panel was previously stuck on the gold look while in the Classic theme",
            "Fixed the Classic theme logo and app icon showing a dark square behind them",
        ]),
        ("App  5.0.1  -  Jun 10, 2026",
        [
            "Housekeeping - the project and its downloads dropped the version number from their names (the portable download and its program are now NexusApp); your existing settings, work orders and history carry over automatically",
        ]),
        ("App  5.0.0  -  Jun 10, 2026",
        [
            "New Luxury Gold theme - a refreshed near-black and warm-gold look with the Outfit typeface throughout",
            "Classic theme preserved - switch between the new Luxury Gold and the original v4 slate-and-teal style under About > Appearance (applies on restart)",
            "Every screen redesigned - the RS Signal Decoder leads with a results dashboard, the Refinery Tracker shows work orders as status cards, the Mining Codex is a two-panel browser, and the Blueprint Library has a cleaner layout",
            "Blueprint Library reorganized - browse blueprints by category instead of scrolling one long flat list",
            "Click-through navigation - jump from a resource to the blueprints that use it and on to each of their ingredients",
            "Floating overlay restyled to match the new look",
            "Mining data - added Pressurized Ice to the cooler and ship-weapon recipes that were missing it",
        ]),
        ("App  4.4.1  -  Jun 10, 2026",
        [
            "Updated mining data - removed duplicate blueprint entries and restored missing crafting ingredients so blueprint recipes and resource lists read accurately",
            "Corrected several blueprint recipes and ingredient units",
        ]),
        ("App  4.4.0  -  Jun 06, 2026",
        [
            "The welcome tour is now a full-app guided tutorial - it walks you through the RS Signal Decoder, scan results and history, the floating overlay and auto-scan, the shopping list, the Blueprint Library, the Mining Codex, and the Refinery Tracker, with a pulsing ring pointing out each control as you go",
            "Replay the full tour any time from the Help (?) window",
        ]),
        ("App  4.3.0  -  Jun 05, 2026",
        [
            "New first-run welcome tour - interactive overlay coach marks walk you through the app the first time you open it",
        ]),
        ("App  4.2.2  -  Jun 04, 2026",
        [
            "Minor framework changes and behind-the-scenes maintenance",
        ]),
        ("App  4.2.1  -  Jun 03, 2026",
        [
            "About dialog now links to the Nexus source on GitHub - click the Source line to open the repo in your browser",
        ]),
        ("App  4.2.0  -  Jun 02, 2026",
        [
            "Recent scan history now has a filter - choose All, Exact + Close, or Exact only in both the main app and the overlay",
        ]),
        ("App  4.1.0  -  May 31, 2026",
        [
            "Auto-scan - reads RS values directly from the screen while you play; draw a region once and it updates every ~0.5 seconds automatically",
            "Fixed OCR misses on RS values in the 2,000-9,999 range where the thousands comma was read as a space",
            "Shopping cart highlights - scan result cards and history entries now show a teal IN CART / CART badge and background tint when the resource is in your shopping list",
            "Overlay redesigned with a SCAN / ORDERS / SHOPPING tab strip replacing the crowded button row",
            "Recent scan history redesigned as a clean text log - colored diamond, resource name, RS value",
            "Scan box indicator hidden by default on launch",
            "Keyboard shortcut reference removed from the sidebar",
            "Recent Scans clear button now correctly clears history (was clearing the scan input)",
        ]),
        ("App  4.0.0  -  May 30, 2026",
        [
            "Full rewrite in C# + WPF - native Windows app, no Python runtime required",
            "SQLite database backend - all resource, blueprint, location, and refinery data stored locally",
            "Windows.Media.Ocr - native WinRT OCR engine replaces Python winsdk wrapper",
            "RS multi-node matching - correctly identifies 1-6 node readings (e.g. 6800 → Lindinium ×2)",
            "Blueprint detail panel - search blueprints and view full ingredient lists with rarity-colored cards",
            "Reference tree blueprints - expand any resource to see all blueprints that use it, grouped by category",
            "Lazy-loaded blueprint subtrees - blueprint data loads on first expand, keeping navigation fast",
        ]),
        ("App  3.3.0  -  May 28, 2026",
        [
            "Work order overlay panel - slide-out panel from the right side of the overlay",
            "Complete work orders visually dimmed with strikethrough text",
            "Mining status simplified to three states: Refining, Ready to Collect, Complete",
            "Submit and Delete buttons moved to the work order editor header",
            "Editor panel now scrollable when the window is too short",
            "Progress bar starts from zero - fixed visual artifact where bar appeared pre-filled",
            "Overlay tooltip text fixed for dark mode",
        ]),
        ("App  3.2.1  -  May 25, 2026",
        [
            "Work order refinery timer - set hours and minutes per order",
            "Timer countdown displays live in H:MM:SS format",
            "Progress bar in editor shows elapsed vs total duration",
            "Progress bar in work order list - thin status-colored bar per row",
            "Work order rows highlighted by status - left border color per state",
            "Timer auto-expires - status changes to Ready to Collect at zero",
            "Timer survives app restarts",
        ]),
        ("App  3.2.0  -  May 25, 2026",
        [
            "Work Orders page - track active mining runs with label, resources, location, refinery, status, notes",
            "Work order status tracking - Mining / Refining / Ready to Collect / Complete",
            "Resource and location autocomplete in work orders",
            "Refinery dropdown - all known stations pre-loaded",
            "Work orders and shopping list persist across sessions",
        ]),
        ("App  3.1.2  -  May 24, 2026",
        [
            "Overlay shopping panel - cart toggle in overlay title bar",
            "Per-item removal in the shopping list dialog",
            "Shopping list dialog redesigned with scrollable per-row layout",
            "Overlay and shopping dialog stay in sync",
        ]),
        ("App  3.1.1  -  May 24, 2026",
        [
            "Overlay results display as cards matching the main app",
            "Overlay scan shows all exact and close matches",
            "Overlay is now resizable; size persists across sessions",
        ]),
        ("App  3.1.0  -  May 23, 2026",
        [
            "Light / dark theme toggle",
            "Overlay scanner - compact always-on-top window (⧉ or Ctrl+`)",
            "Overlay history - up to 20 entries, clickable to re-run",
            "Overlay mirrors every scan to the main window",
        ]),
        ("App  3.0.0  -  May 23, 2026",
        [
            "Rebranded to Nexus - new name, new logo",
            "Complete UI overhaul: left nav sidebar",
            "RS results display as styled cards with color-coded left borders",
            "New deep navy + teal color palette throughout",
            "Added FPS and ROC resources to the Reference table",
            "Theme / accent color picker - 5 preset palettes",
            "Game version updated to Star Citizen PU v4.8.0",
        ]),
        ("App  2.7.4  -  May 23, 2026",
        [
            "Fixed blueprint results overlaying when switching between blueprints",
            "Blueprint results now show unlock requirements: faction, rep level, mission name, and system",
            "Blueprints with no known unlock source show a notice",
        ]),
        ("App  2.7.3  -  May 17, 2026",
        [
            "Refinery Yields now show the specific station name alongside the system and modifier",
            "Fixed data updater reading wrong field from data source API",
            "Refinery system percentages in blueprint results color-coded green / yellow / red",
        ]),
        ("App  2.7.0  -  May 16, 2026",
        [
            "Top-right buttons now 20% larger for easier clicking",
            "App version badge visible in the title bar",
            "Data freshness indicator works correctly in compiled .exe builds",
        ]),
        ("App  2.6.0  -  May 16, 2026",
        [
            "Confidence score shown on fuzzy RS matches",
            "RS range indicator tooltip on results table",
            "Multi-RS input: enter multiple values separated by ';'",
            "Pin/favorite resources",
            "Shopping list: accumulate blueprint ingredients",
            "Best refinery system shown in blueprint view",
        ]),
        ("App  2.5.0  -  May 2026",
        [
            "System filter (All / Stanton / Pyro / Nyx) above reference table",
            "Rarity group headers now show resource count",
            "Blueprint results show total SCU needed across all ingredients",
        ]),
        ("App  2.4.0  -  May 2026",
        [
            "Reference table now groups resources by rarity tier",
            "Blueprint search bar with autocomplete",
            "Window size and position saved between sessions",
        ]),
        ("Data  4.8.0  -  May 2026",
        [
            "Updated all mining data to Star Citizen 4.8.0 live",
            "Refreshed locations, blueprints, and refinery yield modifiers",
        ]),
        ("App  2.1.1  -  May 2026",
        [
            "Added Refineries expandable section to the reference table",
            "Refinery yield modifiers color-coded: green (+), red (−), gray (0)",
        ]),
    ];

    public AboutDialog()
    {
        Title = "About Nexus";
        Width = 600; Height = 660;
        PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) DialogMotion.Close(this, base.Close); };
        Background = (Brush)Application.Current.FindResource("BgBrush");
        Foreground = (Brush)Application.Current.FindResource("FgBrush");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var outer = new Grid();
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var tabs = new TabControl { Margin = new Thickness(0) };

        // ── About tab ────────────────────────────────────────────────────────
        var aboutTab = new TabItem { Header = "ABOUT" };
        var aboutPanel = new StackPanel { Margin = new Thickness(28, 24, 28, 16) };

        // Logo
        aboutPanel.Children.Add(new Image
        {
            Source = new System.Windows.Media.Imaging.BitmapImage(new Uri(ThemeService.LogoUri)),
            Width = 160, Height = 80, Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12),
        });

        aboutPanel.Children.Add(new TextBlock
        {
            Text = "NEXUS", FontSize = 28, FontWeight = FontWeights.Bold, FontFamily = (System.Windows.Media.FontFamily)System.Windows.Application.Current.FindResource("HeadFont"),
            Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
        });

        var verRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        AddBadge(verRow, $"v{AppInfo.Version}");
        verRow.Children.Add(new TextBlock
        {
            Text = "  ·  Star Citizen Companion",
            FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
        });
        aboutPanel.Children.Add(verRow);

        // Divider
        aboutPanel.Children.Add(new Border
        {
            Height = 1, Margin = new Thickness(0, 16, 0, 16),
            Background = (Brush)Application.Current.FindResource("NavBorderBrush"),
        });

        AddInfoLine(aboutPanel, "Created by", "T3SoD");
        AddInfoLine(aboutPanel, "Game Data",  $"Star Citizen PU v{GameData.Version}");
        AddInfoLine(aboutPanel, "Mining Data", $"v{App.Data.MiningDataVersion}");
        AddLinkLine(aboutPanel, "Source", "github.com/T3SoD/NexusApp",
            "https://github.com/T3SoD/NexusApp");
        AddLinkLine(aboutPanel, "Report a bug", "github.com/T3SoD/NexusApp/issues",
            "https://github.com/T3SoD/NexusApp/issues");

        // Task 13: UEX attribution credit, same text style as the info lines above.
        aboutPanel.Children.Add(new TextBlock
        {
            Text = "Market prices powered by UEX", FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
            Margin = new Thickness(0, 3, 0, 3),
        });

        aboutPanel.Children.Add(new TextBlock
        {
            Text = "Exec hangar cycle data: Xyxyll (exec.xyxyll.com) and Arkanis Corporation Exec-Hangar (MIT)", FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
            Margin = new Thickness(0, 3, 0, 3),
        });

        aboutTab.Content = aboutPanel;
        tabs.Items.Add(aboutTab);

        // ── Changelog tab ────────────────────────────────────────────────────
        var changeTab = new TabItem { Header = "CHANGELOG" };

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(24, 8, 24, 8),
        };

        var changeStack = new StackPanel();
        foreach (var (label, changes) in Changelog)
        {
            changeStack.Children.Add(new TextBlock
            {
                Text = label, FontSize = 12, FontWeight = FontWeights.Bold,
                Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
                Margin = new Thickness(0, 14, 0, 5),
            });
            foreach (var c in changes)
            {
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var dot = new TextBlock
                {
                    Text = "·  ", FontSize = 12,
                    Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
                    VerticalAlignment = VerticalAlignment.Top,
                };
                var text = new TextBlock
                {
                    Text = c, FontSize = 12, TextWrapping = TextWrapping.Wrap,
                    Foreground = (Brush)Application.Current.FindResource("FgBrush"),
                };
                Grid.SetColumn(dot, 0);
                Grid.SetColumn(text, 1);
                row.Children.Add(dot);
                row.Children.Add(text);
                changeStack.Children.Add(row);
            }
        }
        scroll.Content = changeStack;
        changeTab.Content = scroll;
        tabs.Items.Add(changeTab);

        // ── Legal tab ────────────────────────────────────────────────────────
        var legalTab = new TabItem { Header = "LEGAL" };
        var legalScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(28, 20, 28, 16),
        };
        var legalStack = new StackPanel();

        void AddLegalSection(string heading, string body)
        {
            legalStack.Children.Add(new TextBlock
            {
                Text = heading, FontSize = 11, FontWeight = FontWeights.Bold,
                Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
                Margin = new Thickness(0, 14, 0, 4),
            });
            legalStack.Children.Add(new TextBlock
            {
                Text = body, FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.FindResource("FgBrush"),
                LineHeight = 18,
            });
        }

        // Warning banner
        var warnBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0x18, 0xF5, 0x9E, 0x0B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0xF5, 0x9E, 0x0B)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 6),
        };
        warnBorder.Child = new TextBlock
        {
            Text = "UNOFFICIAL FAN TOOL - Not affiliated with or endorsed by Cloud Imperium Games.",
            FontSize = 11, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B)),
        };
        legalStack.Children.Add(warnBorder);

        AddLegalSection("Non-Affiliation",
            "Nexus is an unofficial, fan-made tool created independently. It is not affiliated with, " +
            "endorsed by, or sponsored by Cloud Imperium Games (CIG) or Roberts Space Industries (RSI). " +
            "Star Citizen®, Roberts Space Industries® and Cloud Imperium® are registered trademarks " +
            "of Cloud Imperium Rights LLC.");

        AddLegalSection("How This App Works",
            "Nexus reads pixel data from your screen (screen capture) and displays reference information " +
            "from a local database. Session Tracking and Cargo Hauling additionally read - " +
            "read-only - the Game.log text file Star Citizen writes to disk, to auto-collect blueprints " +
            "and track the hauling contracts you accept. " +
            "When you choose to export your library in the Blueprint Network, Nexus also reads your RSI " +
            "handle from that same Game.log (read-only) to pre-fill it - you can use a nickname instead. " +
            "If you use a community localization mod that renames components, Nexus can also read - " +
            "read-only - Star Citizen's localization file (global.ini) to translate those renamed " +
            "blueprint names back to their standard names when importing; community localization is " +
            "sanctioned by CIG. " +
            "Sharing is opt-in: nothing leaves your PC unless you export a file and send it yourself. " +
            "Nexus does not read game memory, inject code into any process, modify any game files, or " +
            "communicate with game servers in any way.");

        AddLegalSection("Anti-Cheat Compatibility",
            "Nexus does not interact with the game process in any way and is EAC-Safe (Easy Anti-Cheat " +
            "compatible). It operates entirely outside the game - similar to having a browser or " +
            "spreadsheet open alongside Star Citizen. Reading the Game.log is an out-of-process, " +
            "read-only file read and never modifies game files.");

        AddLegalSection("Use at Your Own Risk",
            "While every effort has been made to ensure this tool is safe and compliant with Star " +
            "Citizen's Terms of Service, the author makes no guarantees. Game policies can change. " +
            "You use this tool at your own discretion.");

        legalScroll.Content = legalStack;
        legalTab.Content = legalScroll;
        tabs.Items.Add(legalTab);

        outer.Children.Add(tabs);

        // Footer close button
        var footer = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("NavBorderBrush"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(20, 12, 20, 12),
        };
        Grid.SetRow(footer, 1);
        var closeBtn = new Button
        {
            Content = "Close",
            Style = (Style)Application.Current.FindResource("NexusButton"),
            Padding = new Thickness(20, 8, 20, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        closeBtn.Click += (s, e) => DialogMotion.Close(this, base.Close);
        footer.Child = closeBtn;
        outer.Children.Add(footer);

        Content = outer;
        DialogMotion.Attach(this);
        UiScaleService.ApplyToDialog(this, outer);   // App scale (issue #20)
    }

    private static void AddBadge(Panel parent, string text)
    {
        var b = new Border
        {
            Padding = new Thickness(6, 2, 6, 2), CornerRadius = new CornerRadius(4),
            Background = Brushes.Transparent,
            BorderBrush = (Brush)Application.Current.FindResource("AccentDimBrush"),
            BorderThickness = new Thickness(1),
        };
        b.Child = new TextBlock
        {
            Text = text, FontSize = 11, FontWeight = FontWeights.Bold,
            Foreground = (Brush)Application.Current.FindResource("AccentBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        parent.Children.Add(b);
    }

    private static void AddInfoLine(Panel parent, string label, string value)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 3, 0, 3),
        };
        row.Children.Add(new TextBlock
        {
            Text = label + ":", Width = 110, FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
        });
        row.Children.Add(new TextBlock
        {
            Text = value, FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("FgBrush"),
        });
        parent.Children.Add(row);
    }

    private static void AddLinkLine(Panel parent, string label, string text, string url)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 3, 0, 3),
        };
        row.Children.Add(new TextBlock
        {
            Text = label + ":", Width = 110, FontSize = 12,
            Foreground = (Brush)Application.Current.FindResource("FgDimBrush"),
        });

        var link = new Hyperlink { NavigateUri = new Uri(url) };
        link.Inlines.Add(text);
        link.Foreground = (Brush)Application.Current.FindResource("AccentBrush");
        link.RequestNavigate += (s, e) =>
        {
            Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        };

        var linkText = new TextBlock { FontSize = 12 };
        linkText.Inlines.Add(link);
        row.Children.Add(linkText);

        parent.Children.Add(row);
    }
}

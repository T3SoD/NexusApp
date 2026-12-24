========================================
  NEXUS - Star Citizen Mining Assistant
========================================

DISCLAIMER
----------

  NexusApp is an unofficial fan-made tool. NexusApp is NOT affiliated
  with Cloud Imperium Games (CIG) or Roberts Space Industries (RSI).
  CIG and RSI do NOT endorse or sponsor NexusApp. Star Citizen®,
  Roberts Space Industries® and Cloud Imperium® are registered
  trademarks of Cloud Imperium Rights LLC.

  NexusApp is an independent, unofficial project. It is neither
  endorsed nor supported by Roberts Space Industries or Cloud Imperium
  Games. NexusApp and all its features are free.

  NexusApp reads pixel data from your screen. NexusApp shows reference
  information from a local database.

  Session Tracking, the hauling tracker, and the shard tracker are
  always on. They also read Star Citizen's Game.log. These features
  read Game.log only. They do not change Game.log. They read Game.log
  for these reasons:
    - to collect blueprints automatically
    - to track your hauling contracts
    - to track your server and shard
    - to fill in your RSI handle for a shared-library export

  Game telemetry is optional. It is off until you turn it on. See the
  GAME TELEMETRY section below.

  NexusApp does NOT do these things:
    - read game memory
    - inject code
    - change game files

  NexusApp is EAC-Safe (Easy Anti-Cheat compatible). NexusApp runs
  entirely outside the game process.


GETTING STARTED
---------------

1. Right-click the ZIP file.
2. Select "Extract All...".
3. Choose a location. The Desktop or the Documents folder works well.
4. Open the extracted folder. Then open the NexusApp folder.
5. Double-click "NexusApp.exe" to start NexusApp.

NexusApp needs no installation. NexusApp does not need the internet to
run. Two features use the internet. Both features are optional: update
checks and live market prices. Both stay off until you turn them on.
NexusApp stores your settings and work orders on your PC. See the
UPDATES section and the LIVE MARKET PRICES section below.


WINDOWS SMARTSCREEN WARNING
----------------------------

  When you first start NexusApp, Microsoft SmartScreen can show a blue
  "Windows protected your PC" dialog. This dialog appears because
  NexusApp is unsigned. Code-signing certificates cost several hundred
  dollars each year. NexusApp is safe. Use one of these two options:

  Option A - Run anyway:
    1. Click "More info" in the SmartScreen dialog.
    2. Click "Run anyway".

  Option B - Unblock the file first (recommended for the ZIP file):
    1. Right-click the downloaded ZIP file.
    2. Select "Properties".
    3. In the General tab, check "Unblock" at the bottom.
    4. Click OK.
    5. Extract the ZIP file.
    6. Start NexusApp as usual.

  If Windows Defender flags the file as a threat, the result is a
  false positive. You can submit the file for analysis at
  security.microsoft.com. You can also add an exclusion for the
  NexusApp folder in Windows Security > Virus & threat protection >
  Exclusions.


UPDATES
-------

  Update checks are off until you turn them on. NexusApp asks you once
  when it starts. You can change your choice at any time in
  Settings > Updates.

  When a new version is available, NexusApp shows a notice on the
  OPERATIONS page. Each step asks before it acts:

  1. Click "Download". NexusApp downloads the new version and verifies
     it against a signed manifest.
  2. Click "Install update". NexusApp verifies the files again,
     replaces its own files, and restarts as the new version.

  Your settings, work orders, and blueprints are kept.

  Some locations do not let NexusApp replace its own files (for
  example, a protected folder or a network drive). NexusApp then
  unpacks the update and opens the new folder and your current folder.
  You copy the new files over the old ones.

  If an update stops before it completes, NexusApp puts the previous
  version back the next time it starts.


LIVE MARKET PRICES
------------------

  Live market prices are off until you turn them on. NexusApp asks you
  one time, when you first open a page that shows prices (RS Signal
  Decoder, Mining Codex, or Refinery Tracker). You can also turn this
  on or off in SETTINGS.

  When you turn this on, NexusApp connects to UEX (api.uexcorp.uk) and
  SC Trade Tools (sc-trade.tools). NexusApp gets sell prices from UEX
  and commodity listings from SC Trade Tools. UEX is a
  community-run price database. While it is open, NexusApp refreshes
  the UEX prices about one time each hour. It refreshes the SC Trade
  Tools listings about every six hours. NexusApp sends only its app
  name and version with each request. NexusApp sends no account, no
  key, and nothing about you.

  NexusApp shows these prices on the RS SIGNAL DECODER, the MINING
  CODEX, the REFINERY TRACKER, and the overlay scan results. The
  MINING CODEX list also has an optional sell-price column.

  NexusApp saves the prices on your PC. NexusApp works fully offline
  from these saved prices between fetches. UEX prices come from the
  community. Prices can be old. NexusApp shows the age of each price
  next to it.


GAME TELEMETRY
--------------

  NexusApp can read your aUEC balance from Star Citizen itself. It
  connects to the telemetry service of the game on this PC
  (127.0.0.1). The balance is exact while connected. It includes
  changes that Game.log does not record.

  This feature is off until you turn it on. To turn it on:
    1. In NexusApp, open Settings. In the GAME TELEMETRY section, turn
       on "Read live data from Star Citizen".
    2. In Star Citizen, open Options > Comms, FOIP, VR & Head
       Tracking. Set Game Telemetry to Yes.

  The connection is read-only. It sends no game action. It uses the
  service that the publisher provides for third-party tools.

  NexusApp reads your balance, and the data that shows if the balance
  is current. It reads the telemetry setting and passphrase from your
  game profile. It sends the passphrase only to the service on this PC.
  It does not store or log the passphrase.

  NexusApp saves your balance data in wallet.json in
  %AppData%\NexusApp. The file stays until you delete it. Telemetry
  data stays on your PC.

  The publisher states that the data format can change with any game
  patch. When there is no data, NexusApp shows why and uses the
  balance estimate again.


FIRST TIME SETUP
----------------

When NexusApp opens, it shows the OPERATIONS page first.
To use the auto-scan overlay, do these steps:

  1. Click the overlay button (⧉) at the top-right of the main window.
  2. Go to the SCAN tab in the overlay.
  3. Click ⊕ to draw a scan region over the RS value on your game screen.
  4. Click ■ to start the scan. The overlay reads the value
     automatically.


PAGES
-----

  OPERATIONS         - Dashboard for your last scan, refinery queue,
                       cargo in transit, session blueprints, and
                       network coverage. It links to every module.

  MISSION GUIDES     - Zoomable maps and tactical reference guides.
                       All guides ship inside the app. The contested
                       zone section shows the executive hangar lights
                       and a live countdown. Open a guide, zoom with
                       the scroll wheel, and drag to pan.

  RS SIGNAL DECODER  - Enter an RS value by hand, or use auto-scan.
                       NexusApp then shows the resource and the node
                       count. Each result card shows a composition
                       section (CAN CONTAIN) and the best refinery
                       with its yield bonus.

  BLUEPRINT LIBRARY  - Search for ship, weapon, armor, and ammo
                       blueprints. Select a blueprint to see its
                       bill of materials and how to unlock it. A
                       ranked WHERE TO MINE plan shows the best
                       places to gather the resources, with
                       byproduct sourcing. Click "Import from
                       SCMDB..." to import the blueprints that you
                       own from an SCMDB export file. A preview
                       shows the changes before they apply.

  BLUEPRINT NETWORK  - Share your blueprints with your friends or
                       your org. You trade library files to do this.
                       See who owns which blueprints, with coverage,
                       gaps, and single-owner risk. This feature works
                       fully offline.

  MINING CODEX       - Full reference table of all mineable resources.
                       You can filter it by system (Stanton, Pyro, or
                       Nyx) and by mining method (Ship, ROC, or FPS).
                       Select a resource to open its dossier. The
                       dossier leads with the refinery yields and,
                       when market data is on, the best sell price.
                       It also shows the resource class (Metal,
                       Mineral, or Gem), a mining profile, the rock
                       composition, byproduct sourcing, locations,
                       and blueprints.

  REFINERY TRACKER   - Track your active refinery jobs. NexusApp shows
                       live countdown timers and status indicators.

  CARGO HAULING      - Track your hauling contracts. NexusApp reads
                       them from your Game.log. A consolidation view
                       shows what to load and what to drop at each stop
                       across your active hauls.


TIPS
----

  - The overlay (⧉) stays on top of your game. To move the overlay,
    drag the NEXUS header bar.
  - Use the opacity slider in the overlay header to change the overlay
    transparency.
  - The overlay has six tabs: HUB, SCAN, REFINERY, SHOPPING, HAULING,
    and GUIDES. The gear in the overlay header opens quick settings.
  - Ghost mode collapses the overlay to a slim icon rail. Click a
    glyph to slide that tab out beside the rail. Turn ghost mode on
    in Settings or in the overlay quick settings.
  - The overlay click-through is on by default. In FPS and flight, the
    overlay passes the mouse through to the game while the game hides
    the cursor. You can turn this off in Settings.
  - NexusApp marks resources in your shopping list with a teal glow.
    This glow appears in scan results and in recent scan history.
  - Shopping list: add resources or blueprint ingredients with the
    cart button. You can review them at any time from the main
    toolbar.
  - Work order timers keep running after you restart NexusApp.


SUPPORT
-------

  To report a bug or to send feedback, open an issue on GitHub:
    https://github.com/T3SoD/NexusApp/issues
  You can also reach T3SoD on Discord.

  Support and privacy questions: open an issue on the GitHub
  repository. An issue is public. Do not put your telemetry passphrase
  or other personal data in it.

========================================

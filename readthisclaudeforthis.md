# Overlay customization review handoff — 2026-12-07

This document records the user's requests and the implementation submitted for
review. The quoted requests below are verbatim, including spelling. Everything
outside those quotes is an implementation account, not an additional user
instruction. The user will arrange their own review; no external reviewer or
model was invoked by this work.

Baseline: `7f6c851ed027410d06a444b065a04d0fb7142d51` on `main`, released as
v1.2.3. This change leaves the version at 1.2.3. **Push the source only; do not
create a release or tag, upload an executable, or publish an update.**

## Exact user requests and feedback

The user first said:

> im gonna attach some feedback i got for the overlays ok?

They supplied this feedback and asked for an explanation:

> "**@kaysan** some overlay suggestions. adjusting how many of things used but i find just having the last used enough to reduce the clutter a little, maybe not a prio cuz each individual window can be put into OBS just fine with WGC capture, but I did want to have these overlays on the game as i play in these positions. the other procs causes Cece's ex1 to move the right ui up and cover the score." i dont really understand what he is saying can you explain it to me

The screenshot annotations read:

> lock movement of the overlay
>
> hide previous skills used
>
> allow overlay to be put in corners and borders

The user clarified:

> i think by position lock he also mean that the positions are saved when someone moves them right?

The implementation request, with a screenshot placing the settings entry below
Overlay V2 in the sidebar, was:

> ok can we do this by making everything fully modular, have like a settings pane here right under overlay v2 as the placement and lets also make sure all his gripes are taken into account while also making it fully modular/customizable

Further requests during implementation:

> also regarding how the rightside pane picks which stuff to show depedning on damage, i think you need to fix it since you didnt do the new characters such as cecilia and hughie, you can access https://zzz.analytics.moe/ like you did before to find out remember

> also their skill names and need to be fixed and let people add individual skills to the right pane as well if they choose

> also allow them to edit the names of skills too

> you can check the actual game files

The user checked the action limit:

> the left pane has an option where the user can choose the amount of actions it will show like the max amount right

I answered that the action module supports a row limit from 1 to 20 and an
adjustable history duration. At that point I also said it would default to one
row; the user then explicitly corrected the defaults:

> why are you changing the defaults, keep the defaults for stuff the same as they are now

> yea everything thats default currently should still be default and you still make everything fully completely modular

**That correction is authoritative.** The initial latest-only/separate-window
proposal was withdrawn. The final implementation keeps the current display
configuration as the default and makes customization opt-in. The requested new
character ranking corrections remain in scope; they apply the existing ranking
policy to previously unsupported compositions, not a new display preference.

The user also asked:

> what about on gachabase

After the local implementation, the publication instruction was:

> push the code dont make a release and put in the repo exactly what i have said and exactly what you have done into a readthisclaudeforthis.md into the repo and ill have claude rerview it, dont make a release

A prior standing instruction also applies to testing app changes:

> when you do a change you are suppossed to close the app and reopen it so i can test the changes and dont try to turn the overlay on i can do that part myself

The baseline's combined Hughie EX counter is intentional and must not be
undone. The user had previously selected:

> One combined EX Special Attack row

## What changed

### Settings entry and logical modules

`MainGui.cs` adds **Overlay settings** immediately below the Overlay V2 switch.
It opens a dark, scrollable settings window with a module selector.

There are five configurable logical modules:

1. Action history.
2. Skill counters.
3. Anomaly procs.
4. Disc buffs.
5. Team DPS and total damage summary.

By default, these retain the existing windows: actions on the left, skills and
procs together on the right, and buffs and summary together. Separate-windows
checkboxes opt into splitting the latter groups. The sidebar switches still
open/close the overlay groups; opening settings does not turn overlays on.
Submodules can be disabled individually. Closing an unlocked individual module
through its own controls disables that module, rather than forcibly closing all
other modules.

### Settings and persistence

`OverlayPreferences.cs` stores per-module settings and two group-splitting flags
in `%LOCALAPPDATA%/LiveMeter/overlay-settings.json`. This file is user data, not a
repository asset. Save uses a temporary file followed by replacement. Missing,
partial and invalid settings recover through defaults/range normalization;
save errors are shown in the pane.

The available controls cover:

- Enabled state, position lock and click-through mode.
- Monitor, X/Y anchor position, horizontal alignment and growth direction.
- Scale 50–200% and opacity 20–100%.
- Row limit 0–20. Zero means available space; numeric limits are explicit caps.
  The action-history source itself has a maximum of 20 entries.
- Optional fixed window height for a stable OBS capture region.
- Original counter order or optional most-recent-first order.
- Portrait and count/stack visibility.
- Action-history duration 1–30 seconds.
- One/two buff columns and optional active-only buffs.
- Agent, skill and proc visibility.
- Additional skill counters and custom counter labels.

In joined mode, submodules share their parent panel's geometry/appearance.
Inapplicable positioning/appearance controls are disabled until the windows are
split. Visibility/content selection remains available.

**Existing display defaults retained:** four action rows and three-second
history; joined right pane; joined buff/summary; previous scale, opacity,
portraits/counts and ordering; previous initial placement and animations when
row capacity allows. Splitting, latest-only, click-through, locking and fixed
height are not silently enabled. There is no migration of old saved positions
because the prior implementation did not persist them.

`OverlayWindowState.cs` handles all module placement. It remembers monitor and
normalized anchor coordinates when dragging finishes or mouse capture ends.
Missing monitors fall back to the app's monitor. The initial V2 placement uses
the existing 48/448/293 logical-pixel offsets and width/2048 scale. The buff
panel starts at the existing bottom-center position with its previous margin.
Dragging clamps/snaps to full monitor bounds, including the taskbar area.

The anchor stays fixed when rows appear/disappear. Additional rows are capped
at the available screen space in the selected growth direction, rather than
moving a top-anchored right panel upward to fit. This is the specific overlap
bug fix, not an intentional change to the default placement or row preference.
A bottom anchor deliberately grows upward. Explicit row limits include fading
rows so selecting one does not temporarily show several during transitions.

Locks prevent dragging; click-through uses the layered window's native
transparent-input style. Users can always unlock/disable click-through from
the settings pane. The normal overlay rendering and WGC focus behavior remain
layered windows, without game injection.

### Individual skills and editable names

`OverlayCatalog.AvailableCounters` contains the existing curated major counters
plus title groups from all known skill definitions. Grouping related native IDs
preserves skill/activation semantics instead of treating each damage hit as a
new skill.

In **Skill counters**, select an agent, select a skill and click **Add selected
skill**. That skill is added regardless of whether it qualifies for the automatic
damage ranking. Unchecking hides/removes it from the explicit selection. The
existing recommended counters can also be hidden.

Select a displayed skill row, enter a name and click **Set row name**.
**Use original name** removes the override. Custom names are presentation-only;
reports, native IDs and input/hold classification are unchanged. Long counter
labels can use two lines rather than truncating every distinguishing suffix.
The checkbox list does not immediately toggle a row merely when it is first
selected for renaming.

`CombatHud.ConfigureCounters` invalidates the HUD cache when the explicit
selection changes. Its rebuild indexes the permitted default and added moves by
native ID. Activation tuples de-duplicate multiple IDs, targets and callbacks.
Explicit nondamaging direct inputs, such as a defensive assist, also count
through the native cast records without requiring a damage hit. Automatic
follow-up effects remain excluded from the left pane's direct-input semantics.

`Engine.Hud` has optional action limit, history duration and additional-counter
parameters. No-argument callers retain their original four-row/three-second
behavior. V2 shares a sample between its modules for 16 ms instead of asking the
engine for the same data separately at every module animation tick.

### Hughie and Cecilia ranking corrections

The existing policy is retained: top three runs by score per exact composition,
source damage divided by total team damage, at least 5% team damage, up to three
sources per agent. Hughie's EX variants remain **one combined EX counter**.

Public sources checked:

- <https://zzz.analytics.moe/>
- <https://zzz.analytics.moe/wiki/agents/hugie>
- <https://zzz.analytics.moe/wiki/agents/cecilia>
- <https://zzz.analytics.moe/api/runs?v=d4c08fb6ec536d3c>
- <https://zzz.analytics.moe/data/wiki/agents/1671.json?v=38>
- <https://zzz.analytics.moe/data/wiki/agents/1691.json?v=38>

The static `/data/runs.json` snapshot had 525 runs and no new agents, so it was
not used. The current public API had 1,035 runs. Only exact 3.5.1 run revisions
were used for this addition; 3.5.0 runs were excluded. The site tags these beta
runs as archived, so the scoped 3.5.1 addition accepts matching current-beta
records instead of incorrectly discarding every beta record.

Twelve new composition selections were added. Existing composition entries and
65 other agent profiles are unchanged. All 1,483 existing skill definitions,
including automatic/held-input metadata, are unchanged.

Hughie's combined EX, Chain and Ultimate qualify in all three observed teams.
The combined EX accounts for approximately 43.598–60.218% of team damage.
Cecilia's known support damage is usually below the existing 5% cutoff. Her
Synergy Basic qualifies at 5.512% for Corin/Dialyn/Cecilia. No known Cecilia
source qualifies for the Roxy/Severian composition. Thus the app no longer
invents arbitrary EX defaults just to populate a support's pane. Users can add
those skills explicitly. Synergy Basic's native IDs are 1671006/7/8/9/25.

`tools/counter-ranking-351.json` contains sanitized source URLs/hashes,
composition/run IDs, denominator totals, rankings, selected keys and unresolved
source shares. It does not contain raw client assets or private captures.

### Names: game files, wiki and Gachabase

Current Gachabase pages checked:

- <https://zzz.gachabase.net/agents/1671/1671/beta>
- <https://zzz.gachabase.net/agents/1691/1691/beta>

Their displayed design/resource revision was 21085242, matching the installed
3.5.1 game used for the read-only inspection. The game's current manifest was
verified, then cached archives were checked by size and XXH64 before extracting
original skill/localization payloads into the private test workspace. No game
files were changed. The required tables were found among 16 cached archives;
10 other manifest archives were not cached and were not claimed to be audited.

Original payload verification:

| Table | Bytes | SHA-256 |
|---|---:|---|
| AvatarSkillTemplateTb | 115680 | `54065d9cc0ac2279e88db0fe309e9427a634c396c1229b545ba6c66eec03fd99` |
| AvatarSkillLevelTemplateTb | 226708 | `0bd04fd5457c76d88e86e08ccdd31f62c590a2fbc8a2791b1a8cd86efb22896f` |
| EnglishLocalization | 57093080 | `d30e9b4115519c9fca1a6a32fdf19ea6332850ce1cdcc7611b74feaeb1c14888` |

The English localization genuinely still says **EX Special Attack 01/02** for
Cecilia and **Ground/Aerial/ALT/Finishing Move** for Hughie. Gachabase and the
wiki agree. More descriptive official English names were not found, so none
were invented. Cecilia's visible labels were shortened to **EX Special 1**,
**EX Special 2** and **EX Follow-Up** for readability; full skill names remain
in the catalog. Users can supply their own labels.

**Unresolved:** Cecilia's damage ID **1671013** exists in the native skill table,
but Gachabase explicitly lists it in `unmapped_skill_data`, and the wiki does
not map it to a title. The native core description and ability graphs describe
an automatic Chorus/Note Burst effect, but inspection did not prove that this
ID is that named effect. A focused serialized-object scan also did not find a
direct named match. It was deliberately not assigned an invented title or
input mode, and is not selectable as a named counter. One composition has an
unidentified source above 5%; that omission is explicit in the ranking proof.
This is not a claim that every new native ID has been resolved.

## Validation performed

The full `LiveMeterChecks` suite passed **61 groups** across 67 profiles and
133 curated major counters. Coverage includes old/current result layouts,
3.5.1 immediate inputs, skill/hold semantics, anomalies, callbacks/AoE,
Sunbringer ownership, Pyrois sequence counts, buff timers and paused/end-screen
DPS. New cases cover individual counter additions/removal/cache invalidation,
nondamaging assist counters, action duration/limit/default behavior and
Cecilia's exact-team cutoff with the unknown ID left unmapped.

A recorded Hughie Battle 16 replay matched the prior v1.2.3-fix HUD JSON exactly:
327 result rows, combined EX x12, Ultimate x2, Shatter x1, unchanged actions and
cast evidence. This is offline replay, not a new gameplay acceptance test.

New `tests/OverlayCustomizationChecks` passed:

- Eighteen monitor/anchor/growth/edge/position round-trip cases, including
  negative monitor coordinates.
- Original default four-row history, joined panels and V2 placement within one
  pixel of the old placement formula.
- Saved state, missing monitor fallback, corrupt/partial settings recovery.
- Actual settings controls for adding a skill, renaming and restoring its name.
- Hidden native window growth that keeps the anchor fixed and stays on screen.
- One-row cap and position-lock/click-through drag gates.

The settings pane was rendered off-screen and visually inspected. Tests never
showed the user's overlay windows. Actual OBS/WGC capture with these new
settings and fresh gameplay remain user acceptance checks, not claimed passes.

Reproduction commands from this repository root:

```powershell
dotnet run --project tests/LiveMeterChecks/LiveMeterChecks.csproj -c Release --no-restore
dotnet run --project tests/OverlayCustomizationChecks/OverlayCustomizationChecks.csproj -c Release --no-restore -- PATH_TO_ISOLATED_TEST_OUTPUT
dotnet publish LiveMeter.csproj -c Release --no-restore -o PATH_TO_LOCAL_BUILD --disable-build-servers -p:UseSharedCompilation=false
```

The new Windows test project needs a restore once on a fresh checkout. The local
run used an empty-source NuGet configuration and existing installed caches.
The app needs the Windows/.NET 10 SDK. `LiveMeter.csproj` grants the named test
assembly internal access so it can inspect real controls and hidden native
window placement.

Environment/implementation failures caught and corrected:

- Existing `Overlay.cs` contains CP1252 bytes; an initial UTF-8 decode failed.
  Its original encoding was preserved rather than silently rewriting unrelated
  text. Git's LF-to-CRLF notice is informational.
- The split buff controller initially broke the old screenshot helper's Form
  assumptions; the preview adapter was added before the successful build.
- A hidden form's first `DrawToBitmap` output was blank. The settings form is
  now rendered off-screen after `Show`/message processing; real overlays remain
  hidden during tests.
- Reusing a test settings file invalidated the initial-default assertion;
  isolated unique test files fixed test repeatability.
- A generated `ApplicationConfiguration` name warning was removed by explicit
  WinForms setup in the test executable.
- A duplicate local test variable was renamed.
- Script working-directory/glob/Unicode-console errors were corrected with
  absolute paths, directory-plus-glob searches and bounded metadata output.
- SDK access was denied by the sandbox; scoped elevated SDK builds/tests passed.
- The single-file GUI executable returned asynchronously in PowerShell; the
  first replay comparison ran before output existed. Comparison after output
  completed passed. No data discrepancy was hidden by that retry.

The self-contained local candidate built successfully with zero warnings/errors.
The final executable was 70,495,067 bytes, SHA-256
`22084586a942902202ce1f8d2115d207ca0018bb2afa73358e15ee6b861c8852`.
That is a local uncommitted-source test build, not a new released artifact.
The app was gracefully closed/reopened for the user, leaving overlays off.
No game/server process was driven, no installed executable or external checkout
was synchronized, and no Azure environment was touched.

## Files to review

| File | Purpose |
|---|---|
| `OverlayPreferences.cs` | Defaults, settings schema/persistence, anchor math |
| `OverlayWindowState.cs` | Monitor placement, dragging, snapping, click-through |
| `OverlaySettingsPane.cs` | Settings UI, additions, filters and label editor |
| `OverlayV2.cs` | Optional modules, stable growth, filtering, rendering, original capture titles |
| `Overlay.cs` | Buff/summary grouping and configurable renderer |
| `OverlayCatalog.cs` | Complete available-counter title groups |
| `CombatHud.cs` | Optional counters and activation/input de-duplication |
| `Engine.cs` | Optional HUD request parameters, original defaults retained |
| `MainForm.cs`, `MainGui.cs` | Settings entry and overlay controller integration |
| `overlay-catalog.json` | Scoped new-character/team ranking data and readable labels |
| `tools/counter-ranking-351.json` | Public-data ranking and name verification evidence |
| `tests/LiveMeterChecks/Program.cs` | Core regression cases |
| `tests/OverlayCustomizationChecks/` | Windows settings/layout/control tests |
| `LiveMeter.csproj` | Internal access for the Windows test assembly; version unchanged |
| `README.md` | User-facing settings instructions |

Review particularly: exact default compatibility; joined versus split behavior;
monitor/DPI edge handling; settings error recovery; hot-loop cost; title/ID
aliasing and activation counts; avoiding double counts for explicit additions;
custom names staying out of report/input data; and the documented unmapped
Cecilia ID. No fresh OBS or live-game verification should be inferred from the
hidden-window tests.

## Publication boundary

The user authorized committing and pushing these sources and this document.
**No release, tag or executable upload is authorized.** The existing latest
public release is v1.2.3, published 2026-12-06T06:47:41Z. Keeping it unchanged
means existing installed apps do not receive this unreviewed code through the
updater yet. The source push and any later reviewed release are separate steps.

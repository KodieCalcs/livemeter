# LiveMeter

A live damage meter for the **Zenless Zone Zero CNBetaWin3.4.2 and CNBetaWin3.4.3** combat loggers, with support for existing 3.4.1 reports. Keep it open on a second monitor while you fight: it shows damage, DPS and buff uptime as the fight happens, and keeps a report for every battle you have finished.

It is a Windows desktop app. It only **reads** the logger's `Combat Logs` folder and never writes to it.

## What it shows

| Tab | What is in it |
|---|---|
| **Damage** | Team and per-character damage, share, DPS (over the fight and over the last 10 s), crit rate, hits, daze and anomaly buildup, live. |
| **Buff uptime** | How much of the fight each buff was up, with the holder, how often it was applied and a filter. |
| **Skills** | Damage and hits per skill. |
| **Damage taken** | What the enemy dealt to your team. |
| **Battles** | Every earlier battle: start time, team, enemy, length, damage, score and team DPS. Click one to open it. |
| **Report** | The full report for a settled battle: team cards (W-Engine, drive discs, stats), damage split charts, damage in and out of stun, anomaly damage, buff uptimes with a timeline that marks when the enemy was stunned, and damage and daze by skill. Hover anything for the details. |
| **CTL** | Sends admin commands to the running game server through `rmctl.exe` from kaysanrooms: set an agent's mindscape (level is always 60), give W-Engines, make drive discs (one disc, or all six of a set from an agent's preset, with the substat totals shown first), and open Hadal entrances. Pick from lists with pictures or type any id. A light shows whether the server is running. Press **Server folder…** once and pick your kaysanrooms folder; it finds `rmctl.exe` and remembers it. |
| **CTL → Disc → Copy Set** | Makes drive discs by copying existing ones: give it a screenshot of six disc cards (open it, paste it or drag it in) and Windows' built-in text recognition reads the set, level, main stat and substats of each card, or press **From HoYoLAB** to read an agent's equipped discs from your own account. Check or fix any disc in the editor, then make all six. For HoYoLAB you paste your `ltuid_v2` and `ltoken_v2` cookie values once (the app shows the steps); they are stored encrypted for your Windows user in `livemeter-hoyolab.dat` next to the exe, which is git-ignored, and are only sent to hoyolab.com. Needs an English text recognition language in Windows (on by default). |

The **Battles** list shows each team's portraits beside the battle name, and each agent's card in the **Report** shows theirs. The portraits are small copies of the agents' icons (from Gachabase, and Robin's from endgame.moe), kept in `portraits/` and built into the exe; they are game art and belong to their owners. An agent with no portrait there is simply left out. The W-Engine and disc set pictures in **CTL** come from endgame.moe and Gachabase; like the agent portraits they are small copies of game art, belong to their owners, and are built into the exe.

**Overlay.** The **Overlay** button opens a small always-on-top window to play with: team DPS, each character's DPS (Bangboos left out), total damage, and the disc set bonuses on your team, each part with whether it is up now, its uptime and its stacks. Drag it anywhere; right-click or the × closes it. Set bonus parts are named from each set's description, and a part the meter has no name for shows the game's internal name.

## What you need

To **run** it:

- Windows 10 or 11.
- A matching CNBetaWin3.4.2 or CNBetaWin3.4.3 client, patch, server and logger that writes the live feed. Check each branch's documented client version before using it:
  - [kaysanrooms, branch `kaysanroomswithparse`](https://gitlab.com/na-group9403544/kaysanrooms/-/tree/kaysanroomswithparse): the server, the client patch and the logger together. This is the easy route: run `Build.cmd`, then `Play.cmd`.
  - [kaysanpatch, branch `kaysanpatchlog`](https://gitlab.com/na-group9403544/kaysanpatch/-/tree/kaysanpatchlog): the source client patch and logger for 3.4.2, if you already run its matching server. This branch is not a 3.4.3 logger.
- [Node.js](https://nodejs.org/) (LTS). The logger uses it to write each battle's `combat-log.json` once the server settles the battle. The live tabs work without it, but **Battles** and **Report** need that file.

To **build** it:

- The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). That is all; there are no other dependencies.

The published `LiveMeter.exe` is self-contained (about 49 MB), so the machine that only runs it does not need .NET installed.

## Build

```bat
git clone https://gitlab.com/na-group9403544/livelog.git
cd livelog
dotnet publish -c Release -o publish
```

The result is `publish\LiveMeter.exe`: a single file you can copy anywhere. `dotnet build -c Release` also works if you only want to check that it compiles.

## Use

1. Build and install the logger from one of the branches above, and play a battle with it.
2. Run `LiveMeter.exe`. The first time, click **Logs folder…** and choose the `Combat Logs` folder that appears next to `kaysan.exe` in your game folder. The choice is saved in `livemeter-folder.txt` next to the exe.
3. Start a battle. The footer dot turns green while hits are arriving, and the numbers appear within about a tenth of a second.
4. When the server settles a battle it appears in **Battles**. Click it to open its report, or select **Report** to open the latest generated report when no battle is selected. Use **Back to live** to return to the fight in progress.

**Pin on top** keeps the window above other windows, and **Reset** clears the live numbers.

## How it works

- **Live view:** LiveMeter follows `damage-live-*.tsv`, or the supplied 3.4.2/3.4.3 loggers' schema-5 `damage-result-*.tsv`, together with `state.tsv` for buff events. When both hit formats exist in one folder, it uses only the compact live feed. The result reader checks the client/schema before decoding; other versions need their own layout.
- **Settled battles:** each battle's folder holds `combat-log.json`, `endbattle_N.pb` (which carries the score) and `endbattle_N_loadout.json` (the team's equipment). Battles and Report are built from those.
- **Fight time:** with recorded clock samples, live DPS counts game time from the first damaging hit, including gaps between attacks. Hits keep their original capture timestamps so delayed clock writes cannot permanently inflate DPS. Older captures without a clock retain the 5-second idle-gap fallback.
- **Pauses:** when `timescale.tsv` is available, live damage, rolling DPS and buff timestamps use its recorded simulation clock, including slow motion. Between clock samples, captured game events advance time using the last recorded speed and pause state. Paused world-clock integration is excluded. The meter does not advance time merely because the PC clock advances. Older captures without that file advance only when captured events arrive.
- **Anomaly damage** is credited to the character that owns it, not to the team as a whole.
- **Names:** agent, W-Engine and disc-set names come from `names.json`. An ID that is not in it is shown as its ID.

## Notes

- Report loading accepts the 3.4.3 and 3.4.2 settlement layouts and the older 3.4.1 score wrapper. Unknown client versions are not decoded as a known score format.
- If a capture explicitly marks detailed buff effects as unavailable, its recorded buff lifetimes still appear with **Effect not recorded**. Missing effects are not treated as measured zeroes.
- Older battles made before the live feed existed still open: their report only needs `combat-log.json`.
- `codenames.json` maps the game's internal character names to display names. It is the same table the logger's summaries use.

## Licence

Licensed under the **GNU Affero General Public License, version 3** (see [LICENSE](LICENSE)), the same licence as the logger it works with.

### Regression checks

Run `dotnet run --project tests/LiveMeterChecks/LiveMeterChecks.csproj` to verify delayed clock writes, live/replay DPS agreement, pause/resume, rolling DPS, older captures and visibility of the latest completed battle.

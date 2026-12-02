# Secret OP

A small Windows companion app for League of Legends: an in-game overlay plus a window with your game history. (Formerly called League Overlay.)

**[⬇ Download the latest installer](../../releases/latest)**: run `SecretOP-Setup-vX.Y.Z.exe`. It installs for your Windows account only, so no admin rights are needed.

## What it shows

**Champion select**
- Champion suggestions: the best picks for your team and the enemy draft, or "Surprise me" (a champion you've barely played, tunable in Settings)
- The most common rune page for your champion and role, applied to the client with one click
- Starting items, and a page in the in-game shop with the build (an item set named "Secret OP")

**In game (overlay)**
- How far your team is ahead or behind in gold spent on items
- Which lane is furthest ahead or behind (item gold + levels)
- What to buy next, with item icons, and reminders like swapping to Farsight Alteration or Oracle Lens
- Starting items, and a warning if you haven't bought anything at the start
- Stack counters: Dark Seal / Mejai's Glory, Veigar, Senna, Cho'Gath (with the minion stacks left), Sion, Thresh
- Adjustable background and overall opacity, and movable (Settings > Overlay look > Move overlay)

**App window**
- Gold difference over the game, with every purchase and level-up for all ten players
- You vs your lane opponent: item gold, CS per minute, KDA, level and vision
- Rival mode: pick a friend, then compare stats in every game you play together, with a running head-to-head record
- Opens on your History and switches to the live game when one starts; follows the account logged into the League client (each account has its own History)
- History of your last 10 games, including games played without the app (from Riot's match history), with:
  - a match report: damage, laning at 10 and 15 minutes, objectives and highlights
  - your build next to what the overlay suggested
  - lighthearted titles for what you did well
  - your runes: what each one did, compared with what it usually does, and alternatives that would probably have done more
- Runes adapted to your play style: from your saved games (up to 500 per account; your last 40 are fetched from Riot), the app sees whether you die more, fight more, farm more or roam more than your lane opponents, and swaps up to 3 minor runes of the suggested page to fit (never the keystone). Turn it off in Settings > Runes
- A shareable image of any game, with the items you built, to paste into Discord

**Surprise build mode**
- When you lock in, you get an unexpected build your champion's abilities actually scale with (AP Ezreal, crit Garen, on-hit Teemo...), with runes and a shop page to match
- Kept for the whole game; reroll it, or block a combination you didn't enjoy
- History shows how each surprise game went
- The Collection tab counts your surprise games; achievements (your first surprise game, a surprise AP or tank build, 10 games...) unlock new looks for your share image: backgrounds, frames like rivets or gold, accent colours and badges

**Keeping up to date**
- The app tells you when a new version is out; click "Update" at the top of the window and it installs itself and restarts
- Popular builds are shared through this repository's "builds" release, so the app has builds even without your own API key
- On a new patch, last patch's games still count for champions, items and runes the patch didn't change
- Something went wrong? Settings > General > Open log folder, and send the newest file

## Optional: better item suggestions

With a free Riot API key ([developer.riotgames.com](https://developer.riotgames.com)), item suggestions follow what Challenger and Grandmaster players build. History also gets match reports and your recent games. Paste the key in **Settings**. Development keys expire after 24 hours, so paste a fresh one when the app says so. Everyone should use their own key.

The installer comes with a set of popular builds already collected. You can share yours with **Settings → Export builds / Import builds**.

## Requirements

- Windows 10 or 11 (64-bit)
- League in **Borderless** or **Windowed** mode (the overlay can't draw over exclusive fullscreen)

Windows may warn that the installer is from an unknown publisher (it isn't code-signed). Click **More info → Run anyway**.

## Building from source

Needs the .NET 10 SDK. Building the installer also needs Inno Setup 6.

```powershell
dotnet test LeagueOverlay.Tests --filter "Category!=RealData"
powershell -ExecutionPolicy Bypass -File .\publish.ps1   # installer + portable zip in .\dist
```

| Project | Contents |
|---|---|
| `LeagueOverlay.Core` | live game data, analysis, recommendations, Riot API, history |
| `LeagueOverlay` | the WPF app (overlay, app window, settings, share image) |
| `LeagueOverlay.Tests` | xUnit tests |
| `installer` | the Inno Setup script |

## Privacy

The app reads the game data League provides on your own PC (`https://127.0.0.1:2999`) and public data from Riot. Your API key (encrypted for your Windows account), settings, saved games and collected builds stay in `%LOCALAPPDATA%\LeagueOverlay` on your PC.

---

Secret OP isn't endorsed by Riot Games and doesn't reflect the views or opinions of Riot Games or anyone officially involved in producing or managing Riot Games properties. Riot Games and all associated properties are trademarks or registered trademarks of Riot Games, Inc.

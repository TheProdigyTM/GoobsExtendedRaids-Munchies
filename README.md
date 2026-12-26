# Goob's Extended Raids and Munchies

Longer raids, slower hunger and thirst. SPT 5.0, server mod only. Nothing to install on clients.

Raids get more minutes on the clock, and you get hungry and thirsty more slowly so the longer raid does not turn into a snack run. Both halves have their own switch and their own numbers.

## Install
Extract the zip into your SPT folder so you end up with `SPT_Runtime\user\mods\GoobsExtendedRaids\`. Start the server.
Players pick the changes up automatically the next time they launch the game (they come from the server).

## Config (`SPT_Runtime\user\mods\GoobsExtendedRaids\config\config.json`)

| Setting | What it does |
|---|---|
| `raidTimers.enabled` | Turns the longer raids on or off. |
| `raidTimers.additionalMinutes` | Minutes added to every map (default 40). |
| `raidTimers.perMapAdditionalMinutes` | Override per map, for example `{ "laboratory": 20, "bigmap": 0 }`. 0 means leave that map alone. |
| `raidTimers.excludedLocations` | Maps to never touch (hideout, town and friends by default). |
| `raidTimers.maxStockThresholdMinutes` | Safety guard. If a map is already longer than this, something else extended it, so we skip it (default 55). |
| `munchies.enabled` | Turns the slower hunger and thirst on or off. |
| `munchies.energyDrainMultiplier` | 1.0 is vanilla, 0.5 is half as fast, 0 is no drain. |
| `munchies.hydrationDrainMultiplier` | Same, for water. |
| `munchies.destroyedStomachEnergyFactor` | How much faster food drains when your stomach is blacked out. 5 is vanilla. Stacks with the multiplier above. |
| `munchies.destroyedStomachHydrationFactor` | Same, for water. |
| `verboseLog` | Extra log lines. |

Restart the server after changing the config.

## Notes
- If another mod (SVM and friends) also extends raid times, turn one of them off so you do not stack them. The stock-time guard catches most overlaps, but it is cleaner to pick one.
- Map names in the config are the in-game ids (`bigmap`, `factory4_day`, `laboratory`, `lighthouse`, `rezervbase`, `sandbox`, `shoreline`, `tarkovstreets`, `woods`, and so on). The server log prints each one as it is extended.

## 💬 Join the Discord

Found a bug? Got an idea? Want to yell at the bots? Come hang out in Goob's Workshop, where I take requests and break things on purpose: https://discord.gg/S4J2jrF7q2

## License
MIT.

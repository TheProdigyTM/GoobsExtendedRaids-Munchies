# Changelog

## 1.1.0
- New: configurable drain while your stomach is blacked out (`destroyedStomachEnergyFactor` and `destroyedStomachHydrationFactor`, 5 is vanilla). Stacks with the normal drain multipliers.

## 1.0.0
- First 5.0 release. Folds Variant Raid Timers (4.1.x) into one mod and adds Munchies.
- Raid timers: adds minutes to every map's raid clock (EscapeTimeLimit, plus the Coop and PVE versions 5.0 added). Per-map overrides, an exclude list, and a stock-time guard so a map is never extended twice.
- Munchies: scales how fast you lose energy and hydration, separately.
- Everything lives in config/config.json.
- No MapVariants or SVM needed. Maps are checked at startup and again before every raid, so backported maps are caught too.

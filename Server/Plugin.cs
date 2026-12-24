using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Utils;
using Version = SemanticVersioning.Version;
using Range = SemanticVersioning.Range;

namespace GoobsExtendedRaids;

public sealed record ExtendedRaidsMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.theprodigalgoob.extendedraids";
    public string Name { get; init; } = "Goob's Extended Raids and Munchies";
    public string Author { get; init; } = "TheProdigalGoob";
    public List<string> Contributors { get; init; } = [];
    public Version Version { get; init; } = new("1.1.0");
    public Range SptVersion { get; init; } = new("~5.0.0");
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; } = [];
    public Dictionary<string, Range> ModDependencies { get; init; } = [];
    public string? Url { get; init; } = "https://github.com/TheProdigyTM/GoobsExtendedRaids-Munchies";
    public string License { get; init; } = "MIT";
}

public sealed class RaidTimersConfig
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("additionalMinutes")] public int AdditionalMinutes { get; set; } = 40;
    [JsonPropertyName("maxStockThresholdMinutes")] public int MaxStockThresholdMinutes { get; set; } = 55;
    [JsonPropertyName("excludedLocations")] public List<string> ExcludedLocations { get; set; } = ["hideout", "privatearea", "suburbs", "terminal", "town"];
    [JsonPropertyName("perMapAdditionalMinutes")] public Dictionary<string, int> PerMapAdditionalMinutes { get; set; } = new();
}

public sealed class MunchiesConfig
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("energyDrainMultiplier")] public double EnergyDrainMultiplier { get; set; } = 0.5;
    [JsonPropertyName("hydrationDrainMultiplier")] public double HydrationDrainMultiplier { get; set; } = 0.5;
    // How much faster you starve/dehydrate when your stomach is blacked out. 5 = vanilla. This stacks with the multipliers above
    // (blacked-out drain = normal drain x this factor), so with the default 0.5 multiplier a factor of 5 still means 2.5x vanilla normal drain.
    [JsonPropertyName("destroyedStomachEnergyFactor")] public double DestroyedStomachEnergyFactor { get; set; } = 5;
    [JsonPropertyName("destroyedStomachHydrationFactor")] public double DestroyedStomachHydrationFactor { get; set; } = 5;
}

public sealed class ExtendedRaidsConfig
{
    [JsonPropertyName("raidTimers")] public RaidTimersConfig RaidTimers { get; set; } = new();
    [JsonPropertyName("munchies")] public MunchiesConfig Munchies { get; set; } = new();
    [JsonPropertyName("verboseLog")] public bool VerboseLog { get; set; }
}

[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public sealed class Plugin(
    ISptLogger<Plugin> logger,
    ModHelper modHelper,
    SPTarkov.Server.Core.Models.Spt.Tables.GlobalTable globalTable,
    SPTarkov.Server.Core.Models.Spt.Tables.LocationTable locationTable) : IOnLoad
{
    private static readonly string[] TimeProps = ["EscapeTimeLimit", "EscapeTimeLimitCoop", "EscapeTimeLimitPVE"];

    private static ISptLogger<Plugin>? Log;
    private static ExtendedRaidsConfig Cfg = new();
    private static object? Locations;

    // Each map object is extended once per server run, no matter how many times we look at it.
    private static readonly HashSet<object> Done = new(ReferenceEqualityComparer.Instance);
    private static readonly HashSet<string> Said = new();

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        Log = logger;
        Locations = locationTable;
        var folder = modHelper.GetAbsolutePathToModFolder(typeof(Plugin).Assembly);
        Cfg = LoadConfig(folder);

        if (Cfg.RaidTimers.Enabled)
        {
            Sweep("startup");
            int hooks = HookRaidStart();
            logger.Info($"[ExtendedRaids] Raid timers on: +{Cfg.RaidTimers.AdditionalMinutes} min (maps are re-checked at every raid start, {hooks} hook).");
        }
        else
        {
            logger.Info("[ExtendedRaids] Raid timers are OFF in config.json.");
        }

        if (Cfg.Munchies.Enabled)
        {
            ApplyMunchies();
        }
        else
        {
            logger.Info("[ExtendedRaids] Munchies (hunger and thirst drain) are OFF in config.json.");
        }

        return Task.CompletedTask;
    }

    // ---------- config ----------

    private ExtendedRaidsConfig LoadConfig(string modFolder)
    {
        string dir = System.IO.Path.Join(modFolder, "config");
        string file = System.IO.Path.Join(dir, "config.json");
        var options = new JsonSerializerOptions { WriteIndented = true, PropertyNameCaseInsensitive = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        try
        {
            if (File.Exists(file))
            {
                return JsonSerializer.Deserialize<ExtendedRaidsConfig>(File.ReadAllText(file), options) ?? new ExtendedRaidsConfig();
            }

            Directory.CreateDirectory(dir);
            var fresh = new ExtendedRaidsConfig();
            File.WriteAllText(file, JsonSerializer.Serialize(fresh, options));
            logger.Info("[ExtendedRaids] No config.json found, wrote a default one.");
            return fresh;
        }
        catch (Exception ex)
        {
            logger.Error($"[ExtendedRaids] Could not read config.json, using defaults: {ex.Message}");
            return new ExtendedRaidsConfig();
        }
    }

    // ---------- helpers ----------

    private static string Normalize(string value) =>
        value.Replace(" ", "", StringComparison.Ordinal).Trim().ToLowerInvariant();

    private static object? Prop(object? o, string name) => o?.GetType().GetProperty(name)?.GetValue(o);

    private static object? Walk(object? start, params string[] path)
    {
        object? cur = start;
        foreach (var name in path)
        {
            cur = Prop(cur, name);
            if (cur is null) return null;
        }
        return cur;
    }

    private static object ConvertForProperty(double value, Type propType)
    {
        Type target = Nullable.GetUnderlyingType(propType) ?? propType;
        if (target == typeof(double)) return value;
        if (target == typeof(float)) return Convert.ToSingle(value);
        if (target == typeof(int)) return Convert.ToInt32(Math.Round(value));
        if (target == typeof(long)) return Convert.ToInt64(Math.Round(value));
        return Convert.ChangeType(value, target);
    }

    private static void SayOnce(string key, string message)
    {
        if (Said.Add(key)) Log?.Info(message);
    }

    // ---------- raid timers ----------

    private static void Sweep(string why)
    {
        if (Locations is null) return;

        object? dict = null;
        var getDict = Locations.GetType().GetMethod("GetDictionary", BindingFlags.Public | BindingFlags.Instance, Type.EmptyTypes);
        if (getDict is not null)
        {
            try { dict = getDict.Invoke(Locations, null); }
            catch (Exception ex) { Log?.Warning($"[ExtendedRaids] GetDictionary failed ({why}): {ex.Message}"); }
        }

        int seen = 0;
        if (dict is IDictionary map)
        {
            foreach (DictionaryEntry entry in map)
            {
                if (entry.Value is null) continue;
                seen++;
                ExtendLocation(entry.Value, entry.Key?.ToString() ?? "?");
            }
        }
        else
        {
            foreach (var p in Locations.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                object? value;
                try { value = p.GetValue(Locations); } catch { continue; }
                if (value is null || Prop(value, "Base") is null) continue;
                seen++;
                ExtendLocation(value, p.Name);
            }
        }

        if (Cfg.VerboseLog) Log?.Info($"[ExtendedRaids] Looked at {seen} maps ({why}).");
    }

    private static void ExtendLocation(object location, string mapKey)
    {
        if (Done.Contains(location)) return;

        object baseObj = Prop(location, "Base") ?? location;
        string mapId = Prop(baseObj, "Id")?.ToString() ?? mapKey;
        string idNorm = Normalize(mapId);
        string keyNorm = Normalize(mapKey);
        var t = Cfg.RaidTimers;

        if (t.ExcludedLocations.Any(x => { var nx = Normalize(x); return nx == idNorm || nx == keyNorm; }))
        {
            Done.Add(location);
            SayOnce(mapId + "|excl", $"[ExtendedRaids] '{mapId}' is in excludedLocations, leaving it alone.");
            return;
        }

        int extra = t.AdditionalMinutes;
        foreach (var kv in t.PerMapAdditionalMinutes)
        {
            var nk = Normalize(kv.Key);
            if (nk == idNorm || nk == keyNorm) { extra = kv.Value; break; }
        }
        if (extra <= 0)
        {
            Done.Add(location);
            SayOnce(mapId + "|zero", $"[ExtendedRaids] '{mapId}' has 0 extra minutes, leaving it alone.");
            return;
        }

        foreach (var propName in TimeProps)
        {
            var prop = baseObj.GetType().GetProperty(propName);
            if (prop is null || !prop.CanRead || !prop.CanWrite) continue;
            var raw = prop.GetValue(baseObj);
            if (raw is null) continue;

            double current = Convert.ToDouble(raw);
            if (current <= 0 || current > t.MaxStockThresholdMinutes)
            {
                SayOnce(mapId + "|" + propName,
                    $"[ExtendedRaids] '{mapId}' {propName} is {current} min, outside 1-{t.MaxStockThresholdMinutes} (already extended, or unset). Skipped.");
                continue;
            }

            double updated = current + extra;
            prop.SetValue(baseObj, ConvertForProperty(updated, prop.PropertyType));
            Log?.Info($"[ExtendedRaids] '{mapId}' {propName}: {current} min -> {updated} min");
        }

        Done.Add(location);
    }

    // Maps that other mods add after we load still get caught, because we look again right before every raid is built.
    public static void RaidStartPrefix()
    {
        try { Sweep("raid start"); }
        catch (Exception ex) { Log?.Warning($"[ExtendedRaids] Raid-start check failed: {ex.Message}"); }
    }

    private static int HookRaidStart()
    {
        int count = 0;
        try
        {
            var harmony = new Harmony("com.theprodigalgoob.extendedraids");
            var prefix = new HarmonyMethod(typeof(Plugin), nameof(RaidStartPrefix));
            var coreAsm = typeof(SPTarkov.Server.Core.Models.Spt.Tables.LocationTable).Assembly;
            var type = coreAsm.GetType("SPTarkov.Server.Core.Services.InRaid.LocationLifecycleService", false);
            if (type is null)
            {
                Log?.Warning("[ExtendedRaids] LocationLifecycleService not found, so no raid-start re-check (startup pass still ran).");
                return 0;
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.Name != "GenerateLocationAndLoot") continue;
                try { harmony.Patch(method, prefix: prefix); count++; }
                catch (Exception ex) { Log?.Warning($"[ExtendedRaids] Could not hook {method.Name}: {ex.Message}"); }
            }
        }
        catch (Exception ex)
        {
            Log?.Warning($"[ExtendedRaids] Raid-start hook failed: {ex.Message}");
        }
        return count;
    }

    // ---------- munchies ----------

    private void ApplyMunchies()
    {
        var existence = Walk(globalTable, "Configuration", "Health", "Effects", "Existence");
        if (existence is null)
        {
            logger.Warning("[ExtendedRaids] Could not find the hunger/thirst settings in globals (Configuration.Health.Effects.Existence). Munchies not applied.");
            return;
        }

        var m = Cfg.Munchies;
        var e = Scale(existence, "EnergyDamage", m.EnergyDrainMultiplier);
        var h = Scale(existence, "HydrationDamage", m.HydrationDrainMultiplier);
        var de = SetValue(existence, "DestroyedStomachEnergyTimeFactor", m.DestroyedStomachEnergyFactor);
        var dh = SetValue(existence, "DestroyedStomachHydrationTimeFactor", m.DestroyedStomachHydrationFactor);
        logger.Info($"[ExtendedRaids] Munchies on: food drain {e}, water drain {h}. Blacked stomach: food {de}, water {dh}.");
    }

    private static string SetValue(object target, string propName, double value)
    {
        var prop = target.GetType().GetProperty(propName);
        if (prop is null || !prop.CanRead || !prop.CanWrite) return $"{propName} not found (unchanged)";
        double v = value < 0 ? 0 : value;
        var raw = prop.GetValue(target);
        string before = raw is null ? "unset" : Convert.ToDouble(raw).ToString();
        prop.SetValue(target, ConvertForProperty(v, prop.PropertyType));
        return $"x{v} (was {before})";
    }

    private static string Scale(object target, string propName, double multiplier)
    {
        var prop = target.GetType().GetProperty(propName);
        if (prop is null || !prop.CanRead || !prop.CanWrite) return $"{propName} not found (unchanged)";
        var raw = prop.GetValue(target);
        if (raw is null) return $"{propName} unset (unchanged)";

        double mult = multiplier < 0 ? 0 : multiplier;
        double before = Convert.ToDouble(raw);
        double after = Math.Round(before * mult, 4);
        prop.SetValue(target, ConvertForProperty(after, prop.PropertyType));
        return $"x{mult} ({before} -> {after} per tick)";
    }
}

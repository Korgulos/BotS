using System.Text.Json;
using Protos;

namespace SwgohInspector;

internal sealed class ModLayouts
{
    private sealed record Layout(string Id, string Name, DateTimeOffset SavedAt,
        Dictionary<string, string[]> Units, Dictionary<string, string>? Names = null);
    private sealed record Roster(Dictionary<string, string[]> Units, HashSet<string> Mods,
        Dictionary<string, string> NameKeys, HashSet<string> Characters);

    private Roster? current;
    private bool stale;
    private bool live;
    private static string Folder => Path.Combine(BepInEx.Paths.BepInExRootPath, "mod-layouts");

    internal void Invalidate() => stale = true;

    internal void ReadCurrentInventory()
    {
        live = false;
        var inventory = GameControllerResolver.Inspect().Inventory?.Inventory;
        if (inventory == null) return;

        var units = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var byId = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var nameKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var characters = new HashSet<string>(StringComparer.Ordinal);
        var mods = new HashSet<string>(StringComparer.Ordinal);
        void AddUnit(UnitDO unit)
        {
            var definition = unit?.Definition?.BaseId;
            var id = unit?.Id;
            if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(definition)) return;
            if (!units.TryGetValue(definition, out var equipped))
                units.Add(definition, equipped = new List<string>());
            var nameKey = unit?.Definition?.NameKey;
            if (!string.IsNullOrWhiteSpace(nameKey)) nameKeys.TryAdd(definition, nameKey);
            if (unit?.Definition?.CombatType == CombatTypeEnum.CHARACTER) characters.Add(definition);
            byId.TryAdd(id, equipped);
            var equipment = unit?._statModEquipSet?.TryCast<StatModEquipmentSetDO>();
            if (equipment == null) return;
            for (var slot = StatModSlotEnum.STATMOD_SLOT_01; slot <= StatModSlotEnum.STATMOD_SLOT_06; slot++)
            {
                var mod = equipment.GetModForSlot(slot);
                if (mod != null && !string.IsNullOrEmpty(mod.Id) && mods.Add(mod.Id))
                    equipped.Add(mod.Id);
            }
        }

        var rosterUnits = inventory._unitRoster?.Units;
        if (rosterUnits == null) return;
        for (var i = 0; i < rosterUnits.Count; i++) AddUnit(rosterUnits.ValueAt(i));
        foreach (var mod in inventory.GetStatModList())
        {
            if (mod == null || string.IsNullOrEmpty(mod.Id)) return;
            if (!mods.Add(mod.Id)) continue;
            if (string.IsNullOrEmpty(mod.UnitEquippedToID)) continue;
            if (!byId.TryGetValue(mod.UnitEquippedToID, out var equipped)) return;
            equipped.Add(mod.Id);
        }
        // An incomplete live model must not replace a known roster.
        if (units.Count == 0 || mods.Count == 0 || (current != null && units.Count < current.Units.Count)) return;
        if (current != null && current.Units.Values.Any(mods => mods.Length > 0)
            && units.Values.All(mods => mods.Count == 0)) return;
        current = new(units.ToDictionary(unit => unit.Key, unit => unit.Value.ToArray()), mods, nameKeys, characters);
        stale = false;
        live = true;
    }

    internal void Capture(Inventory? inventory)
    {
        if (inventory?._unit == null || inventory._unequippedMod == null) return;
        var units = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var mods = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mod in inventory._unequippedMod)
            if (mod == null || string.IsNullOrEmpty(mod.Id) || !mods.Add(mod.Id)) return;

        foreach (var unit in inventory._unit)
        {
            if (unit == null || string.IsNullOrEmpty(unit.DefinitionId)) return;
            var equipped = new List<string>();
            if (unit._equippedStatMod != null)
            {
                foreach (var mod in unit._equippedStatMod)
                {
                    if (mod == null || string.IsNullOrEmpty(mod.Id) || !mods.Add(mod.Id)) return;
                    equipped.Add(mod.Id);
                }
            }
            if (!units.TryAdd(unit.DefinitionId.Split(':')[0], equipped.ToArray())) return;
        }

        if (units.Count == 0 || mods.Count == 0) return;
        current = new(units, mods, current?.NameKeys ?? new(StringComparer.Ordinal), current?.Characters ?? new(StringComparer.Ordinal));
        stale = false;
    }

    private static Layout Load(string path) =>
        JsonSerializer.Deserialize<Layout>(File.ReadAllText(path))
        ?? throw new InvalidOperationException("Snimak modova nije čitljiv.");

    internal object List()
    {
        var layouts = Directory.Exists(Folder)
            ? Directory.EnumerateFiles(Folder, "*.json").Select(Load).OrderByDescending(x => x.SavedAt).ToArray()
            : Array.Empty<Layout>();
        return new
        {
            available = current != null && !stale,
            live,
            unitCount = current?.Units.Count ?? 0,
            layouts = layouts.Select(x => new { id = x.Id, name = x.Name, savedAt = x.SavedAt, unitCount = x.Units.Count })
        };
    }

    internal object Save(string name)
    {
        var roster = RequireCurrent();
        name = name.Trim();
        if (name.Length is < 1 or > 80) throw new InvalidOperationException("Unesi naziv snimka do 80 znakova.");
        var id = Guid.NewGuid().ToString("N");
        var localizer = GameControllerResolver.InspectMods()?._localizationManager;
        var names = roster.Units.Keys.ToDictionary(unit => unit, unit => DisplayName(unit, localizer));
        var layout = new Layout(id, name, DateTimeOffset.UtcNow, roster.Units, names);
        Directory.CreateDirectory(Folder);
        var target = Path.Combine(Folder, id + ".json");
        var temporary = target + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(layout));
        File.Move(temporary, target);
        return List();
    }

    internal object Preview(string id)
    {
        var roster = RequireCurrent();
        var layout = LoadLayout(id);
        var owners = roster.Units.SelectMany(unit => unit.Value.Select(mod => (mod, unit.Key)))
            .ToDictionary(pair => pair.mod, pair => pair.Key, StringComparer.Ordinal);
        var localizer = GameControllerResolver.InspectMods()?._localizationManager;
        var changes = layout.Units.Select(unit =>
        {
            var equipped = roster.Units.GetValueOrDefault(unit.Key) ?? Array.Empty<string>();
            return new
            {
                unit = unit.Key,
                unitName = DisplayName(unit.Key, localizer, layout.Names),
                unitMissing = !roster.Units.ContainsKey(unit.Key),
                remove = equipped.Except(unit.Value).ToArray(),
                equip = unit.Value.Except(equipped).Select(mod =>
                {
                    var owner = owners.GetValueOrDefault(mod);
                    return new { id = mod, from = owner, fromName = owner == null ? null : DisplayName(owner, localizer, layout.Names),
                        missing = !roster.Mods.Contains(mod) };
                }).ToArray()
            };
        }).Where(unit => unit.unitMissing || unit.remove.Length > 0 || unit.equip.Length > 0)
            .OrderBy(unit => unit.unitName, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new { name = layout.Name, changes, swgohGgAllyCode = Plugin.SwgohGgAllyCode };
    }

    internal Dictionary<string, string[]> SavedUnits(string id) => LoadLayout(id).Units;

    internal object Browse()
    {
        var roster = LiveRoster();
        var localizer = GameControllerResolver.InspectMods()?._localizationManager;
        var characters = current!.Characters.Select(unit => new
        {
            id = unit,
            name = DisplayName(unit, localizer),
            modCount = roster.Units[unit].Length
        }).OrderBy(unit => unit.name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return new
        {
            characters,
            unequippedCount = roster.Mods.Count - roster.Units.Values.Sum(mods => mods.Length),
            swgohGgAllyCode = Plugin.SwgohGgAllyCode
        };
    }

    internal object BrowseMods(string? unit)
    {
        var roster = LiveRoster();
        var controller = GameControllerResolver.InspectMods();
        var inventory = controller?._inventoryDC ?? GameControllerResolver.Inspect().Inventory
            ?? throw new InvalidOperationException("Inventar modova nije dostupan.");
        var ids = unit == null
            ? roster.Mods.Except(roster.Units.Values.SelectMany(mods => mods))
            : roster.Units.GetValueOrDefault(unit) ?? throw new InvalidOperationException("Lik nije u rosteru.");
        var localizer = controller?._localizationManager;
        var mods = ids.Select(inventory.FindStatMod).Where(mod => mod?.Definition != null).Select(mod =>
        {
            var definition = mod.Definition;
            var set = definition.StatModSet;
            var setKey = set?.NameKey;
            var speed = 0f;
            var secondaries = mod.SecondaryStats;
            for (int i = 0; i < (secondaries?.Length ?? 0); i++)
            {
                var stat = secondaries![i];
                if (stat?.StatType == UnitStatEnum.SPEED && float.IsFinite(stat.StatValue))
                    speed = stat.StatValue;
            }

            return new
            {
                slot = (int)definition.ModSlot,
                set = string.IsNullOrWhiteSpace(setKey) ? set?.Id : localizer?.Localize(setKey, true, true) ?? set?.Id,
                level = mod.Level,
                stars = (int)definition.Rarity,
                tier = (int)mod.Tier,
                speed,
                locked = mod.IsLocked
            };
        }).OrderBy(mod => mod.slot).ThenByDescending(mod => mod.speed).ToArray();
        return new { mods };
    }

    internal object PlanningInventory()
    {
        var roster = LiveRoster();
        var controller = GameControllerResolver.InspectMods();
        var inventory = controller?._inventoryDC ?? GameControllerResolver.Inspect().Inventory
            ?? throw new InvalidOperationException("Inventar modova nije dostupan.");
        var units = inventory.Inventory?._unitRoster?.Units
            ?? throw new InvalidOperationException("Roster nije dostupan.");
        var localizer = controller?._localizationManager;
        var characters = new Dictionary<string, object>(StringComparer.Ordinal);
        for (int i = 0; i < units.Count; i++)
        {
            var unit = units.ValueAt(i);
            var definition = unit?.Definition;
            if (definition?.CombatType != CombatTypeEnum.CHARACTER || string.IsNullOrEmpty(definition.BaseId))
                continue;
            characters.TryAdd(definition.BaseId, new
            {
                name = DisplayName(definition.BaseId, localizer), level = unit!.CurrentLevel,
                gear = (int)unit.CurrentTier, relic = (int)(unit.Relic?.CurrentTier ?? 0),
                power = unit.UnitPower, canEquip = unit.IsModManagementAllowed
            });
        }

        static object? Stat(StatModStatDO? stat) => stat != null && float.IsFinite(stat.StatValue)
            ? new { type = stat.StatType.ToString(), value = stat.StatValue }
            : null;

        var mods = roster.Mods.Select(id =>
        {
            var mod = inventory.FindStatMod(id);
            var definition = mod?.Definition;
            if (mod == null || definition == null)
                throw new InvalidOperationException("Detaljni inventar nije kompletan.");
            var stats = mod.SecondaryStats;
            var secondaries = new List<object>();
            for (int i = 0; i < (stats?.Length ?? 0); i++)
                if (Stat(stats![i]) is { } entry) secondaries.Add(entry);
            return new
            {
                id, slot = (int)definition.ModSlot, set = definition.StatModSet?.Id,
                stars = (int)definition.Rarity, tier = (int)mod.Tier, level = mod.Level, locked = mod.IsLocked,
                primary = Stat(mod.PrimaryStat), secondaries, removeCost = mod.RemoveCost?.Count
            };
        }).ToArray();
        return new { characters, assignments = roster.Units, mods,
            capacity = controller?._gameConstants?.StatModMaxStorage };
    }

    internal string DisplayName(string unit) => DisplayName(unit, GameControllerResolver.InspectMods()?._localizationManager);

    private string DisplayName(string unit, LocalizationManager? localizer, Dictionary<string, string>? saved = null)
    {
        if (localizer != null && current?.NameKeys.GetValueOrDefault(unit) is { } key)
        {
            var name = localizer.Localize(key, true, true);
            if (!string.IsNullOrWhiteSpace(name) && !string.Equals(name, key, StringComparison.Ordinal))
                return name;
        }
        return saved?.GetValueOrDefault(unit) ?? unit;
    }
    internal (Dictionary<string, string[]> Units, HashSet<string> Mods) LiveRoster()
    {
        ReadCurrentInventory();
        if (!live || current == null)
            throw new InvalidOperationException("Aktivan roster nije dostupan. Otvori Mods u igri i probaj ponovo.");
        return (current.Units, current.Mods);
    }

    private static Layout LoadLayout(string id)
    {
        if (!Guid.TryParseExact(id, "N", out var parsed)) throw new InvalidOperationException("Nepoznat snimak.");
        return Load(Path.Combine(Folder, parsed.ToString("N") + ".json"));
    }

    private Roster RequireCurrent() => current != null && !stale
        ? current
        : throw new InvalidOperationException("Potreban je svež snimak inventara. Ponovo pokreni igru i sačekaj da se roster učita.");
}

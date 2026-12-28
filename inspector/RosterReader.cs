using Protos;
using System.Text.Json;

namespace SwgohInspector;

internal sealed class RosterReader
{
    private sealed record Category(string Id, string Name);
    private sealed record Entry(string Id, string Name, string Kind, int Level, int Stars,
        int? Gear, int? Relic, long Power, float? Speed, int? ModCount, Category[] Categories);

    private static readonly object Unavailable = new { available = false };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private object snapshot = Unavailable;
    private IntPtr rosterAddress;
    private DateTimeOffset nextRead;

    internal object Read()
    {
        var now = DateTimeOffset.UtcNow;
        var units = GameControllerResolver.Inspect().Inventory?.Inventory?._unitRoster?.Units;
        if (units == null || units.Count == 0)
        {
            rosterAddress = IntPtr.Zero;
            return Unavailable;
        }
        if (rosterAddress == units.Pointer && now < nextRead) return snapshot;

        var localizer = GameControllerResolver.InspectMods()?._localizationManager;
        string Localize(string? key, string fallback)
        {
            if (localizer == null || string.IsNullOrWhiteSpace(key)) return fallback;
            var name = localizer.Localize(key, true, true);
            return string.IsNullOrWhiteSpace(name) || name == key ? fallback : name;
        }

        var roster = new List<Entry>();
        for (var i = 0; i < units.Count; i++)
        {
            var unit = units.ValueAt(i);
            var definition = unit?.Definition;
            if (definition == null || string.IsNullOrWhiteSpace(definition.BaseId)) continue;
            var ship = definition.CombatType == CombatTypeEnum.SHIP;
            if (!ship && definition.CombatType != CombatTypeEnum.CHARACTER) continue;

            var categories = new List<Category>();
            var source = unit!.Categories;
            for (var j = 0; j < (source?.Count ?? 0); j++)
            {
                var category = source![j];
                if (category?.Visible == true && !string.IsNullOrWhiteSpace(category.Id))
                    categories.Add(new(category.Id, Localize(category.DescriptionKey, category.Id)));
            }

            int? modCount = null;
            if (!ship)
            {
                modCount = 0;
                var equipment = unit._statModEquipSet?.TryCast<StatModEquipmentSetDO>();
                if (equipment != null)
                    for (var slot = StatModSlotEnum.STATMOD_SLOT_01; slot <= StatModSlotEnum.STATMOD_SLOT_06; slot++)
                        if (equipment.GetModForSlot(slot) != null) modCount++;
            }

            float? speed = null;
            try
            {
                var value = unit.GetCalculatedStatValue(UnitStatEnum.SPEED, true, null, 0);
                if (float.IsFinite(value) && value > 0) speed = value;
            }
            catch (Exception) { /* The game can still be initializing a crew or stat calculator. */ }

            var relic = unit.Relic?.CurrentTier;
            int? relicLevel = relic.HasValue && relic.Value >= RelicTierEnum.UNLOCKED
                ? (int)relic.Value - (int)RelicTierEnum.UNLOCKED : null;
            roster.Add(new(definition.BaseId, Localize(definition.NameKey, definition.BaseId),
                ship ? "ship" : "character", unit.CurrentLevel,
                (int)unit.CurrentRarity - (int)RarityEnum.NO_STAR,
                ship ? null : (int)unit.CurrentTier - (int)UnitTierEnum.TIER_01 + 1,
                ship ? null : relicLevel,
                unit.UnitPower, speed, modCount,
                categories.OrderBy(category => category.Id, StringComparer.Ordinal).ToArray()));
        }
        if (roster.Count == 0) return Unavailable;
        snapshot = JsonSerializer.SerializeToElement(new
        {
            available = true,
            units = roster.OrderBy(unit => unit.Id, StringComparer.Ordinal).ToArray()
        }, JsonOptions);
        rosterAddress = units.Pointer;
        nextRead = now.AddSeconds(20);
        return snapshot;
    }
}

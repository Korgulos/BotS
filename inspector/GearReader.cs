using Protos;
using System.Text.Json;

namespace SwgohInspector;

internal sealed class GearReader
{
    private sealed record Ingredient(string Type, string Id, long Quantity);
    private sealed record Item(string Name, long Output, Ingredient[] Ingredients);
    private sealed record Tier(int Gear, string[] Equipment);
    private sealed record Unit(int Gear, Tier[] Tiers);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly object Unavailable = new { available = false };
    private DateTimeOffset nextRead;
    private IntPtr rosterAddress;
    private object snapshot = Unavailable;

    internal object Read()
    {
        var inventory = GameControllerResolver.Inspect().Inventory;
        var roster = inventory?.Inventory?._unitRoster?.Units;
        var data = inventory?._gameDataDC;
        if (roster == null || roster.Count == 0 || data == null)
        {
            rosterAddress = IntPtr.Zero;
            return Unavailable;
        }
        if (rosterAddress == roster.Pointer && DateTimeOffset.UtcNow < nextRead)
            return snapshot;

        var localizer = GameControllerResolver.InspectMods()?._localizationManager;
        string Name(string? key, string id)
        {
            if (localizer == null || string.IsNullOrEmpty(key)) return id;
            var value = localizer.Localize(key, true, true);
            return string.IsNullOrWhiteSpace(value) || value == key ? id : value;
        }

        var units = new SortedDictionary<string, Unit>(StringComparer.Ordinal);
        var equipment = new SortedDictionary<string, Item>(StringComparer.Ordinal);
        var materials = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var pending = new Queue<string>();
        var queued = new HashSet<string>(StringComparer.Ordinal);
        void AddEquipment(string id)
        {
            if (queued.Add(id)) pending.Enqueue(id);
        }

        for (int i = 0; i < roster.Count; i++)
        {
            var unit = roster.ValueAt(i);
            var definition = unit?.Definition;
            if (definition?.CombatType != CombatTypeEnum.CHARACTER || string.IsNullOrWhiteSpace(definition.BaseId))
                continue;
            var gear = (int)unit!.CurrentTier - (int)UnitTierEnum.TIER_01 + 1;
            if (gear < 1 || gear > 13) continue;
            var tiers = new List<Tier>();
            for (int tier = gear; tier < 13; tier++)
            {
                var definitionTier = unit.GetTierDefinition((UnitTierEnum)((int)UnitTierEnum.TIER_01 + tier - 1));
                var slots = definitionTier?.EquipmentSet;
                if (slots == null || slots.Count == 0) break;
                var missing = new List<string>();
                for (int slot = 0; slot < slots.Count; slot++)
                {
                    var id = slots[slot]?.Id;
                    if (string.IsNullOrEmpty(id) || (tier == gear && unit.IsEquipmentSlottedForIndex(slot)))
                        continue;
                    missing.Add(id);
                    AddEquipment(id);
                }
                tiers.Add(new(tier, missing.ToArray()));
            }
            units.TryAdd(definition.BaseId, new(gear, tiers.ToArray()));
        }

        while (pending.TryDequeue(out var id))
        {
            var definition = data.GetEquipmentDefinition(id);
            var recipe = definition?.Recipe ?? (definition == null ? null : data.GetRecipeForItem(id, definition.ItemType));
            var ingredients = new List<Ingredient>();
            var source = recipe?.Ingredients;
            for (int i = 0; i < (source?.Count ?? 0); i++)
            {
                var item = source![i];
                var type = item?.ItemType.ToString();
                if (item == null || string.IsNullOrEmpty(item.ID) ||
                    (type != "EQUIPMENT" && type != "MATERIAL" && type != "CURRENCY")) continue;
                var quantity = item.Quantity > 0 ? item.Quantity : item.MinQuantity;
                if (quantity <= 0) continue;
                var ingredientId = type == "CURRENCY" && Enum.TryParse<CurrencyTypeEnum>(item.ID, out var currency)
                    ? currency.ToString() : item.ID;
                ingredients.Add(new(type, ingredientId, quantity));
            }
            var result = recipe?.Result;
            var output = result != null && result.Quantity > 0 ? result.Quantity : result?.MinQuantity ?? 1;
            // Keep the finished item as the requirement when a recipe cannot be projected.
            if (ingredients.Count != (source?.Count ?? 0) || output <= 0) ingredients.Clear();
            foreach (var item in ingredients)
            {
                if (item.Type == "EQUIPMENT") AddEquipment(item.Id);
                else if (item.Type == "MATERIAL" && !materials.ContainsKey(item.Id))
                    materials.Add(item.Id, Name(data.GetCraftingMaterialDefinition(item.Id)?.NameKey, item.Id));
            }
            equipment.Add(id, new(Name(definition?.NameKey, id), Math.Max(1, output), ingredients.ToArray()));
        }

        if (units.Count == 0 || !units.Values.Any(unit => unit.Tiers.Length > 0)) return Unavailable;
        snapshot = JsonSerializer.SerializeToElement(new { available = true, units, equipment, materials }, JsonOptions);
        rosterAddress = roster.Pointer;
        nextRead = DateTimeOffset.UtcNow.AddSeconds(60);
        return snapshot;
    }
}

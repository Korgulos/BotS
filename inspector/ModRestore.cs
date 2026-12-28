using System.Text.Json;
using Il2CppInterop.Runtime;

namespace SwgohInspector;

internal sealed class ModRestore
{
    private readonly ModLayouts layouts;
    internal ModRestore(ModLayouts layouts) => this.layouts = layouts;
    private sealed record Step(string Unit, string[] Expected, string[] Remove, string[] Equip);
    private sealed record Cost(string Currency, long Amount);
    private sealed record Plan(Step[] Steps, Cost[] Costs);
    private sealed record Quote(string Token, string Layout, string Fingerprint, DateTimeOffset Expires);
    private Quote? quote;
    private Plan? active;
    private Dictionary<string, string[]>? desired;
    private int completed;
    private int callback;
    private DateTimeOffset deadline;
    private DateTimeOffset nextCheck;
    private bool pending;
    private bool uncertain;
    private Il2CppSystem.Action? onSuccess;
    private Il2CppSystem.Action? onComplete;
    private string state = "idle";
    private string message = "";

    internal object Prepare(string id)
    {
        EnsureAvailable();
        var plan = Build(id);
        quote = new(Guid.NewGuid().ToString("N"), id, JsonSerializer.Serialize(plan), DateTimeOffset.UtcNow.AddMinutes(2));
        return new { token = quote.Token, steps = plan.Steps.Length, costs = plan.Costs.Select(cost => new { currency = cost.Currency, amount = cost.Amount }),
            removeCount = plan.Steps.Sum(step => step.Remove.Length), equipCount = plan.Steps.Sum(step => step.Equip.Length) };
    }

    internal object Commit(string token)
    {
        EnsureAvailable();
        var prepared = quote;
        quote = null;
        if (prepared == null || prepared.Token != token || prepared.Expires <= DateTimeOffset.UtcNow)
            throw new InvalidOperationException("Potvrda je istekla. Pripremi vraćanje ponovo.");

        var plan = Build(prepared.Layout);
        if (JsonSerializer.Serialize(plan) != prepared.Fingerprint)
            throw new InvalidOperationException("Raspored ili trošak se promenio. Ponovo proveri plan.");

        completed = 0;
        active = plan;
        desired = layouts.SavedUnits(prepared.Layout);
        state = plan.Steps.Length == 0 ? "done" : "running";
        message = plan.Steps.Length == 0 ? "Raspored već odgovara snimku." : "Vraćanje rasporeda je pokrenuto.";
        return Status();
    }

    internal object Status() => new { state, message, completed, total = active?.Steps.Length ?? 0 };

    private void EnsureAvailable()
    {
        if (state == "running" || uncertain)
            throw new InvalidOperationException("Prethodno vraćanje još traje ili njegov ishod nije potvrđen.");
    }

    private static StatModDomainController Controller() => GameControllerResolver.InspectMods()
        ?? throw new InvalidOperationException("Otvori Characters > Mods u igri. Kontroler modova još nije dostupan.");

    private Plan Build(string id)
    {
        var controller = Controller();
        var live = layouts.LiveRoster();
        var saved = layouts.SavedUnits(id);
        var requested = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (unit, mods) in saved)
        {
            if (!live.Units.ContainsKey(unit)) throw new InvalidOperationException("Lik iz snimka nedostaje: " + layouts.DisplayName(unit));
            foreach (var mod in mods)
                if (!live.Mods.Contains(mod) || !requested.TryAdd(mod, unit))
                    throw new InvalidOperationException("Snimak sadrži mod koji nedostaje ili se ponavlja.");
        }

        var inventory = controller._inventoryDC ?? throw new InvalidOperationException("Inventar nije dostupan.");
        var removals = new List<Step>();
        var additions = new List<Step>();
        var costs = new Dictionary<CurrencyTypeEnum, long>();
        var modSlots = new Dictionary<string, StatModSlotEnum>(StringComparer.Ordinal);
        foreach (var (unit, mods) in live.Units.OrderBy(row => row.Key, StringComparer.Ordinal))
        {
            var goal = saved.GetValueOrDefault(unit);
            var remove = mods.Where(mod => goal != null ? !goal.Contains(mod)
                : requested.TryGetValue(mod, out var owner) && owner != unit).OrderBy(mod => mod).ToArray();
            var equip = goal?.Except(mods).OrderBy(mod => mod).ToArray() ?? Array.Empty<string>();
            if (remove.Length > 0)
                removals.Add(new(unit, mods.OrderBy(mod => mod).ToArray(), remove, Array.Empty<string>()));
            if (equip.Length > 0)
                additions.Add(new(unit, mods.Except(remove).OrderBy(mod => mod).ToArray(), Array.Empty<string>(), equip));

            foreach (var mod in remove)
            {
                var item = inventory.FindStatMod(mod)
                    ?? throw new InvalidOperationException("Opremljeni mod više nije dostupan.");
                modSlots[mod] = item.Definition?.ModSlot
                    ?? throw new InvalidOperationException("Slot moda za skidanje nije dostupan.");
                var cost = item.RemoveCost;
                if (cost == null || cost.Count < 0)
                    throw new InvalidOperationException("Igra nije potvrdila trošak skidanja moda.");
                costs[cost.Currency] = checked(costs.GetValueOrDefault(cost.Currency) + cost.Count);
            }
            foreach (var mod in equip)
                if (!modSlots.ContainsKey(mod))
                    modSlots[mod] = inventory.FindStatMod(mod)?.Definition?.ModSlot
                        ?? throw new InvalidOperationException("Slot moda za postavljanje nije dostupan.");
        }

        foreach (var (currency, amount) in costs)
            if (amount > 0 && inventory.GetCurrencyQuantity(currency) < amount)
                throw new InvalidOperationException("Nema dovoljno valute za vraćanje rasporeda.");

        var capacity = controller._gameConstants?.StatModMaxStorage ?? 0;
        return new(OrderSteps(removals, additions, live.Units, live.Mods, modSlots, capacity), costs.OrderBy(row => row.Key)
            .Select(row => new Cost(row.Key.ToString(), row.Value)).ToArray());
    }

    private static Step[] OrderSteps(List<Step> removals, List<Step> additions,
        Dictionary<string, string[]> initial, HashSet<string> owned,
        Dictionary<string, StatModSlotEnum> slots, int capacity)
    {
        var order = new List<Step>();
        var equipped = initial.ToDictionary(row => row.Key, row => row.Value.ToHashSet());
        var free = owned.Except(initial.Values.SelectMany(ids => ids)).ToHashSet();
        var takeOff = removals.ToDictionary(step => step.Unit, step => step.Remove.ToHashSet());
        var putOn = additions.ToDictionary(step => step.Unit, step => step.Equip.ToHashSet());
        var destinations = additions.SelectMany(step => step.Equip).ToHashSet();

        void AddStep(string unit, string[] remove, string[] equip)
        {
            var installed = equipped[unit];
            order.Add(new(unit, installed.OrderBy(id => id).ToArray(), remove, equip));
            installed.ExceptWith(remove);
            installed.UnionWith(equip);
            free.UnionWith(remove);
            free.ExceptWith(equip);
            if (remove.Length > 0 && takeOff.TryGetValue(unit, out var pendingRemoval))
            {
                pendingRemoval.ExceptWith(remove);
                if (pendingRemoval.Count == 0) takeOff.Remove(unit);
            }
            if (equip.Length > 0 && putOn.TryGetValue(unit, out var pendingEquip))
            {
                pendingEquip.ExceptWith(equip);
                if (pendingEquip.Count == 0) putOn.Remove(unit);
            }
        }

        while (takeOff.Count > 0 || putOn.Count > 0)
        {
            // Replace only the occupied slots for which the target mods are already free.
            var ready = putOn.FirstOrDefault(row => row.Value.Any(free.Contains));
            if (ready.Value != null)
            {
                var available = ready.Value.Where(free.Contains).OrderBy(id => id).ToArray();
                var wantedSlots = available.Select(id => slots[id]).ToHashSet();
                var replace = takeOff.GetValueOrDefault(ready.Key)?.Where(id => wantedSlots.Contains(slots[id]))
                    .OrderBy(id => id).ToArray() ?? Array.Empty<string>();
                if (replace.Length > 0 && free.Count >= capacity)
                {
                    // At capacity, first use an empty slot if the plan has one available.
                    var replacementSlots = replace.Select(id => slots[id]).ToHashSet();
                    available = available.Where(id => !replacementSlots.Contains(slots[id])).ToArray();
                    replace = Array.Empty<string>();
                }
                if (available.Length > 0)
                {
                    AddStep(ready.Key, replace, available);
                    continue;
                }
            }

            if (free.Count < capacity)
            {
                // Break swap cycles one mod at a time while leaving room for the next step.
                var cycle = takeOff.FirstOrDefault(row => row.Value.Any(destinations.Contains));
                if (cycle.Value != null)
                {
                    AddStep(cycle.Key, new[] { cycle.Value.Where(destinations.Contains).OrderBy(id => id).First() },
                        Array.Empty<string>());
                    continue;
                }
                if (putOn.Count == 0 && takeOff.Count > 0)
                {
                    var row = takeOff.First();
                    var remaining = row.Value.OrderBy(id => id).Take(capacity - free.Count).ToArray();
                    AddStep(row.Key, remaining, Array.Empty<string>());
                    continue;
                }
            }
            throw new InvalidOperationException("Nema dovoljno slobodnih mesta za privremeno skinute modove.");
        }
        return order.ToArray();
    }

    internal void Tick()
    {
        if (state != "running" || active == null) return;
        try
        {
            var step = active.Steps[completed];
            if (pending)
            {
                var result = Volatile.Read(ref callback);
                if (result != 1)
                {
                    if (result == -1) Fail("Igra nije prihvatila promenu za " + layouts.DisplayName(step.Unit) + ".");
                    else if (DateTimeOffset.UtcNow > deadline)
                    {
                        uncertain = true;
                        Fail("Ishod promene nije potvrđen. Proveri raspored u igri pre novog pokušaja.");
                    }
                    return;
                }

                if (DateTimeOffset.UtcNow < nextCheck) return;
                nextCheck = DateTimeOffset.UtcNow.AddMilliseconds(250);
                var roster = layouts.LiveRoster();
                var expected = step.Expected.Except(step.Remove).Concat(step.Equip).ToHashSet();
                if (!roster.Units.TryGetValue(step.Unit, out var equipped) || !expected.SetEquals(equipped))
                {
                    if (DateTimeOffset.UtcNow > deadline) Fail("Igra nije prikazala očekivani raspored za " + layouts.DisplayName(step.Unit) + ".");
                    return;
                }

                pending = false;
                completed++;
                if (completed == active.Steps.Length)
                {
                    if (desired != null && desired.Any(entry => !roster.Units.TryGetValue(entry.Key, out var mods)
                        || !entry.Value.ToHashSet().SetEquals(mods)))
                    {
                        Fail("Završna provera nije potvrdila ceo raspored.");
                        return;
                    }
                    state = "done";
                    message = "Sačuvani raspored je vraćen i proveren.";
                }
                return;
            }
            Send(step);
        }
        catch (Exception ex) { Fail(ex.GetBaseException().Message); }
    }

    private void Send(Step step)
    {
        var roster = layouts.LiveRoster();
        if (!roster.Units.TryGetValue(step.Unit, out var equipped) || !step.Expected.ToHashSet().SetEquals(equipped))
            throw new InvalidOperationException("Raspored se promenio tokom vraćanja. Uporedi snimak ponovo.");
        if (step.Equip.Any(id => roster.Units.Values.Any(mods => mods.Contains(id))))
            throw new InvalidOperationException("Mod za postavljanje više nije slobodan.");

        var controller = Controller();
        var inventory = controller._inventoryDC ?? throw new InvalidOperationException("Inventar nije dostupan.");
        var unit = inventory.GetUnitWithBaseIdFromRoster(step.Unit, UnitRosterType.ROSTER_LEGACY)
            ?? throw new InvalidOperationException("Lik više nije dostupan: " + layouts.DisplayName(step.Unit));
        var toEquip = new Il2CppSystem.Collections.Generic.List<StatModDO>();
        var toRemove = new Il2CppSystem.Collections.Generic.List<StatModDO>();
        foreach (var id in step.Equip)
            toEquip.Add(inventory.FindStatMod(id) ?? throw new InvalidOperationException("Mod više nije dostupan."));
        foreach (var id in step.Remove)
            toRemove.Add(inventory.FindStatMod(id) ?? throw new InvalidOperationException("Mod više nije dostupan."));

        callback = 0;
        onSuccess = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>((Action)(() => Volatile.Write(ref callback, 1)));
        onComplete = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>((Action)(() => Interlocked.CompareExchange(ref callback, -1, 0)));
        pending = true;
        nextCheck = DateTimeOffset.MinValue;
        deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        try
        {
            controller.UpdateMods(unit,
                toEquip.Cast<Il2CppSystem.Collections.Generic.IEnumerable<StatModDO>>(),
                toRemove.Cast<Il2CppSystem.Collections.Generic.IEnumerable<StatModDO>>(),
                onSuccess, onComplete, false);
        }
        catch { uncertain = true; throw; }
    }

    private void Fail(string reason)
    {
        state = "failed";
        message = reason + " Dovršeno koraka: " + completed + ".";
        pending = false;
    }
}

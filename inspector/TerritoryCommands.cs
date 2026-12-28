using Il2CppInterop.Runtime;

namespace SwgohInspector;

internal sealed class TerritoryCommands
{
    private const TerritoryZoneCommandStateEnum None = TerritoryZoneCommandStateEnum.NONE;
    private const TerritoryZoneCommandStateEnum Priority = TerritoryZoneCommandStateEnum.FOCUSED;
    private const TerritoryZoneCommandStateEnum Prohibited = TerritoryZoneCommandStateEnum.IGNORED;

    private sealed record Mission(ITerritoryZone Zone, string Kind);
    private sealed record Planet(ITerritoryZone Zone, List<Mission> Missions);
    private sealed record Board(TerritoryDomainController Controller, TerritoryBattleStatusDO Battle,
        bool CanEdit, int MessageLimit, List<Planet> Planets);

    private sealed class Operation
    {
        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal readonly DateTime Started = DateTime.UtcNow;
        internal string State = "pending";
        internal Il2CppSystem.Action? Success;
        internal Il2CppSystem.Action? Failure;
    }

    private Operation? operation;

    internal object View()
    {
        var board = ReadBoard();
        if (board == null)
            return new { available = false, message = "Nema učitane aktivne TB mape. Otvori Territory Battle u igri." };

        return new
        {
            available = true,
            canEdit = board.CanEdit,
            battleKey = TerritoryCapture.Key(board.Battle.InstanceID),
            phase = board.Battle.CurrentRound,
            messageLimit = board.MessageLimit,
            planets = board.Planets.Select(planet => new
            {
                key = TerritoryCapture.Key(planet.Zone.ZoneInstanceID),
                name = ZoneName(board.Controller, planet.Zone, "Planeta"),
                state = planet.Zone.CommandState.ToString(),
                message = planet.Zone.CommandMessage ?? "",
                editable = board.CanEdit && IsOrder(planet.Zone.CommandState),
                missions = planet.Missions.Select(mission => new
                {
                    key = TerritoryCapture.Key(mission.Zone.ZoneInstanceID),
                    name = ZoneName(board.Controller, mission.Zone, ""),
                    kind = mission.Kind,
                    state = mission.Zone.CommandState.ToString(),
                    editable = board.CanEdit && mission.Zone.ZoneState == TerritoryZoneStateEnum.OPEN
                        && IsOrder(mission.Zone.CommandState)
                }).ToArray()
            }).ToArray()
        };
    }

    internal object Save(string battleKey, int phase, string planetKey, string? missionKey,
        string expected, string value, string? expectedState, string? desiredState)
    {
        if (operation?.State == "pending")
            throw new InvalidOperationException("Sačekaj potvrdu prethodne TB komande.");

        var board = ReadBoard();
        if (board == null || TerritoryCapture.Key(board.Battle.InstanceID) != battleKey ||
            board.Battle.CurrentRound != phase)
            throw new InvalidOperationException("Aktivna TB faza se promenila. Osveži prikaz.");
        if (!board.CanEdit)
            throw new InvalidOperationException("Za izmenu TB komandi potrebna su ovlašćenja vođe ili oficira u igri.");

        var planet = board.Planets.SingleOrDefault(p => TerritoryCapture.Key(p.Zone.ZoneInstanceID) == planetKey)
            ?? throw new InvalidOperationException("Planeta više nije aktivna. Osveži prikaz.");
        ITerritoryZone zone;
        TerritoryZoneCommandStateEnum state;
        string message;
        if (missionKey == null)
        {
            zone = planet.Zone;
            message = value;
            if ((expectedState == null) != (desiredState == null))
                throw new InvalidOperationException("Nedostaje stanje Deploy komande. Osveži prikaz.");
            if (!IsOrder(zone.CommandState) || (zone.CommandMessage ?? "") != expected ||
                (expectedState != null && zone.CommandState.ToString() != expectedState))
                throw new InvalidOperationException("Komanda planete se promenila u igri. Osveži prikaz.");
            state = desiredState == null ? zone.CommandState : ParseOrder(desiredState);
            if (message.Length > board.MessageLimit || message.Any(c => char.IsControl(c) && c != '\n'))
                throw new InvalidOperationException("Tekst sadrži nedozvoljene znakove ili prelazi ograničenje igre.");
            if (message == expected && state == zone.CommandState)
                return new { state = "unchanged" };
        }
        else
        {
            zone = planet.Missions.SingleOrDefault(m => TerritoryCapture.Key(m.Zone.ZoneInstanceID) == missionKey)?.Zone
                ?? throw new InvalidOperationException("Misija više nije dostupna na toj planeti.");
            if (zone.ZoneState != TerritoryZoneStateEnum.OPEN || zone.CommandState.ToString() != expected)
                throw new InvalidOperationException("Komanda misije se promenila u igri. Osveži prikaz.");
            state = ParseOrder(value);
            message = zone.CommandMessage ?? "";
            if (zone.CommandState == state)
                return new { state = "unchanged" };
        }

        var service = board.Controller._territoryService
            ?? throw new InvalidOperationException("Servis Territory Battle nije dostupan.");
        var next = new Operation();
        next.Success = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(() => next.State = "saved"));
        next.Failure = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(() => next.State = "failed"));
        if (next.Success == null || next.Failure == null)
            throw new InvalidOperationException("Potvrda komande igre nije dostupna.");

        operation = next;
        try
        {
            // The authenticated game service validates the request and updates the game state.
            service.CommandTerritory(board.Battle.InstanceID, zone.ZoneInstanceID, message, state, false,
                next.Success, null, next.Failure);
        }
        catch
        {
            next.State = "unknown";
            throw new InvalidOperationException("Igra nije potvrdila ishod komande. Osveži prikaz i proveri stanje.");
        }
        return new { state = next.State, operationId = next.Id };
    }

    internal object Status(string id)
    {
        if (operation == null || id != operation.Id)
            return new { state = "unknown" };
        return new { state = operation.State == "pending" && DateTime.UtcNow - operation.Started > TimeSpan.FromSeconds(20)
            ? "unknown" : operation.State };
    }

    private static bool IsOrder(TerritoryZoneCommandStateEnum state) => state is None or Priority or Prohibited;

    private static TerritoryZoneCommandStateEnum ParseOrder(string state) => state switch
    {
        "NONE" => None,
        "FOCUSED" => Priority,
        "IGNORED" => Prohibited,
        _ => throw new InvalidOperationException("Izaberi važeću TB komandu.")
    };

    private static Board? ReadBoard()
    {
        var controller = GameControllerResolver.InspectTerritory();
        var player = controller?._playerDC;
        if (controller == null || player?.Player == null)
            return null;

        var active = new List<TerritoryBattleStatusDO>();
        foreach (var battle in ReadItems(player.GetActivePlayableTerritoryBattles(), "aktivne bitke"))
        {
            if (battle != null && !battle.IsInvalid && !battle.MapCompletedEarly &&
                battle.GetCurrentPhase() == TerritoryMapPhaseEnum.ATTACK)
                active.Add(battle);
        }
        var map = active.Count == 1 ? active[0] : active.SingleOrDefault(battle => battle.IsBattleSelected);
        if (map == null || string.IsNullOrEmpty(map.InstanceID))
            return null;

        var role = player.Player.GetPlayerGuildMember();
        var limit = controller._gameConstants?.TerritoryCustomOrdersLengthLimit ?? 0;
        var canEdit = (role?.IsExecutive == true || role?.IsLeader == true) &&
            !map.IsRoundTallying() && limit > 0 && controller._territoryService != null;
        var planets = new List<Planet>();
        foreach (var planet in ReadItems(map.ConflictZoneStatuses, "planete"))
        {
            if (planet == null || planet.ZoneState != TerritoryZoneStateEnum.OPEN ||
                string.IsNullOrEmpty(planet.ZoneInstanceID))
                continue;

            var missions = new List<Mission>();
            foreach (var zone in ReadItems(map.GetPeripheralZonesForConflict(planet.ZoneInstanceID), "misije planete"))
            {
                if (zone == null || string.IsNullOrEmpty(zone.ZoneInstanceID))
                    continue;
                string? kind = zone.TryCast<TerritoryStrikeZoneStatusDO>() != null ? "combat"
                    : zone.TryCast<TerritoryCovertZoneStatusDO>() != null ? "special"
                    : zone.TryCast<TerritoryReconZoneStatusDO>() != null ? "operations" : null;
                if (kind != null)
                    missions.Add(new Mission(zone, kind));
            }
            planets.Add(new Planet(planet, missions));
        }
        return new Board(controller, map, canEdit, limit, planets);
    }

    private static List<T> ReadItems<T>(Il2CppSystem.Collections.Generic.IEnumerable<T>? source, string label)
        where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        if (source == null)
            return new List<T>();
        try
        {
            var native = source.TryCast<Il2CppSystem.Collections.Generic.List<T>>()
                ?? new Il2CppSystem.Collections.Generic.List<T>(source);
            var items = new List<T>(native.Count);
            for (int i = 0; i < native.Count; i++)
            {
                if (native[i] is { } item)
                    items.Add(item);
            }
            return items;
        }
        catch
        {
            throw new InvalidOperationException("Igra nije mogla da učita TB podatke za „" + label + "“.");
        }
    }

    private static string ZoneName(TerritoryDomainController controller, ITerritoryZone zone, string fallback)
    {
        var key = zone.ZoneDefinition?.NameKey;
        if (string.IsNullOrEmpty(key))
            return fallback;
        var name = controller._lm?.Localize(key, true, true);
        return string.IsNullOrWhiteSpace(name) || name == key ? fallback : name;
    }
}

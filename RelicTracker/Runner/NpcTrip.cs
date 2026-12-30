using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using RelicTracker.IPC;

namespace RelicTracker.Runner;

internal static class NpcTrip
{
    public static bool InReach(IGameObject npc) =>
        Svc.Objects.LocalPlayer is { } player && !Svc.Condition[ConditionFlag.Mounted] && StandingSpot.InReach(npc.Position, player.Position);

    public static string? GoTo(uint territory, uint dataId, Func<IGameObject?>? find = null)
    {
        find ??= () => Nearby(dataId);
        var seen = Svc.ClientState.TerritoryType == territory ? find() : null;
        if (seen is not null && InReach(seen))
        {
            MappingTheRealmIpc.StopOurs();
            return null;
        }

        return MappingTheRealmIpc.TryTravelToNpc(territory, dataId, seen?.Position,
            () => find() is { } npc && Svc.Objects.LocalPlayer is { } player
                ? StandingSpot.Around(npc.Position, player.Position, StandingSpot.Others(Svc.Objects, player.Position), MappingTheRealmIpc.Floor,
                    spot => StandingSpot.Sees(spot, npc.Position), spot => StandingSpot.CanLand(spot, player.Position))
                : [],
            out var error) ? null : error;
    }

    public static IGameObject? Nearby(uint dataId) =>
        Svc.Objects.LocalPlayer is { } player
            ? Svc.Objects.Where(obj => obj.BaseId == dataId && obj.IsTargetable).MinBy(obj => System.Numerics.Vector3.Distance(obj.Position, player.Position))
            : null;
}

using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using RelicTracker.IPC;
using System.Numerics;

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
            () => find() is { } npc && Svc.Objects.LocalPlayer is { } player && CanSwitch(territory, npc.Position, player.Position)
                ? StandingSpot.Around(npc.Position, player.Position, StandingSpot.Others(Svc.Objects, player.Position), MappingTheRealmIpc.Floor,
                    spot => StandingSpot.Sees(spot, npc.Position), spot => StandingSpot.CanLand(spot, player.Position))
                : [],
            out var error) ? null : error;
    }

    // Switching routes stops the player, and in the middle of a jump that drops them short.
    private static bool CanSwitch(uint territory, Vector3 npc, Vector3 player) =>
        Svc.ClientState.TerritoryType == territory && Vector3.Distance(npc, player) <= StandingSpot.LookRange &&
        !Svc.Condition.Any(ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51, ConditionFlag.Jumping, ConditionFlag.Casting, ConditionFlag.MountOrOrnamentTransition);

    public static IGameObject? Nearby(uint dataId) =>
        Svc.Objects.LocalPlayer is { } player
            ? Svc.Objects.Where(obj => obj.BaseId == dataId && obj.IsTargetable).MinBy(obj => Vector3.Distance(obj.Position, player.Position))
            : null;
}

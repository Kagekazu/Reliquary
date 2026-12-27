using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game.Control;

namespace RelicTracker.Runner;

internal static unsafe class LiveTarget
{
    // The game's target can be an object it already deleted, and calling the game on that one crashes it.
    public static IGameObject? Current
    {
        get
        {
            var address = (nint)TargetSystem.Instance()->Target;
            return Svc.Objects.FirstOrDefault(obj => obj.Address == address);
        }
    }
}

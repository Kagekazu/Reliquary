using Dalamud.Game.ClientState.Conditions;
using ECommons;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner.Crafting;

public static unsafe class CraftingLog
{
    public static bool Open => Svc.Condition[ConditionFlag.Crafting] || Svc.Condition[ConditionFlag.PreparingToCraft];

    public static void Close()
    {
        if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("RecipeNote", out var window) && GenericHelpers.IsAddonReady(window))
        {
            Callback.Fire(window, true, -1);
        }
    }
}

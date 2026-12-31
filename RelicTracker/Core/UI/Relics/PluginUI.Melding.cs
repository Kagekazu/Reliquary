using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using Lumina.Excel.Sheets;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint MeldingUnlock = 11;

    // The game asks for any crafter at the weapon's level (IDA 0x141050E80, game 2026.11.25).
    private static unsafe bool CanMeld(uint weapon) =>
        UIState.Instance()->IsUnlockLinkUnlocked(MeldingUnlock)
        && Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(weapon) is { } item
        && Enumerable.Range((int)Job.CRP, 8).Any(job => JobLevel((Job)job) >= item.LevelEquip);
}

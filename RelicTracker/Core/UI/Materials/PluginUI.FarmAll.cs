using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private void DrawFarmActions(RelicLine line, IReadOnlyList<ShoppingMaterialRow> rows, string runTitle)
    {
        var missing = rows.Where(row => row.Resolved && row.Short > 0).ToArray();
        var fates = missing.Where(row => catalog.Farming?.Items.ContainsKey(row.ItemId) == true).ToArray();
        var duties = missing.Where(row => catalog.Farming?.Duties.ContainsKey(row.ItemId) == true).ToArray();
        if (fates.Length > 0 && !BossModIpc.IsReady)
        {
            DrawSetUpButton("Boss Mod");
        }

        if (fates.Length > 0 && !MappingTheRealmIpc.IsReady)
        {
            DrawSetUpButton("MappingTheRealm");
        }

        if (duties.Length > 0 && !AutoDutyIpc.IsReady)
        {
            DrawSetUpButton("AutoDuty");
        }

        ShoppingMaterialRow[] runnable = [.. BossModIpc.IsReady && MappingTheRealmIpc.IsReady ? fates : [], .. AutoDutyIpc.IsReady ? duties : []];
        if (runnable.Length > 0)
        {
            List<ManualStep> manual = [];
            DrawRunButton(MaterialsStrings.FarmAll, runTitle, () => PlanFarmAll(line, runnable, manual), manual: manual);
        }
    }

    private List<StepAction> PlanFarmAll(RelicLine line, IReadOnlyList<ShoppingMaterialRow> rows, List<ManualStep> manual)
    {
        List<StepAction> actions = [];
        foreach (var stage in rows.GroupBy(row => row.ForSteps.FirstOrDefault(step => catalog.FarmFor(line.CollectType, step) is not null)))
        {
            if (stage.Key is not { } step || catalog.FarmFor(line.CollectType, step) is not { } farm)
            {
                continue;
            }

            var tier = line.Steps.IndexOf(step);
            var slot = FarmSlot(line, tier, farm.EquipPrevious);
            if (slot < 0)
            {
                manual.Add(farm.EquipPrevious
                    ? Loc.Format(MaterialsStrings.FarmNeedsWeapon, GameText.Name(line.StepName(tier - 1)), GameText.Name(step))
                    : Loc.Format(MaterialsStrings.FarmNeedsJob, EquipLevel(line, tier), GameText.Name(step)));
                continue;
            }

            var job = line.JobList[slot];
            List<StepAction> farms = [];
            var drops = stage.Where(row => catalog.Farming!.Items.ContainsKey(row.ItemId))
                .Select(row => (Name: row.DisplayMaterial, catalog.Farming!.Items[row.ItemId].Zones, Left: LeftToFarm(row))).ToArray();
            if (drops.Length > 0)
            {
                farms.Add(NeedsBagSpace(FarmAction(
                    GameText.Name(step),
                    [.. drops.SelectMany(drop => drop.Zones.Select(zone => (drop.Name, zone)))],
                    () => [.. drops.Where(drop => drop.Left() > 0).SelectMany(drop => drop.Zones).Distinct()])));
            }

            foreach (var row in stage.Where(row => catalog.Farming!.Duties.ContainsKey(row.ItemId)))
            {
                if (PickDropDuty(row.ItemId, job) is null)
                {
                    manual.Add(ToGet(row.ItemId, row.DisplayMaterial, row.Short, LeftToFarm(row)));
                    continue;
                }

                farms.Add(NeedsBagSpace(DropDutyAction(row.ItemId, row.DisplayMaterial, job, LeftToFarm(row), false)));
            }

            List<StepAction> before = [];
            if (farms.Count == 0 || !PlanFarmQuests(line, step, slot, farm, before, manual))
            {
                continue;
            }

            if ((actions.Count > 0 || !IsOnJob(job)) && GearsetFor(job) is var gearset and >= 0)
            {
                actions.Add(SwitchJobAction(job, gearset));
            }

            actions.AddRange(before);
            if (farm.EquipPrevious)
            {
                actions.Add(EquipRelicAction(line.RelicId(slot, tier - 1)));
            }

            actions.AddRange(farms);
        }

        return actions;
    }

    private static int EquipLevel(RelicLine line, int tier) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Item>().GetRowOrDefault(line.RelicId(0, tier))?.LevelEquip ?? 0;

    private static int FarmSlot(RelicLine line, int tier, bool wearsPrevious) => Enumerable.Range(0, line.JobList.Count)
        .Where(slot => (IsOnJob(line.JobList[slot]) || GearsetFor(line.JobList[slot]) >= 0)
                       && JobLevel(line.JobList[slot]) >= EquipLevel(line, tier)
                       && (!wearsPrevious || GetOnCharacterItemCount(line.RelicId(slot, tier - 1)) > 0))
        .OrderByDescending(slot => IsOnJob(line.JobList[slot]))
        .ThenByDescending(slot => JobLevel(line.JobList[slot]))
        .FirstOrDefault(-1);

    private bool PlanFarmQuests(RelicLine line, string step, int slot, FarmStep farm, List<StepAction> actions, List<ManualStep> manual)
    {
        if (catalog.QuestsFor(line.CollectType, step)?.ForSlot(slot) is not { } quests)
        {
            return true;
        }

        if (!farm.AcceptFirst)
        {
            return PlanPrerequisites(quests, [], new HashSet<uint>(), actions, actions, manual, step, line.RelicId(slot, line.Steps.IndexOf(step) - 1), line.JobList[slot]);
        }

        var quest = UpgradeQuest(quests);
        if (quest == 0)
        {
            return true;
        }

        if (!IsQuestAccepted(quest + 65536u) && !QuestionableIpc.CanStart(quest))
        {
            manual.Add(QuestionableIpc.IsReady
                ? Loc.Format(RelicsStrings.RunnerQuestNotUnlocked, QuestName(quest))
                : NeedsPlugin(Loc.Format(RelicsStrings.RunnerDoQuest, QuestName(quest)), "Questionable"));
            return false;
        }

        actions.Add(AcceptQuestAction(quest, true));
        return true;
    }

    private Func<uint> LeftToFarm(ShoppingMaterialRow row)
    {
        var target = row.OwnedInventory + row.Short;
        return () =>
        {
            InvalidateOwnedCountCache();
            var owned = CreateOwnedLookup()(row.ItemId);
            return target > owned ? target - owned : 0;
        };
    }
}

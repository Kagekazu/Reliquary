using Dalamud.Game.ClientState.Conditions;
using ECommons;
using ECommons.ExcelServices;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;
using RelicTracker.Runner.Crafting;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker;

public sealed partial class PluginUI
{
    // From Questionable (Kagekazu fork), Data/ShopData.cs.
    private static readonly Lazy<ILookup<uint, uint[]>> GilShopQuests = new(() =>
    {
        var shops = Svc.Data.GetExcelSheet<GilShop>();
        return Svc.Data.GetSubrowExcelSheet<GilShopItem>()
            .SelectMany(rows => rows)
            .Where(row => row.Item.RowId != 0)
            .ToLookup(row => row.Item.RowId, row => row.QuestRequired.Select(quest => quest.RowId)
                .Append(shops.GetRowOrDefault(row.RowId)?.Quest.RowId ?? 0)
                .Where(quest => quest != 0)
                .ToArray());
    });

    private static bool SoldForGil(uint itemId) => GilShopQuests.Value[itemId].Any(quests => quests.All(quest => IsQuestDone(quest)));

    // From Questionable (Kagekazu fork), Controller/Steps/Shared/Craft.cs.
    private static IReadOnlyList<CraftPlan.Recipe> CraftRecipes(uint itemId) =>
        Svc.Data.GetExcelSheet<RecipeLookup>().GetRowOrDefault(itemId) is not { } lookup
            ? []
            : [.. new[] { lookup.CRP, lookup.BSM, lookup.ARM, lookup.GSM, lookup.LTW, lookup.WVR, lookup.ALC, lookup.CUL }
                .Where(recipe => recipe.RowId != 0)
                .Select(recipe => recipe.ValueNullable)
                .OfType<Recipe>()
                .Select(recipe => new CraftPlan.Recipe(recipe.RowId, (Job)(recipe.CraftType.RowId + (uint)Job.CRP), recipe.RecipeLevelTable.Value.ClassJobLevel,
                    recipe.AmountResult, [.. Enumerable.Range(0, recipe.Ingredient.Count).Select(index => (recipe.Ingredient[index].RowId, (int)recipe.AmountIngredient[index]))]))];

    // Without its master recipe book an item has to be bought, and materials for it would be wasted.
    private static unsafe IReadOnlyList<CraftPlan.Recipe> KnownRecipes(uint itemId) =>
        [.. CraftRecipes(itemId).Where(recipe => Svc.Data.GetExcelSheet<Recipe>().GetRowOrDefault(recipe.RecipeId)?.SecretRecipeBook.RowId is not (> 0 and var book)
            || PlayerState.Instance()->IsSecretRecipeBookUnlocked(book))];

    private static Job JobOf(string? abbreviation) => Enum.TryParse<Job>(abbreviation, true, out var job) ? job : default;

    private static int JobLevel(Job job) =>
        Svc.Data.GetExcelSheet<ClassJob>().GetRowOrDefault((uint)job) is { } classJob ? Svc.PlayerState.GetClassJobLevel(classJob) : 0;

    private static Job CraftJob(RelicLine line, int slot) =>
        ExpansionNames.IsTools(line.Expansion) && slot is >= 0 and <= 7 ? (Job)((uint)Job.CRP + (uint)slot) : (Job)Svc.PlayerState.ClassJob.RowId;

    private List<CraftPlan.Material> CraftMaterials(IEnumerable<(uint ItemId, int Missing)> targets, Job preferred, Func<uint, int>? coming = null)
    {
        (uint ItemId, int Missing)[] craftable = [.. targets.Where(target => target.Missing > 0 && CraftRecipes(target.ItemId).Count > 0)];
        if (craftable.Length == 0)
        {
            return [];
        }

        Dictionary<uint, int> retainers = [];
        return CraftPlan.Make(craftable, preferred, new(
            itemId => (int)GetOnCharacterItemCount(itemId) + (coming?.Invoke(itemId) ?? 0),
            KnownRecipes,
            JobLevel,
            itemId => retainers.TryGetValue(itemId, out var held) ? held : retainers[itemId] = !MappingTheRealmIpc.IsReady ? 0
                : (int)MogVaultIpc.Locations(CharacterScope.CurrentContentId, [itemId]).Where(IsTakeable).Sum(entry => entry.Quantity),
            itemId => KnightshopperIpc.IsReady && SoldForGil(itemId),
            itemId => GatherChillIpc.IsReady && GatherChillIpc.CanGather(itemId),
            itemId => WahToolsIpc.IsReady && Fish.Value.Contains(itemId) && WahToolsIpc.CanCatch(itemId),
            CanDesynthesizeFor)).Materials;
    }

    private static List<string> MissingForCraft(IEnumerable<CraftPlan.Material> materials) =>
        [.. materials.Where(material => material.Source == CraftPlan.ESource.Missing).Select(MaterialText)];

    private static IEnumerable<ManualStep> CraftMaterialsToGet(IEnumerable<CraftPlan.Material> materials) =>
        materials.Where(material => material.Source == CraftPlan.ESource.Missing).Select(material => ToGet(material.ItemId, ItemDisplayNames.Resolve(material.ItemId), (uint)material.Amount,
            () => (uint)Math.Clamp(material.Total - (int)GetOnCharacterItemCount(material.ItemId), 0, material.Amount)));

    private static string MaterialText(CraftPlan.Material material) => $"{material.Amount:N0} × {ItemDisplayNames.Resolve(material.ItemId)}";

    private IEnumerable<(uint ItemId, bool Hq, int Missing)> CraftItems(RelicLine line, string stepName, int slot) =>
        GetStepItems(line, stepName, slot).Where(item => item.Obtain == "craft" && item.Depth == 0 && item.ItemId != 0)
            .Select(item => (item.ItemId, item.Hq, (int)Math.Max(item.Need, item.Owned) - (int)item.Owned));

    private IEnumerable<(uint ItemId, int Missing)> CraftTargets(RelicLine line, string stepName, int slot) =>
        CraftItems(line, stepName, slot).Select(item => (item.ItemId, item.Missing));

    private static bool CraftsOneByOne(string stepName) => stepName == "Zodiac";

    private StepAction CraftOneByOneAction(string label, RelicLine line, string stepName, int slot) => CraftAllAction(label, () =>
    {
        InvalidateOwnedCountCache();
        return [.. CraftItems(line, stepName, slot)];
    });

    private static StepAction ArtisanListAction(string label, string step, int craftSlot)
    {
        var started = false;
        return new(
            label,
            () =>
            {
                started = ArtisanIpc.TryStartRelicToolList(step, craftSlot, out var error);
                return started ? null : error ?? RelicsStrings.ArtisanDidntStartTheList;
            },
            ArtisanIpc.IsCrafting,
            () => started && !ArtisanIpc.IsListHalted(),
            () => { },
            null,
            () => ArtisanIpc.IsListHalted() ? Resources.Integrations.IntegrationsStrings.ArtisanPausedTheList : null,
            Waits: ArtisanIpc.WaitReason);
    }

    private StepAction WithCraftPrep(StepAction list, Func<IEnumerable<(uint ItemId, int Missing)>> targets, Job preferred) =>
        StepRunner.Wrap(() => Environment.TickCount64, list, runner =>
        {
            var materials = CraftMaterials(targets(), preferred);
            var missing = MissingForCraft(materials);
            var actions = FetchActions(materials);
            if (missing.Count > 0)
            {
                var needed = Loc.Format(RelicsStrings.CraftNeedsFirst, string.Join(", ", missing));
                if (actions.Count == 0)
                {
                    return needed;
                }

                actions.Add(list with { Start = () => needed });
            }
            else
            {
                actions.Add(list);
            }

            runner.Start("craft", actions, []);
            return null;
        });

    private List<StepAction> FetchActions(IReadOnlyList<CraftPlan.Material> materials)
    {
        List<StepAction> actions = [];
        var held = materials.Where(material => material.Source == CraftPlan.ESource.Retainers).ToList();
        if (held.Count > 0)
        {
            actions.Add(RestockAction([.. held.Select(MaterialText)], () => [.. held.Select(material => new Runner.Retainers.RetainerRequest(material.ItemId, false, (uint)material.Total))]));
        }

        var sold = materials.Where(material => material.Source == CraftPlan.ESource.Vendor).ToList();
        if (sold.Count > 0)
        {
            actions.Add(KnightshopperAction(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", sold.Select(MaterialText)), KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Gil)),
                KnightshopperCurrency.Gil,
                () => [.. sold.Select(material => (material.ItemId, (uint)material.Total))],
                () => sold.All(material => GetOnCharacterItemCount(material.ItemId) >= material.Total)));
        }

        actions.AddRange(GatherActions([.. materials.Where(material => material.Source == CraftPlan.ESource.Gathering).Select(material =>
            new GatherTarget(material.ItemId, (uint)material.Amount, MaterialText(material), () => GetOnCharacterItemCount(material.ItemId) >= material.Total))]));

        foreach (var material in materials.Where(material => material.Source == CraftPlan.ESource.Fishing))
        {
            actions.Add(FishAction(material.ItemId, (uint)material.Amount, MaterialText(material), () => GetOnCharacterItemCount(material.ItemId) >= material.Total));
        }

        var aged = materials.Where(material => material.Source == CraftPlan.ESource.Desynthesis).ToList();
        if (aged.Count > 0)
        {
            actions.Add(DesynthAction(aged));
        }

        return actions;
    }

    private const uint DesynthesisUnlock = 95; // GeneralAction 5
    private const int DesynthesisLevel = 30;
    private const long FetchGraceMs = 40_000;
    private static readonly Lazy<HashSet<uint>> Fish = new(() => [.. Svc.Data.GetExcelSheet<FishParameter>().Select(row => row.Item.RowId).Where(item => item != 0)]);

    private sealed record CraftTarget(uint Item, bool Hq, int Total)
    {
        public int Missing => Math.Max(0, Total - Held(Item, Hq));

        public static int Held(uint item, bool hq) => (int)(hq ? GetOnCharacterHqCount(item) : GetOnCharacterItemCount(item));
    }

    private unsafe bool CanDesynthesizeFor(uint part)
    {
        if (!AgedParts.Sources.TryGetValue(part, out var aged) || !UIState.Instance()->IsUnlockLinkUnlocked(DesynthesisUnlock))
        {
            return false;
        }

        var job = (Job)(Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(aged)?.ClassJobRepair.RowId ?? 0);
        return JobLevel(job) >= DesynthesisLevel
               && (GetOnCharacterItemCount(aged) > 0 || (config.AgedPartsGil >= AgedParts.Price && KnightshopperIpc.IsReady && SoldForGil(aged)));
    }

    private int agedGilSpent;

    private StepAction DesynthAction(IReadOnlyList<CraftPlan.Material> parts)
    {
        DesynthPart[] wanted = [.. parts.Select(part => new DesynthPart(AgedParts.Sources[part.ItemId], part.ItemId, part.Total))];
        int Missing(DesynthPart part) => Math.Max(0, part.Wanted - (int)GetOnCharacterItemCount(part.Part));
        bool Done() => wanted.All(part => Missing(part) == 0);
        var rounds = 0;

        (List<StepAction> Actions, List<ManualStep> Manual) Plan()
        {
            rounds++;
            DesynthPart[] open = [.. wanted.Where(part => Missing(part) > 0)];
            if (open.Any(part => GetOnCharacterItemCount(part.Aged) > 0))
            {
                return ([DesynthesizeAction(open)], []);
            }

            var buy = AgedParts.Purchases([.. open.Select(part => (part.Aged, Missing(part)))], config.AgedPartsGil - agedGilSpent);
            if (buy.Count == 0)
            {
                return ([], [Loc.Format(RelicsStrings.AgedPartsLimit, config.AgedPartsGil, string.Join(", ", open.Select(part => $"{Missing(part):N0} × {ItemDisplayNames.Resolve(part.Part)}")))]);
            }

            (uint ItemId, uint Quantity)[] targets = [.. buy.Select(entry => (entry.Key, GetOnCharacterItemCount(entry.Key) + (uint)entry.Value))];
            return ([KnightshopperAction(
                Loc.Format(RelicsStrings.RunnerBuy, string.Join(", ", buy.Select(entry => $"{entry.Value:N0} × {ItemDisplayNames.Resolve(entry.Key)}")), KnightshopperIpc.CurrencyLabel(KnightshopperCurrency.Gil)),
                KnightshopperCurrency.Gil,
                () => targets,
                () => targets.All(target => GetOnCharacterItemCount(target.ItemId) >= target.Quantity)) with
            {
                Finished = () => agedGilSpent += buy.Values.Sum() * AgedParts.Price,
            }], []);
        }

        return RunAction(
            Loc.Format(RelicsStrings.RunnerDesynth, string.Join(", ", parts.Select(MaterialText))),
            () => new ProgressLoop(() => Environment.TickCount64, Done, () => rounds, Plan),
            Done,
            LoopOutcome,
            loop => loop.CurrentLabel);
    }

    private static StepAction DesynthesizeAction(DesynthPart[] parts) => RunAction(
        Loc.Format(RelicsStrings.RunnerDesynth, string.Join(", ", parts.Select(part => ItemDisplayNames.Resolve(part.Part)))),
        () => new DesynthRun(new GameDesynthWorld(item => (int)GetOnCharacterItemCount(item)), () => Environment.TickCount64, parts),
        () => !parts.Any(part => GetOnCharacterItemCount(part.Aged) > 0 && GetOnCharacterItemCount(part.Part) < part.Wanted),
        run => run.Failure == DesynthFailure.None ? null : RelicsStrings.DesynthFailed);

    private StepAction CraftAllAction(string label, Func<IReadOnlyList<(uint Item, bool Hq, int Short)>> items)
    {
        CraftTarget[] targets = [];
        CraftTurns turns = new();
        var rounds = 0;

        (List<StepAction> Actions, List<ManualStep> Manual) Plan()
        {
            rounds++;
            var open = targets.Where(target => target.Missing > 0).ToList();
            var job = (Job)Svc.PlayerState.ClassJob.RowId;
            CraftPlan.Result FromBags(uint item, int amount) => CraftPlan.Make([(item, amount)], job,
                new(id => (int)GetOnCharacterItemCount(id), KnownRecipes, JobLevel, _ => 0, _ => false, _ => false, _ => false, _ => false));

            while (turns.Next([.. open.Select(target => new CraftWant(target.Item, target.Hq, target.Missing))], (item, amount) => FromBags(item, amount).Materials.Count == 0) is { } turn)
            {
                if (!turn.Fetch)
                {
                    StepAction[] steps = [.. FromBags(turn.Item, turn.Amount).Crafts.Select(CraftRecipeAction)];
                    return ([.. new[] { DismountAction() }.Concat(steps).Append(LeaveCraftingAction(steps[^1].Label)).Select(Tolerant)], []);
                }

                if (FetchActions(CraftMaterials([(turn.Item, turn.Amount)], job)) is { Count: > 0 } fetch)
                {
                    return ([.. fetch.Select(Tolerant)], []);
                }
            }

            var materials = CraftMaterials(open.Select(target => (target.Item, target.Missing)), job);
            var missing = MissingForCraft(materials.Select(material => material with { Source = CraftPlan.ESource.Missing }));
            List<ManualStep> manual = [missing.Count > 0 ? Loc.Format(RelicsStrings.CraftStillNeeds, string.Join(", ", missing)) : RelicsStrings.CraftNeedsHighQuality];
            if (IsAway && materials.Any(material => material.Source == CraftPlan.ESource.Retainers
                || (material.Source == CraftPlan.ESource.Gathering && NodeTimes.NeedsHomeWorld(Svc.Data.Excel, material.ItemId))))
            {
                manual.Add(Loc.Format(RelicsStrings.GatherNeedsHome, WorldName(HomeWorld)));
            }

            if (materials.Any(material => material.Source == CraftPlan.ESource.Fishing) && FishBatch.BagsLow(GameBagWorld.EmptySlots))
            {
                manual.Add(RelicsStrings.BagsFullStopped);
            }

            return ([], manual);
        }

        return RunAction(
            label,
            () =>
            {
                targets = [.. items().Select(item => new CraftTarget(item.Item, item.Hq, CraftTarget.Held(item.Item, item.Hq) + item.Short))];
                turns = new();
                return new ProgressLoop(() => Environment.TickCount64, () => targets.All(target => target.Missing == 0), () => rounds, Plan);
            },
            () => targets.Length > 0 && targets.All(target => target.Missing == 0),
            LoopOutcome,
            loop => loop.CurrentLabel is { } now ? loop.CurrentStatus is { } status ? $"{now}: {status}" : now : null);
    }

    private static StepAction DismountAction() => RetryAction(
        RelicsStrings.RunnerDismount,
        () =>
        {
            new GameDesynthWorld(_ => 0).Dismount();
            return true;
        },
        () => !Svc.Condition[ConditionFlag.Mounted],
        string.Empty) with
    {
        Quiet = true,
    };

    // Artisan can leave the crafting log open, and no trip starts from there.
    private static unsafe StepAction LeaveCraftingAction(string label) => RetryAction(
        label,
        () =>
        {
            if (GenericHelpers.TryGetAddonByName<AtkUnitBase>("RecipeNote", out var window) && GenericHelpers.IsAddonReady(window))
            {
                Callback.Fire(window, true, -1);
            }

            return true;
        },
        () => !Svc.Condition[ConditionFlag.Crafting] && !Svc.Condition[ConditionFlag.PreparingToCraft],
        string.Empty) with
    {
        Quiet = true,
    };

    private static StepAction CraftRecipeAction(CraftPlan.Step step)
    {
        int? before = null;
        return new(
            Loc.Format(RelicsStrings.RunnerCraft, $"{step.Runs * step.Yield:N0} × {ItemDisplayNames.Resolve(step.ItemId)}"),
            () =>
            {
                before = (int)GetOnCharacterItemCount(step.ItemId);
                return ArtisanIpc.TryCraft(step.RecipeId, step.Runs, out var error) ? null : error;
            },
            ArtisanIpc.IsCrafting,
            () => before is { } held && GetOnCharacterItemCount(step.ItemId) >= held + (step.Runs * step.Yield) && !ArtisanIpc.IsBusy(),
            ArtisanIpc.StopOurs,
            Waits: ArtisanIpc.WaitReason);
    }

    // One material that can't be had must not keep the others from being fetched and crafted.
    private static StepAction Tolerant(StepAction action)
    {
        var (started, sawBusy, over) = (0L, false, false);
        return action with
        {
            Start = () =>
            {
                (started, sawBusy, over) = (Environment.TickCount64, false, false);
                if (action.Start() is { } error)
                {
                    RunnerLog($"Skipped: {action.Label}: {error}");
                    over = true;
                }

                return null;
            },
            IsBusy = () =>
            {
                if (over)
                {
                    return false;
                }

                if (action.IsBusy())
                {
                    sawBusy = true;
                    return true;
                }

                if (action.IsDone())
                {
                    return false;
                }

                if (!sawBusy && Environment.TickCount64 - started < FetchGraceMs)
                {
                    return true;
                }

                over = true;
                RunnerLog($"Skipped: {action.Label}: {action.WhyUnfinished?.Invoke()}");
                action.Cancel();
                return false;
            },
            IsDone = () => over || action.IsDone(),
            WhyUnfinished = null,
            DrivesItself = true,
        };
    }

    private const uint MeldingUnlock = 11;

    // The game asks for any crafter at the weapon's level (IDA 0x141050E80, game 2026.11.25).
    private static unsafe bool CanMeld(uint weapon) =>
        UIState.Instance()->IsUnlockLinkUnlocked(MeldingUnlock)
        && Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(weapon) is { } item
        && Enumerable.Range((int)Job.CRP, 8).Any(job => JobLevel((Job)job) >= item.LevelEquip);
}

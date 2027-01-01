using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const ImGuiTableFlags ShoppingTableFlags =
        ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg;

    private string materialFilter = string.Empty;
    private readonly Dictionary<string, List<ShoppingMaterialRow>> cachedShoppingMaterials = [];
    private readonly Dictionary<string, int> cachedArmorShort = [];
    private readonly Dictionary<string, int> cachedLineShort = [];
    private int cachedShoppingGeneration;
    private long cachedShoppingOwnedStamp;

    private void DrawTrackerTab()
    {
        trackerTabVisible = true;
        RefreshCollectIfStale();
        var selection = MaterialsSelection();
        DrawListPane("##material_scopes", () => DrawMaterialsList(selection));
        using var detail = ImRaii.Child("##material_detail", new(0, -1), false);
        if (detail)
        {
            DrawMaterialsPage(selection);
        }
    }

    private RelicLineStatus StatusOf(RelicLine line) => GetStatuses().First(status => status.Line == line);

    public void OnLanguageChanged() => InvalidateShoppingCache();

    private void InvalidateShoppingCache()
    {
        cachedShoppingMaterials.Clear();
        cachedArmorShort.Clear();
        cachedLineShort.Clear();
        cachedShoppingGeneration = 0;
        cachedShoppingOwnedStamp = 0;
    }

    private List<ShoppingMaterialRow> MaterialsFor(RelicLine line, Func<uint, uint> ownedLookup)
    {
        RefreshShoppingCache();
        if (!cachedShoppingMaterials.TryGetValue(line.CollectType, out var materials))
        {
            cachedShoppingMaterials[line.CollectType] = materials = data.Expansions.TryGetValue(line.Expansion, out var sheet)
                ? MergeByMaterial([.. ShoppingListBuilder.Build(sheet, StatusOf(line), GetOwnership(), ownedLookup, data.MaterialSources,
                    config.LucisFirstJob, IsQuestDone, UsedToward), .. NovusMateriaRows(line, Enumerable.Range(0, line.Jobs), ownedLookup)])
                    .ConvertAll(row => WithTraded(line, row, ownedLookup))
                : [];
        }

        return materials;
    }

    private ShoppingMaterialRow WithTraded(RelicLine line, ShoppingMaterialRow row, Func<uint, uint> ownedLookup) =>
        row.Obtain is "fish" or "gather" && row.ForSteps.SelectMany(step => Enumerable.Range(0, line.JobList.Count).Select(slot => ExchangeCount(line, step, slot, [row.ItemId], ownedLookup)))
            .FirstOrDefault(count => count is not null) is { } count
            ? row with { Need = count.Need, OwnedInventory = count.Inventory, OwnedQuestCredit = count.Credit }
            : row;

    private void RefreshShoppingCache()
    {
        long ownedStamp = OwnedCountRefreshStamp();
        if (cachedShoppingGeneration != cacheGeneration || cachedShoppingOwnedStamp != ownedStamp)
        {
            cachedShoppingMaterials.Clear();
            cachedArmorShort.Clear();
            cachedLineShort.Clear();
            cachedShoppingGeneration = cacheGeneration;
            cachedShoppingOwnedStamp = ownedStamp;
        }
    }

    private static string? PurchaseSummary(ShoppingMaterialRow row) =>
        row.Purchase is not { Unit: > 0 } purchase ? null
        : row.Short > 0 ? Loc.Format(MaterialsStrings.CostEachForRest, purchase.Unit, GameText.Name(purchase.Currency), purchase.Unit * row.Short)
        : Loc.Format(MaterialsStrings.CostEach, purchase.Unit, GameText.Name(purchase.Currency));

    private void DrawQuestRewardsSubsection(string configKey, IReadOnlyList<ShoppingQuestRewardRow> rewards)
    {
        var ownedCount = rewards.Count(row => row.Owned > 0);
        var badge = ownedCount > 0
            ? Loc.Format(MaterialsStrings.RewardsInInventory, ownedCount, rewards.Count)
            : Loc.Format(rewards.Count == 1 ? MaterialsStrings.OneReward : MaterialsStrings.CountRewards, rewards.Count);
        DrawQuestRewardsSection(
            configKey,
            rewards,
            Loc.Format(MaterialsStrings.PrefarmedQuestRewards, badge) + $"###{configKey}",
            MaterialsStrings.RewardsYouHaveCountTowardUpgrades,
            ShoppingTableFlags,
            ownedColumnWidth: 64,
            showResolvedTooltip: true);
    }

    private static string JobCount(int count) => Loc.Format(count == 1 ? MaterialsStrings.OneJob : MaterialsStrings.CountJobs, count);

    private bool DrawCollapsingSection(string configKey, string header, bool defaultOpen)
    {
        var isOpen = config.ExpandedMaterialSections.TryGetValue(configKey, out var saved) ? saved : defaultOpen;
        var nodeOpen = Widgets.FoldSection(header, isOpen);
        if (nodeOpen != isOpen)
        {
            config.ExpandedMaterialSections[configKey] = nodeOpen;
            config.OnSettingChanged();
        }

        return nodeOpen;
    }

    private static List<ShoppingMaterialRow> MergeByMaterial(IReadOnlyList<ShoppingMaterialRow> rows)
    {
        List<ShoppingMaterialRow> merged = [];
        foreach (var group in rows
            .GroupBy(row => (row.ItemId, row.OneTime))
            .OrderBy(group => group.Min(row => row.StepOrder)))
        {
            var first = group.First();
            if (!group.Skip(1).Any())
            {
                merged.Add(first);
                continue;
            }

            merged.Add(first with
            {
                StepOrder = group.Min(row => row.StepOrder),
                Need = (uint)group.Sum(row => row.Need),
                OwnedQuestCredit = (uint)group.Sum(row => row.OwnedQuestCredit),
                Purchase = group.Select(row => row.Purchase).FirstOrDefault(purchase => purchase is not null),
                ForSteps = [.. group.OrderBy(row => row.StepOrder).SelectMany(row => row.ForSteps).Distinct(StringComparer.OrdinalIgnoreCase)],
            });
        }

        return merged;
    }

    private void DrawLucisFirstJobPicker(RelicLine line)
    {
        if (!LucisToolShortcut.Applies(line))
        {
            return;
        }

        var ownership = GetOwnership();
        var jobs = line.JobList;
        var categories = LucisToolShortcut.CategoryNames
            .Select(category => (Category: category, Unfinished: LucisToolShortcut.UnfinishedSlots(line, ownership, category)))
            .Where(entry => entry.Unfinished.Count >= 2 && !LucisToolShortcut.IsCategoryUnlocked(line, ownership, entry.Category))
            .ToArray();
        if (categories.Length == 0)
        {
            return;
        }

        var help = (GatherChillIpc.IsInstalled ? MaterialsStrings.OnlyJobLucisToProviders : MaterialsStrings.OnlyJobLucisToKnightshopper)
            + Loc.Format(MaterialsStrings.OnceLucisToolSalvagerSellsOthers, LucisToolShortcut.SalvagerGil);
        Widgets.Section(MaterialsStrings.FirstLucisTool);
        foreach (var (category, unfinished) in categories)
        {
            var first = LucisToolShortcut.FirstSlot(line, ownership, category, config.LucisFirstJob.GetValueOrDefault(category));
            Widgets.ComboRow(category == "crafter" ? MaterialsStrings.Crafter : MaterialsStrings.Gatherer,
                first >= 0 && first < jobs.Count ? GameText.Job(jobs[first]) : "-",
                () =>
                {
                    foreach (var slot in unfinished.Where(slot => slot < jobs.Count))
                    {
                        if (ImGui.Selectable(GameText.Job(jobs[slot]) + "##" + jobs[slot], slot == first))
                        {
                            config.LucisFirstJob[category] = jobs[slot].ToString();
                            config.OnSettingChanged();
                            InvalidateShoppingCache();
                        }
                    }
                }, help);
        }
    }

    private List<ShoppingQuestRewardRow> GetPrefarmRewards(RelicLineStatus status, Func<uint, uint> ownedLookup)
    {
        var line = status.Line;
        if (!data.Expansions.TryGetValue(line.Expansion, out var sheet))
        {
            return [];
        }

        var questRewards = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
        var ownership = GetOwnership();
        var isTools = ExpansionNames.IsTools(line.Expansion);
        var skipped = LucisToolShortcut.SkippedSlots(line, ownership, config.LucisFirstJob);
        List<ShoppingQuestRewardRow> rewards = [];
        HashSet<uint> seen = [];
        foreach (var tier in UnfinishedTiers(status))
        {
            foreach (var reward in ShoppingListBuilder.GetQuestRewards(line.StepName(tier), questRewards, ownedLookup))
            {
                if (isTools
                    && !Enumerable.Range(0, line.Jobs).Any(slot =>
                        ShoppingListBuilder.ToolMaterialAppliesToSlot(questRewards.Products[reward.ItemId].Jobs, slot, stepHasFisherSection: true)
                        && !skipped.Contains(slot)
                        && !ownership.IsStepDoneOrManual(line, slot, tier)))
                {
                    continue;
                }

                if (seen.Add(reward.ItemId))
                {
                    rewards.Add(reward);
                }
            }
        }

        return rewards;
    }

    private static IEnumerable<int> UnfinishedTiers(RelicLineStatus status) =>
        Enumerable.Range(0, status.TierCount).Where(tier => status.Line.Jobs > status.ReachedPerStep[tier]);
}

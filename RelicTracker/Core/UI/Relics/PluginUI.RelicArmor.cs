using Dalamud.Interface.Utility;
using ECommons.ExcelServices;
using Genesis;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private static string[] ArmorRoleLabels =>
        [RelicsStrings.Fending, RelicsStrings.Maiming, RelicsStrings.Striking, RelicsStrings.Aiming, RelicsStrings.Scouting, RelicsStrings.Healing, RelicsStrings.Casting];

    private void DrawRelicArmorStatusChips()
    {
        ImGui.Spacing();
        if (!ArmorAutoTracked)
        {
            DrawStatusChip(RelicsStrings.SavedProgress, StatusChipKind.Muted);
            ImGui.SameLine();
            ImGui.TextWrapped(RelicsStrings.EnableMogVaultOrLinkFfxivCollectInSetupToUpdateYourProgress);
        }
    }

    private (ArmorLine Line, ulong Character)? armorSelection;
    private int armorSetIndex;

    private (string Set, int Tier, int Piece)? pendingArmorFocus;
    private int? inspectedArmorTier;
    private int? armorGroup;
    private bool showOwnedArmorPieces;
    private readonly Dictionary<ArmorSet, Job[]> jobArmorGroups = [];

    private string ArmorPieceCostLabel(ArmorLine line, ArmorTier tier, int pieceIndex)
    {
        if (!data.ArmorCosts.TryGetValue(line.Expansion, out var costs))
        {
            return string.Empty;
        }

        List<string> labels = [];
        foreach (var cost in costs)
        {
            uint quantity = cost.SlotPrices[pieceIndex % ArmorCostCalculator.PiecesPerSet];
            if (cost.CollectType == tier.CollectType && quantity > 0)
            {
                labels.Add($"{quantity:N0} {ItemDisplayNames.Resolve(cost.CurrencyId, cost.Currency)}");
            }
        }

        return string.Join(" · ", labels);
    }

    private void DrawArmorUpgradeDetail(ArmorLine armor, RelicOwnership ownership)
    {
        var sets = armor.Sets.Where(set => set.Tiers.Count > 0).ToArray();
        if (sets.Length == 0)
        {
            ImGui.TextUnformatted(RelicsStrings.NoArmorSetsAvailable);
            return;
        }

        var key = (armor, CharacterScope.CurrentContentId);
        if (armorSelection != key)
        {
            armorSelection = key;
            showOwnedArmorPieces = false;
            armorSetIndex = Math.Max(0, Array.FindIndex(sets, set =>
                FirstIncompleteArmorTier(set, ownership, DefaultArmorGroup(set)) < set.Tiers.Count));
            armorGroup = DefaultArmorGroup(sets[armorSetIndex]);
            inspectedArmorTier = null;
            if (pendingArmorFocus is { } focus
                && Array.FindIndex(sets, candidate => candidate.Name == focus.Set) is var focusSet and >= 0)
            {
                armorSetIndex = focusSet;
                armorGroup = focus.Piece / ArmorCostCalculator.PiecesPerSet;
                inspectedArmorTier = focus.Tier;
            }

            pendingArmorFocus = null;
        }

        ImGui.SetNextItemWidth(Math.Min(190f * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().X));
        using (var picker = ImRaii.Combo("##ArmorSet", GameText.Name(sets[armorSetIndex].Name)))
        {
            if (picker)
            {
                for (int index = 0; index < sets.Length; index++)
                {
                    if (ImGui.Selectable(GameText.Name(sets[index].Name) + "##" + index, armorSetIndex == index))
                    {
                        bool changedGroupType = IsJobArmorSet(sets[index]) != IsJobArmorSet(sets[armorSetIndex]);
                        armorSetIndex = index;
                        if (changedGroupType)
                        {
                            armorGroup = DefaultArmorGroup(sets[index]);
                        }
                        inspectedArmorTier = null;
                    }
                }
            }
        }

        var set = sets[armorSetIndex];
        var groups = ArmorGroups(set);
        ImGui.SameLine();
        Widgets.Check(RelicsStrings.ShowOwned, ref showOwnedArmorPieces);

        using var setScope = ImRaii.PushId(set.Name);
        int selected = DrawArmorGroupTierTable(set, groups,
            inspectedArmorTier ?? Math.Min(FirstIncompleteArmorTier(set, ownership, armorGroup), set.Tiers.Count - 1), ownership);
        inspectedArmorTier = selected == Math.Min(FirstIncompleteArmorTier(set, ownership, armorGroup), set.Tiers.Count - 1) ? null : selected;
        var tier = set.Tiers[selected];
        using var pane = ImRaii.Child($"##ArmorUpgrade_{tier.CollectType}_{armorGroup}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        using (Widgets.Card())
        {
            DrawRelicChecklist(ChecklistLine.Parse(catalog.StepChecklist(armor.LineName, tier.CollectType)));
            if (ArmorAutoTracked)
            {
                DrawArmorPieceTasks(armor, set, tier, ownership, groups);
                DrawArmorRunner(armor, set, selected, ownership);
            }
            else
            {
                ImGui.TextWrapped(RelicsStrings.EnableMogVaultOrLinkFfxivCollectInSetupToSeeWhichPiecesYouOwn);
            }
        }

        DrawUpgradeQuestDetails(catalog.StepNote(armor.LineName, string.Empty));
    }

    private void DrawArmorPieceTasks(
        ArmorLine armor, ArmorSet set, ArmorTier tier, RelicOwnership ownership, IReadOnlyList<string> groups)
    {
        var (start, count) = ArmorGroupRange(tier, armorGroup);
        Widgets.Section(showOwnedArmorPieces ? RelicsStrings.Pieces : RelicsStrings.MissingPieces);
        var exchangeTier = set.Name == ArmorCostCalculator.PhantomVisionSet && tier.Label is "+1" or "+2"
            ? armor.Sets.FirstOrDefault(candidate => candidate.Name == ArmorCostCalculator.ArcanautsSet)?
                .Tiers.FirstOrDefault(candidate => candidate.Label == tier.Label)
            : null;

        bool drewPiece = false;
        int previousRole = -1;
        for (int index = start; index < start + count; index++)
        {
            bool owned = ownership.IsArmorPieceOwned(tier.CollectType, index);
            if (owned && !showOwnedArmorPieces)
            {
                continue;
            }

            int role = index / ArmorCostCalculator.PiecesPerSet;
            if (armorGroup is null && role != previousRole)
            {
                if (previousRole >= 0)
                {
                    ImGui.Spacing();
                }

                ImGui.TextColored(HeaderColor, role < groups.Count ? groups[role] : Loc.Format(RelicsStrings.SetNumber, role + 1));
                previousRole = role;
            }

            drewPiece = true;
            uint itemId = index < tier.PieceIds.Count ? tier.PieceIds[index] : 0;
            string name = ItemDisplayNames.Resolve(itemId, $"Piece {index % ArmorCostCalculator.PiecesPerSet + 1}");
            string cost = ArmorPieceCostLabel(armor, tier, index);
            using var id = ImRaii.PushId(index);
            uint exchangeId = !owned && index < (exchangeTier?.PieceIds.Count ?? 0) ? exchangeTier!.PieceIds[index] : 0;
            string exchange = exchangeId == 0 ? string.Empty
                : Loc.Format(RelicsStrings.OrExchangeItemAtTheNorthHornArmorer, ItemDisplayNames.Resolve(exchangeId, RelicsStrings.TheMatchingArcanautsPiece));
            DrawItemRow(itemId, name, owned ? RelicsStrings.Owned : RelicsStrings.Missing, owned,
                owned ? string.Empty : string.Join("\n", new[] { cost, exchange }.Where(part => part.Length > 0)));
        }

        if (!drewPiece)
        {
            ImGui.TextUnformatted(RelicsStrings.EveryPieceInThisSelectionIsOwned);
        }
    }

    private static (int Start, int Count) ArmorGroupRange(ArmorTier tier, int? role)
    {
        if (role is not { } index)
        {
            return (0, tier.Pieces);
        }

        int start = index * ArmorCostCalculator.PiecesPerSet;
        return (start, Math.Clamp(tier.Pieces - start, 0, ArmorCostCalculator.PiecesPerSet));
    }

    private static (int Owned, int Total) ArmorGroupProgress(ArmorTier tier, RelicOwnership ownership, int? role)
    {
        var (start, count) = ArmorGroupRange(tier, role);
        int owned = role is null ? ownership.OwnedPieceCount(tier.CollectType, tier.Pieces)
            : Enumerable.Range(start, count).Count(index => ownership.IsArmorPieceOwned(tier.CollectType, index));
        return (owned, count);
    }

    private static int FirstIncompleteArmorTier(ArmorSet set, RelicOwnership ownership, int? role)
    {
        int index = set.Tiers.FindIndex(tier =>
        {
            var (owned, total) = ArmorGroupProgress(tier, ownership, role);
            return owned < total;
        });
        return index < 0 ? set.Tiers.Count : index;
    }

    private static bool IsJobArmorSet(ArmorSet set) => set.Name == "Eurekan";

    private static int? DefaultArmorGroup(ArmorSet set)
    {
        int index = set.Tiers[0].PieceIds.Chunk(ArmorCostCalculator.PiecesPerSet).ToList()
            .FindIndex(pieces => PlayerJob.ForItem(pieces[0]).Contains(PlayerJob.Current));
        return index >= 0 ? index : null;
    }

    private string[] ArmorGroups(ArmorSet set)
    {
        if (!IsJobArmorSet(set))
        {
            return ArmorRoleLabels;
        }
        if (!jobArmorGroups.TryGetValue(set, out var jobs))
        {
            jobArmorGroups[set] = jobs = [.. set.Tiers[0].PieceIds.Chunk(ArmorCostCalculator.PiecesPerSet).Select(pieces => PlayerJob.ForItem(pieces[0]).FirstOrDefault())];
        }
        return [.. jobs.Select((job, index) => job == default ? $"Job set {index + 1}" : GameText.Job(job))];
    }
}

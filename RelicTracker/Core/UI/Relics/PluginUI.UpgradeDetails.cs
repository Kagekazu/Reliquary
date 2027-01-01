using ECommons.ExcelServices;
using Genesis;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private void DrawWeaponUpgradeDetail(
        RelicLine weapon, IReadOnlyList<Job> jobs, Job job, int slot, RelicOwnership ownership)
    {
        int tierCount = VisibleTierCount(weapon);
        if (slot < 0 || tierCount == 0)
        {
            ImGui.TextUnformatted(RelicsStrings.NoUpgradesAvailable);
            return;
        }

        var key = (weapon.CollectType, job, CharacterScope.CurrentContentId);
        if (inspectedRelic != key)
        {
            inspectedRelic = key;
            inspectedTier = null;
        }

        int next = CurrentStepTier(weapon, slot, ownership);
        int selected = Math.Clamp(inspectedTier ?? next, 0, tierCount - 1);
        using var series = ImRaii.PushId(weapon.CollectType);
        var picked = config.DetailJob;
        selected = DrawJobStageTable(weapon, jobs, slot, selected, ownership);
        if (config.DetailJob != picked)
        {
            return;
        }

        inspectedTier = selected == Math.Min(next, tierCount - 1) ? null : selected;
        string stepName = weapon.StepName(selected);
        bool stageComplete = ownership.IsStepDoneOrManual(weapon, slot, selected);
        using var pane = ImRaii.Child($"##WeaponUpgrade_{job}_{selected}", new(0, -1), false);
        if (!pane)
        {
            return;
        }

        using (Widgets.Card(Loc.Format(RelicsStrings.StageOfJob, selected + 1, tierCount, GameText.Name(stepName), GameText.Job(job))))
        {
            DrawStage(weapon, slot, selected, next, ownership);
            if (!stageComplete)
            {
                DrawZodiacProgress(weapon, stepName, slot);
                if (weapon.CollectType == "Phantom Weapons")
                {
                    DrawPhantomWeaponPlan(weapon, stepName, slot, selected, ownership);
                }
                else
                {
                    DrawUpgradePlan(weapon, stepName, slot);
                }
            }
        }

        DrawUpgradeQuestDetails(NoteForDiscipline(catalog.StepNote(weapon.CollectType, QuestDetailsStep(weapon, stepName)), slot));
    }

    private static readonly uint[] Arcanites =
    [
        47750, // Arcanite
        46850, // Waxing Arcanite
        50058, // Waning Arcanite
        50977, // Ecliptic Arcanite
    ];

    private void DrawPhantomWeaponPlan(RelicLine weapon, string stepName, int slot, int tier, RelicOwnership ownership)
    {
        var checklist = ChecklistLine.Parse(catalog.StepChecklist(weapon.CollectType, stepName));
        if (stepName == "Occultum")
        {
            DrawRelicChecklist(checklist);
            return;
        }

        var items = GetStepItems(weapon, stepName, slot).ToArray();
        var unlockItems = items.Where(item => item.OneTime).ToArray();
        var upgradeItems = items.Where(item => !item.OneTime).ToArray();
        bool inventoryReady = MogVaultIpc.IsReady;
        if (!inventoryReady && items.Length > 0)
        {
            ImGui.TextWrapped(RelicsStrings.MogVaultIsOffCountsOnlyIncludeItemsOnThisCharacter);
        }

        if (!IsStepUnlockedOnAnyJob(weapon, stepName))
        {
            Widgets.Section(RelicsStrings.UnlockOnce);
            foreach (var objective in checklist.Where(line => line.Kind == ChecklistKind.Once))
            {
                ImGui.TextWrapped(objective.Text);
            }
            DrawUpgradeItemTasks(unlockItems, inventoryReady);
            if (unlockItems.Any(item => item.Obtain == "craft" && item.Owned < item.Need))
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }

        if (stepName == "Umbrae" && IsQuestAccepted(PhantomProgress.AetherQuest) && PhantomProgress.Aether() is { } aether)
        {
            Widgets.Section(RelicsStrings.ZodiacProgressHeader);
            ImGui.TextWrapped(Loc.Format(RelicsStrings.PhantomAether, aether[0], PhantomProgress.FullAether, aether[1], aether[2], aether[3]));
        }

        if (upgradeItems.Length > 0)
        {
            Widgets.Section(RelicsStrings.GetMaterials);
            DrawUpgradeItemTasks(upgradeItems, inventoryReady);
        }

        Widgets.Section(RelicsStrings.TurnIn);
        var arcanite = upgradeItems.FirstOrDefault(item => Arcanites.Contains(item.ItemId)).Name ?? RelicsStrings.Arcanite;
        if (tier == 0)
        {
            ImGui.TextWrapped(Loc.Format(RelicsStrings.BringItemToDodokkuli, arcanite));
        }
        else
        {
            ImGui.TextWrapped(Loc.Format(RelicsStrings.BringItemAndWeaponToDodokkuli, arcanite, GameText.Name(weapon.StepName(tier - 1))));
            if (!ownership.IsStepDoneOrManual(weapon, slot, tier - 1))
            {
                ImGui.TextColored(MutedColor, RelicsStrings.ThePreviousUpgradeIsStillIncomplete);
            }
        }
    }

    private void DrawUpgradePlan(RelicLine weapon, string stepName, int slot)
    {
        StepItem[] items = [.. GetStepItems(weapon, stepName, slot), .. StageMateria(weapon, stepName, slot)];
        bool zodiacStart = weapon.CollectType == "A Relic Reborn" && stepName == "Relic";
        ChecklistLine[] checklist = zodiacStart
            ? ZodiacQuestChecklist(items).ToArray()
            : ChecklistLine.Parse(NoteForDiscipline(catalog.StepChecklist(weapon.CollectType, stepName), slot));
        bool inventoryReady = MogVaultIpc.IsReady;
        if (!inventoryReady && items.Length > 0)
        {
            ImGui.TextWrapped(RelicsStrings.MogVaultIsOffCountsOnlyIncludeItemsOnThisCharacter);
        }

        var unlockItems = items.Where(item => item.OneTime).ToArray();
        bool showUnlock = !IsStepUnlockedOnAnyJob(weapon, stepName)
            && (unlockItems.Length > 0 || checklist.Any(line => line.Kind == ChecklistKind.Once));
        bool unlockHasCrafts = showUnlock && unlockItems.Any(item => item.Obtain == "craft");
        if (showUnlock)
        {
            Widgets.Section(RelicsStrings.UnlockOnce);
            foreach (var objective in checklist.Where(line => line.Kind == ChecklistKind.Once))
            {
                ImGui.TextWrapped(objective.Text);
            }
            DrawUpgradeItemTasks(unlockItems, inventoryReady);
            if (unlockHasCrafts)
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }

        var objectives = checklist.Where(line => line.Kind != ChecklistKind.Once).ToArray();
        bool endsWithTurnIn = objectives.Length > 1 && objectives[^1].Kind == ChecklistKind.TurnIn;
        DrawLucisSalvagerHint(weapon, slot);

        if (data.Expansions.TryGetValue(weapon.Expansion, out var sheet))
        {
            var rewardIndex = ShoppingListBuilder.BuildQuestRewardIndex(sheet);
            DrawStepQuestRewards($"{weapon.CollectType}|{stepName}|Rewards",
                ShoppingListBuilder.GetQuestRewards(stepName, rewardIndex, CreateOwnedLookup(),
                    ExpansionNames.IsTools(weapon.Expansion) ? slot : -1));
        }

        var upgradeItems = items.Where(item => !item.OneTime).ToArray();
        bool craftBesideItem = zodiacStart && upgradeItems.Any(item => item.Obtain == "craft");
        if (upgradeItems.Length > 0)
        {
            Widgets.Section(RelicsStrings.GetMaterials);
            DrawUpgradeItemTasks(upgradeItems, inventoryReady,
                craftBesideItem ? () => DrawArtisanCraftButton(weapon, stepName, slot) : null);
            if (!unlockHasCrafts && !craftBesideItem)
            {
                DrawArtisanCraftButton(weapon, stepName, slot);
            }
        }
        else if (!unlockHasCrafts)
        {
            DrawArtisanCraftButton(weapon, stepName, slot);
        }

        DrawRelicChecklist(endsWithTurnIn ? objectives[..^1] : objectives, endsWithTurnIn ? objectives[^1].Text : null);
    }

    private void DrawZodiacProgress(RelicLine weapon, string stepName, int slot)
    {
        if (weapon.CollectType == "Anima Weapons")
        {
            DrawAnimaProgress(weapon, stepName, slot);
            return;
        }

        if (weapon.CollectType != "A Relic Reborn")
        {
            return;
        }

        uint From(string step) => weapon.RelicId(slot, weapon.Steps.IndexOf(step));
        string? text = stepName switch
        {
            "Animus" => Loc.Format(ZodiacProgress.CurrentBook() is null ? RelicsStrings.ZodiacBooksDone : RelicsStrings.ZodiacBooksFinished, BooksFinished(From("Atma"))),
            "Nexus" => ZodiacProgress.Light(From("Novus")) is not null ? LightText(From("Novus")) : RelicsStrings.ZodiacNovusNotSoulglazed,
            "Zeta" => MahatmaText(From("Zodiac")),
            _ => null,
        };
        if (text is null)
        {
            return;
        }

        Widgets.Section(RelicsStrings.ZodiacProgressHeader);
        ImGui.TextWrapped(text);
        if (stepName == "Animus" && ZodiacProgress.CurrentBook() is { } current && catalog.Books.TryGetValue(current.NoteId, out var objectives))
        {
            DrawBookObjectives(objectives, current);
        }
    }

    private void DrawAnimaProgress(RelicLine weapon, string stepName, int slot)
    {
        var tier = weapon.Steps.IndexOf(stepName);
        if (tier <= 0 || GetOnCharacterItemCount(weapon.RelicId(slot, tier - 1)) == 0)
        {
            return;
        }

        string? text = stepName switch
        {
            "Complete" => catalog.QuestsFor(weapon.CollectType, stepName) is { Repeatable: [var upgrade, ..] }
                          && IsQuestAccepted(upgrade + 65536u) && AnimaProgress.Density() is { } density
                ? Loc.Format(RelicsStrings.AnimaDensity, Math.Min(density, AnimaProgress.FullDensity), AnimaProgress.FullDensity)
                : null,
            "Reconditioned" => AnimaProgress.Growth() is { } growth
                ? Loc.Format(RelicsStrings.AnimaGrowth, growth.Allocated, AnimaProgress.GrowthCap, growth.Treated)
                : null,
            _ => null,
        };
        if (text is null)
        {
            return;
        }

        Widgets.Section(RelicsStrings.ZodiacProgressHeader);
        ImGui.TextWrapped(text);
    }

    private static void DrawBookObjectives(ZodiacBook book, ZodiacProgress.Book progress)
    {
        Widgets.TextWrapped($"{RelicsStrings.ZodiacBookObjectives}: {SheetText<Lumina.Excel.Sheets.EventItem>(book.EventItem, row => row.Name)}", MutedColor);
        ImGui.Spacing();
        var groups = BookObjectives(book, progress);
        Widgets.Columns(230f,
            () => DrawBookGroups(groups.Where((_, index) => index != BookKillsGroup)),
            () => DrawBookGroups([groups[BookKillsGroup]]));
    }

    private static void DrawBookGroups(IEnumerable<(string Header, List<(char Mark, string Text)> Items)> groups)
    {
        foreach (var (header, items) in groups)
        {
            var fraction = (float)items.Count(item => item.Mark == Done) / Math.Max(1, items.Count);
            ImGui.TextUnformatted(header);
            Widgets.Bar(fraction, Widgets.Available, fraction >= 1f ? MutedColor : AccentColor);
            foreach (var (mark, text) in items)
            {
                DrawMarked(mark, text);
            }

            ImGui.Spacing();
        }
    }

    private static void DrawMarked(char mark, string text)
    {
        ImGui.TextColored(MarkColor(mark), mark.ToString());
        ImGui.SameLine(0f, ImGui.GetFontSize() * 0.3f);
        Widgets.TextWrapped(text, mark == Started ? Theme.Colors.Text : MutedColor);
    }

    private const int BookKillsGroup = 2;
    private const char Done = '✓';
    private const char Started = '●';
    private const char NotStarted = '·';
    // The game font has no ▸; » is plain Latin-1.
    private const char HeadingMark = StatusSplit.Heading;

    private static System.Numerics.Vector4 MarkColor(char mark) => mark is Done or Started ? AccentColor : MutedColor;

    private static List<(string Header, List<(char Mark, string Text)> Items)> BookObjectives(ZodiacBook book, ZodiacProgress.Book progress)
    {
        static char Mark(bool done, bool started) => done ? Done : started ? Started : NotStarted;
        static (string, List<(char, string)>) Group(string name, List<(char Mark, string Text)> items) =>
            ($"{name} {items.Count(item => item.Mark == Done)}/{items.Count}", items);

        List<(char, string)> dungeons = [.. book.Dungeons.Select((dungeon, index) =>
            (Mark(progress.DungeonDone(index), false), DutyName(dungeon.Content)))];
        List<(char, string)> fates = [.. book.Fates.Select((fate, index) =>
            (Mark(progress.FateDone(index), false), $"{SheetText<Lumina.Excel.Sheets.Fate>(fate.Fate, row => row.Name)} ({ZoneName(fate.Territory)})"))];
        List<(char, string)> kills = [.. book.Kills.Select((kill, index) =>
            (Mark(progress.KillsBySlot[index] >= kill.Count, progress.KillsBySlot[index] > 0),
                $"{SheetText<Lumina.Excel.Sheets.BNpcName>(kill.BNpcName, row => row.Singular)} {Math.Min(progress.KillsBySlot[index], kill.Count)}/{kill.Count} ({ZoneName(kill.Territories[0])})"))];
        List<(char, string)> leves = [.. book.Leves.Select((leve, index) =>
            (Mark(progress.LeveDone(index), GameLeveBoard.Held(leve.Leve)), $"{SheetText<Lumina.Excel.Sheets.Leve>(leve.Leve, row => row.Name)} ({ZoneName(leve.Territory)})"))];
        return [Group(RelicsStrings.BookDungeons, dungeons), Group(RelicsStrings.BookFates, fates), Group(RelicsStrings.BookKills, kills), Group(RelicsStrings.BookLeves, leves)];
    }

    private static string SheetText<T>(uint row, Func<T, Lumina.Text.ReadOnly.ReadOnlySeString> text) where T : struct, Lumina.Excel.IExcelRow<T> =>
        Svc.Data.GetExcelSheet<T>().GetRowOrDefault(row) is { } value ? text(value).ExtractText() : row.ToString();

    private static string ZoneName(uint territory) =>
        SheetText<Lumina.Excel.Sheets.TerritoryType>(territory, row => row.PlaceName.Value.Name);

    private static void DrawUpgradeItemTasks(IReadOnlyList<StepItem> items, bool inventoryReady, Action? drawCraft = null)
    {
        foreach (var item in items)
        {
            uint remaining = item.Need > item.Owned ? item.Need - item.Owned : 0;
            bool ready = item.Resolved && inventoryReady && remaining == 0;
            string state = !item.Resolved ? Loc.Format(RelicsStrings.CountNeeded, item.Need)
                : ready ? RelicsStrings.Ready : remaining == 0 ? RelicsStrings.InBags : Loc.Format(RelicsStrings.CountLeft, remaining);
            using var id = ImRaii.PushId(item.Name);
            using var indent = ImRaii.PushIndent(ImGui.GetFontSize() * item.Depth, false, item.Depth > 0);
            string source = item.IsCraftProduct ? RelicsStrings.TurnInSource : item.IsPrecraft ? RelicsStrings.Precraft : item.IsScrip ? RelicsStrings.Scrips : item.Where ?? string.Empty;
            var counts = item.Resolved
                ? Loc.Format(RelicsStrings.NeedHave, item.Need, item.OwnedInventory)
                : Loc.Format(RelicsStrings.NeedInventoryCountUnavailable, item.Need);
            var credit = item.Component is { } component ? $"{ItemDisplayNames.Resolve(component.Item)}: {GetOnCharacterItemCount(component.Item):N0} / {component.Need:N0}"
                : item.OwnedQuestCredit > 0 ? Loc.Format(RelicsStrings.CoveredByQuestRewards, item.OwnedQuestCredit) : null;
            var details = string.Join(" · ", new[] { counts, source, credit }.Where(part => !string.IsNullOrEmpty(part)));

            var craft = item.Obtain == "craft" ? drawCraft : null;
            DrawItemRow(item.ItemId, item.Name, state, ready, details, craft);
            if (craft is not null)
            {
                drawCraft = null;
            }
        }
    }

    private void DrawUpgradeQuestDetails(string? note)
    {
        if (!string.IsNullOrWhiteSpace(note) && Widgets.FoldSection(RelicsStrings.QuestDetails + "##quest_details"))
        {
            DrawNote(note);
        }
    }
}

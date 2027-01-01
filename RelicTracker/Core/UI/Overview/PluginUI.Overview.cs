using Dalamud.Interface.Textures;
using ECommons.ExcelServices;
using Genesis;
using Lumina.Excel.Sheets;
using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Overview;
using RelicTracker.Resources.Ultimates;
using System.Numerics;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private readonly Dictionary<string, string?> listStates = [];
    private (RelicOwnership? Ownership, Job Job) listStatesFor;

    private void DrawRelicsTab()
    {
        if (DrawCatalogLoadError())
        {
            return;
        }

        DrawListPane("##relic_list", DrawCollection);
        using var detail = ImRaii.Child("##relic_detail", new(0, -1), false);
        if (detail)
        {
            DrawRelicTab();
        }
    }

    private void DrawCollection()
    {
        RefreshCollectIfStale();
        var ownership = GetOwnership();
        var statuses = GetStatuses();

        if (!MogVaultIpc.IsReady)
        {
            ImGui.TextWrapped(OverviewStrings.MogVaultIsOffShowingSavedProgress);
        }

        using var scroll = ImRaii.Child("##CollectionScroll", new(0, -1), false);
        if (!scroll)
        {
            return;
        }

        var weapons = statuses.Where(status => !ExpansionNames.IsTools(status.Line.Expansion)).ToArray();
        var tools = statuses.Where(status => ExpansionNames.IsTools(status.Line.Expansion)).ToArray();
        var armors = catalog.Expansions.SelectMany(catalog.ArmorLinesFor).ToArray();

        DrawLineGroup(OverviewStrings.Weapons, weapons, ownership, withExpansion: true);
        DrawLineGroup(OverviewStrings.Tools, tools, ownership, withExpansion: false);
        if (armors.Length > 0)
        {
            DrawGroupHeader(OverviewStrings.Armor);
            foreach (var armor in armors)
            {
                int owned = OwnedPieces(armor, ownership);
                int total = armor.TotalPieces;
                uint iconItem = armor.AllTiers.SelectMany(tier => tier.PieceIds).FirstOrDefault(id => id != 0);
                DrawCollectionEntry(armor.Expansion, armor.LineName, $"{OverviewStrings.Armor} · {GameText.Expansion(armor.Expansion)}", iconItem, owned, total,
                    total > 0 ? (float)owned / total : 0, GameText.Expansion(armor.Expansion));
            }
        }
    }

    private static void DrawGroupHeader(string title)
    {
        ImGui.Spacing();
        ImGui.TextColored(HeaderColor, title);
    }

    private void DrawLineGroup(string title, IReadOnlyList<RelicLineStatus> lines, RelicOwnership ownership, bool withExpansion)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var key = (ownership, PlayerJob.Current);
        if (listStatesFor != key)
        {
            listStates.Clear();
            listStatesFor = key;
        }

        DrawGroupHeader(title);
        foreach (var status in lines)
        {
            var line = status.Line;
            if (!listStates.TryGetValue(line.CollectType, out var state))
            {
                listStates[line.CollectType] = state = ListState(status, ownership);
            }

            var expansion = GameText.Expansion(line.Expansion);
            DrawCollectionEntry(line.Expansion, line.CollectType, withExpansion ? $"{title} · {expansion}" : title,
                line.RelicIds.FirstOrDefault(id => id != 0), status.JobsComplete, line.Jobs, status.Percent,
                state ?? (withExpansion ? expansion : null));
        }
    }

    private string? ListState(RelicLineStatus status, RelicOwnership ownership)
    {
        var line = status.Line;
        if (status.StepsDone == 0 || status.JobsComplete >= line.Jobs)
        {
            return null;
        }

        var slot = DefaultJobSlot(line, ownership);
        var tier = slot < line.JobList.Count ? CurrentStepTier(line, slot, ownership) : int.MaxValue;
        return tier >= VisibleTierCount(line)
            ? null
            : Loc.Format(PlayerJob.Current == line.JobList[slot] ? OverviewStrings.ListYouAt : OverviewStrings.ListFurthestAt,
                GameText.Job(line.JobList[slot]), GameText.Name(line.StepName(tier)));
    }

    private void DrawCollectionEntry(
        string expansion, string name, string kind, uint itemId, int done, int total, float progress, string? sub)
    {
        using var id = ImRaii.PushId($"{expansion}/{name}/{kind}");
        var selected = config.DetailCollectType == name && config.DetailExpansionId == expansion;
        var finished = done == total && total > 0;
        if (DrawListEntry(itemId, GameText.Name(name), sub, $"{done}/{total}", MutedColor, selected, finished ? null : progress, finished))
        {
            OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, expansion, name));
        }

        Widgets.Tooltip(Loc.Format(OverviewStrings.ProgressCountAndKind, done, total, kind));
    }

    private static void DrawSeriesIcon(uint itemId, float size, float alpha = 1f)
    {
        var items = Svc.Data.GetExcelSheet<Item>();
        if (itemId != 0 && items.TryGetRow(itemId, out var item) && item.Icon != 0
            && Svc.Texture.TryGetFromGameIcon(new GameIconLookup(item.Icon), out var texture)
            && texture.TryGetWrap(out var wrap, out _))
        {
            ImGui.Image(wrap.Handle, new Vector2(size), Vector2.Zero, Vector2.One, new Vector4(1f, 1f, 1f, alpha));
        }
        else
        {
            ImGui.Dummy(new Vector2(size));
        }
    }

    private static bool Matches(string text, string query) =>
        text.Contains(query, StringComparison.OrdinalIgnoreCase)
        || GameText.Name(text).Contains(query, StringComparison.OrdinalIgnoreCase);

    private static int OwnedPieces(ArmorLine armor, RelicOwnership ownership) =>
        armor.AllTiers.Sum(tier => ownership.OwnedPieceCount(tier.CollectType, tier.Pieces));

    private readonly Dictionary<bool, Job[]> overviewJobs = [];

    private void DrawOverviewTab()
    {
        using var tabs = ImRaii.TabBar("##overview_tabs");
        if (!tabs)
        {
            return;
        }

        using (var weapons = Widgets.Tab(OverviewStrings.Weapons + "###overview_weapons"))
        {
            if (weapons)
            {
                DrawOverviewGrid(false);
            }
        }

        using (var tools = Widgets.Tab(OverviewStrings.Tools + "###overview_tools"))
        {
            if (tools)
            {
                DrawOverviewGrid(true);
            }
        }

        using var ultimates = Widgets.Tab(UltimatesStrings.UltimateWeapons + "###overview_ultimates");
        if (ultimates)
        {
            DrawUltimatesTab();
        }
    }

    private void DrawOverviewGrid(bool tools)
    {
        var ownership = GetOwnership();
        var lines = GetStatuses().Select(status => status.Line).Where(line => ExpansionNames.IsTools(line.Expansion) == tools).ToArray();
        if (!overviewJobs.TryGetValue(tools, out var jobs))
        {
            overviewJobs[tools] = jobs = UltimateJobRows(lines);
        }

        Widgets.TextWrapped(OverviewStrings.OverviewGridHint, MutedColor);

        var iconSize = ImGui.GetTextLineHeightWithSpacing() * 1.4f;
        using var table = ImRaii.Table("##overview_grid", jobs.Length + 1,
            ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollX | ImGuiTableFlags.ScrollY | ImGuiTableFlags.SizingFixedFit, new(0, -1));
        if (!table)
        {
            return;
        }

        var stageWidth = lines.SelectMany(line => Enumerable.Range(0, VisibleTierCount(line)).Select(line.StepName).Append(line.CollectType))
            .Select(name => ImGui.CalcTextSize(GameText.Name(name)).X)
            .Append(ImGui.GetFontSize() * 9f)
            .Max();
        ImGui.TableSetupScrollFreeze(1, 1);
        ImGui.TableSetupColumn(OverviewStrings.OverviewStage, ImGuiTableColumnFlags.WidthFixed, stageWidth);
        foreach (var job in jobs)
        {
            ImGui.TableSetupColumn(GameText.Job(job), ImGuiTableColumnFlags.WidthFixed, Math.Max(iconSize, ImGui.CalcTextSize("WWW").X));
        }

        using (ImRaii.PushColor(ImGuiCol.Text, MutedColor))
        {
            ImGui.TableHeadersRow();
        }

        var items = GameText.Sheet<Item>();
        var headerBg = ImGui.ColorConvertFloat4ToU32(Theme.Colors.Panel);
        foreach (var line in lines)
        {
            using var lineId = ImRaii.PushId(line.CollectType);
            ImGui.TableNextRow();
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, headerBg);
            ImGui.TableNextColumn();
            ImGui.TextColored(HeaderColor, GameText.Name(line.CollectType));
            for (var tier = 0; tier < VisibleTierCount(line); tier++)
            {
                ImGui.TableNextRow(ImGuiTableRowFlags.None, iconSize);
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(MutedColor, GameText.Name(line.StepName(tier)));
                foreach (var job in jobs)
                {
                    ImGui.TableNextColumn();
                    var slot = line.JobList.IndexOf(job);
                    var itemId = slot >= 0 ? line.RelicId(slot, tier) : 0;
                    if (itemId == 0 || !items.TryGetRow(itemId, out var item))
                    {
                        continue;
                    }

                    using var cell = ImRaii.PushId(tier * 100 + slot);
                    DrawSeriesIcon(itemId, iconSize, ownership.IsStepDoneOrManual(line, slot, tier) ? 1f : NotOwnedAlpha);
                    if (ImGui.IsItemHovered())
                    {
                        ImGui.SetTooltip($"{GameText.Job(job)} - {GameText.Name(line.StepName(tier))}\n{item.Name}");
                    }

                    if (ImGui.IsItemClicked())
                    {
                        OpenTo(new RelicItemTarget(RelicTrackerDestinationTab.Relic, line.Expansion, line.CollectType, job));
                        inspectedRelic = (line.CollectType, job, CharacterScope.CurrentContentId);
                        inspectedTier = tier;
                    }
                }
            }
        }
    }
}

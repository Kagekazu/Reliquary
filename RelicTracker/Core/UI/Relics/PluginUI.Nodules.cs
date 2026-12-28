using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Relics;
using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const uint Syndony = 1016289;
    private const uint SyndonyTalk = 721220;
    private const string SyndonyScript = "custom/003/CmnDef2AnimaWeapon010Trade_00324";
    private const string CrystalMenuLine = "A1_000_002";
    private static readonly uint[] Nodules = [13575, 13576]; // Astral, Umbral
    private const uint Cristiana = 1016290;
    private const uint AnimaMaterialShop = 1769636;
    private static readonly uint[] AnimaMaterials = [13577, 13578, 13579, 13580]; // Enchanted Rubber, Fast-drying Carboncoat, Divine Water, Fast-acting Allagan Catalyst

    private static void PlanNodules(uint quest, List<StepAction> turnIn)
    {
        TakeOut(Nodules, turnIn);
        turnIn.Add(AcceptQuestAction(quest, true));
        turnIn.AddRange(Nodules.Select(NoduleAction));
    }

    private static void PlanAnimaMaterials(uint quest, List<StepAction> turnIn)
    {
        TakeOut(AnimaMaterials, turnIn);
        turnIn.Add(QuestAction(quest, RelicsStrings.RunnerDoQuest, () => QuestSequence(quest) == byte.MaxValue, true));
        turnIn.AddRange(AnimaMaterials.Select(item => ShopTrade(Cristiana, MorDhona, AnimaMaterialShop, item)));
    }

    private static StepAction NoduleAction(uint nodule)
    {
        // Only this exact line: the one above it takes a Zodiac Zeta weapon for good.
        var line = ScriptLine(SyndonyScript, CrystalMenuLine)?.ExtractText() ?? string.Empty;
        bool Held() => GetOnCharacterItemCount(nodule) > 0;
        return RunAction(
            Loc.Format(RelicsStrings.RunnerTradeFor, ItemDisplayNames.Resolve(nodule)),
            () => new TradeExchange(new GameTradeWorld(Syndony, MorDhona), MappingTheRealmIpc.TripClock, entry => ScriptMatch.Same(line, entry), nodule, Held,
                isHarmless: IsHarmlessTradeQuestion, menuHandler: SyndonyTalk),
            Held,
            run => TradeFailureText(run.Failure, run.Detail ?? line));
    }
}

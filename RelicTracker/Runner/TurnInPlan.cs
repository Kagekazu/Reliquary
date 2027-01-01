namespace RelicTracker.Runner;

public sealed class TurnInPlan
{
    public List<StepAction> Unlock { get; } = [];

    public List<StepAction> HandIns { get; } = [];

    public List<StepAction> TurnIn { get; } = [];

    // The shop refuses to sell these until the stage's own quest is accepted.
    public void BuyDuringQuest(Func<StepAction> accept, IReadOnlyCollection<StepAction> buys)
    {
        if (buys.Count > 0 && TurnIn.Count > 0)
        {
            HandIns.AddRange([accept(), .. buys]);
        }
    }

    // Preparing a later stage runs none of it: its earlier quests include the turn-in the player is stuck on.
    public bool Hold(bool withTurnIn, bool materialsMissing)
    {
        if (withTurnIn && !materialsMissing)
        {
            return false;
        }

        var held = withTurnIn && HandIns.Count + TurnIn.Count > 0;
        HandIns.Clear();
        TurnIn.Clear();
        if (!withTurnIn)
        {
            Unlock.Clear();
        }

        return held;
    }
}

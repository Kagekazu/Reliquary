namespace RelicTracker.Runner.Crafting;

public readonly record struct DesynthPart(uint Aged, uint Part, int Wanted);

public interface IDesynthWorld
{
    bool Busy { get; }
    bool Mounted { get; }
    void Dismount();
    int Held(uint item);
    void Open(uint item);
    bool DialogOpen { get; }
    void Confirm();
    bool ResultOpen { get; }
    void CloseResult();
}

public enum DesynthFailure { None, Busy, NoDialog, NotDone }

public sealed class DesynthRun(IDesynthWorld world, Func<long> clockMs, IReadOnlyList<DesynthPart> parts) : PhasedRun<DesynthRun.Phase, DesynthFailure>(clockMs, RetryMs, Phase.Done)
{
    private const long RetryMs = 2_000;
    private const long BusyTimeoutMs = 60_000;
    private const long StepTimeoutMs = 15_000;

    public enum Phase { Pick, Dialog, Result, Done }

    private uint current;
    private int heldBefore;

    public int Tries { get; private set; }

    public override void Update()
    {
        var elapsed = Now - PhaseStarted;
        switch (CurrentPhase)
        {
            case Phase.Pick:
                if (parts.FirstOrDefault(part => world.Held(part.Aged) > 0 && world.Held(part.Part) < part.Wanted) is not { Aged: not 0 } next)
                {
                    if (!world.ResultOpen)
                    {
                        Next(Phase.Done);
                    }
                    else if (Due())
                    {
                        world.CloseResult();
                    }
                }
                else if (elapsed > BusyTimeoutMs)
                {
                    Fail(DesynthFailure.Busy);
                }
                else if (world.ResultOpen)
                {
                    if (Due())
                    {
                        world.CloseResult();
                    }
                }
                else if (world.Mounted)
                {
                    if (Due())
                    {
                        world.Dismount();
                    }
                }
                else if (!world.Busy)
                {
                    current = next.Aged;
                    heldBefore = world.Held(current);
                    world.Open(current);
                    Next(Phase.Dialog);
                }

                break;
            case Phase.Dialog:
                if (world.DialogOpen)
                {
                    world.Confirm();
                    Next(Phase.Result);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(DesynthFailure.NoDialog);
                }

                break;
            case Phase.Result:
                if (world.Held(current) < heldBefore)
                {
                    Tries++;
                    Next(Phase.Pick);
                }
                else if (elapsed > StepTimeoutMs)
                {
                    Fail(DesynthFailure.NotDone);
                }
                else if (world.DialogOpen && elapsed > RetryMs && Due())
                {
                    world.Confirm();
                }

                break;
        }
    }

    public override void Abort() => CurrentPhase = Phase.Done;

    private void Fail(DesynthFailure failure)
    {
        Failure = failure;
        CurrentPhase = Phase.Done;
    }
}

public static class AgedParts
{
    public const int Price = 3_000;
    private const int TriesPerPart = 3;
    private const int MaxTriesPerRound = 10;

    public static readonly IReadOnlyDictionary<uint, uint> Sources = new Dictionary<uint, uint>
    {
        [9522] = 9530, // Aged Eye of Fire, Aged Ring
        [9523] = 9531, // Aged Spear Shaft, Aged Spear
        [9524] = 9532, // Aged Mortar Pieces, Aged Mortar
        [9525] = 9533, // Aged Pestle Pieces, Aged Pestle
        [9526] = 9534, // Aged Vellum, Aged Grimoire
        [9527] = 9535, // Dried Ether, Aged Phial
        [9528] = 9536, // Vintage Cooking Sherry, Aged Decanter
        [9529] = 9537, // Stained Cloth, Aged Robe
    };

    // Few at a time: a part can come on the first try, and the rest would be wasted gil.
    public static Dictionary<uint, int> Purchases(IReadOnlyList<(uint Aged, int PartsMissing)> wanted, int gilLeft)
    {
        Dictionary<uint, int> buy = [];
        var left = gilLeft / Price;
        static bool Wants((uint Aged, int PartsMissing) entry, int round) => round < Math.Min(entry.PartsMissing * TriesPerPart, MaxTriesPerRound);
        for (var round = 0; left > 0 && wanted.Any(entry => Wants(entry, round)); round++)
        {
            var current = round;
            foreach (var (aged, _) in wanted.Where(entry => Wants(entry, current)))
            {
                if (left-- <= 0)
                {
                    break;
                }

                buy[aged] = buy.GetValueOrDefault(aged) + 1;
            }
        }

        return buy;
    }
}

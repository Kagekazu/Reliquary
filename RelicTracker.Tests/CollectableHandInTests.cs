using RelicTracker.Framework;
using RelicTracker.Runner;
using RelicTracker.Runner.Collectables;
using Xunit;

namespace RelicTracker.Tests;

public class CollectableHandInTests
{
    private const string Exchange = "Trade Goods Exchange";
    private long now;

    private sealed class FakeShop : ICollectablesWorld
    {
        public bool ShopOpen { get; set; }
        public IReadOnlyList<(uint Item, uint AgentIndex)> Rows { get; set; } = [(100, 1), (200, 2)];
        public Dictionary<uint, uint> Held = new() { [100] = 3, [200] = 2 };
        public int Components;
        public int PerCollectable = 3;
        public uint Selected;
        public int? Tab;
        public bool Stuck;
        public string? QuestionText { get; set; }
        public List<bool> Answers = [];
        public int Closes;

        public void SelectTab(int tab) => Tab = tab;
        public void SelectRow(uint agentIndex) => Selected = Rows.First(row => row.AgentIndex == agentIndex).Item;

        public void TradeBest()
        {
            if (Stuck || Held.GetValueOrDefault(Selected) == 0)
            {
                return;
            }

            Held[Selected]--;
            Components += PerCollectable;
        }

        public void AnswerYesNo(bool yes) => Answers.Add(yes);

        public void Close()
        {
            Closes++;
            ShopOpen = false;
        }
    }

    private sealed class FakeNpc(FakeShop shop) : ITradeWorld
    {
        public bool Travelling => false;
        public string? TravelError => null;
        public bool ShopOpen => false;
        public uint? DialogItem => null;
        public string? QuestionText => null;
        public IReadOnlyList<string>? ListEntries { get; private set; }
        public uint UpgradeFrom => 0;
        public bool Talking => false;
        public void SkipTalk() { }
        public int Talks;

        public string? StartTravel() => null;

        public bool Interact()
        {
            Talks++;
            ListEntries = [Exchange, "Nothing."];
            return true;
        }

        public bool SelectListEntry(int index)
        {
            ListEntries = null;
            shop.ShopOpen = true;
            return true;
        }

        public bool SelectRow(uint item, int amount) => false;
        public void ConfirmDialog() { }
        public void CancelDialog() { }
        public void CloseShop() { }
        public void StopTravel() { }
        public void AnswerYesNo(bool yes) { }
        public void ConfirmUpgrade() { }
    }

    private (CollectableHandIn HandIn, FakeShop Shop) Create(int need)
    {
        var shop = new FakeShop();
        var npc = new FakeNpc(shop);
        var handIn = new CollectableHandIn(shop, () => now,
            () => new TalkTrade(npc, () => now, entry => entry == Exchange, string.Empty, null, () => shop.ShopOpen), 3,
            [new(100, () => shop.Held[100]), new(200, () => shop.Held[200])],
            () => shop.Components >= need);
        handIn.Start();
        return (handIn, shop);
    }

    private void Run(CollectableHandIn handIn, int frames = 80)
    {
        for (var i = 0; i < frames && !handIn.Finished; i++)
        {
            now += 1_000;
            handIn.Update();
        }
    }

    [Fact]
    public void TradesUntilEnoughComponentsThenCloses()
    {
        var (handIn, shop) = Create(6);
        Run(handIn);
        Assert.True(handIn.Finished);
        Assert.Equal(HandInFailure.None, handIn.Failure);
        Assert.Equal(3, shop.Tab);
        Assert.Equal(6, shop.Components);
        Assert.Equal(1u, shop.Held[100]);
        Assert.Equal(1, shop.Closes);
    }

    [Fact]
    public void MovesToTheNextCollectableWhenOneRunsOut()
    {
        var (handIn, shop) = Create(15);
        Run(handIn);
        Assert.Equal(HandInFailure.None, handIn.Failure);
        Assert.Equal(0u, shop.Held[100]);
        Assert.Equal(0u, shop.Held[200]);
        Assert.Equal(15, shop.Components);
    }

    [Fact]
    public void ATradeThatDoesNothingStops()
    {
        var (handIn, shop) = Create(6);
        shop.Stuck = true;
        Run(handIn);
        Assert.Equal(HandInFailure.Stuck, handIn.Failure);
        Assert.False(shop.ShopOpen);
    }

    [Fact]
    public void NeverAcceptsLosingRewardsOverTheCap()
    {
        var (handIn, shop) = Create(6);
        Run(handIn, 5);
        shop.QuestionText = "You are unable to carry any more. Proceed anyway?";
        Run(handIn, 2);
        Assert.Equal(HandInFailure.Question, handIn.Failure);
        Assert.Equal([false], shop.Answers);
    }

    [Fact]
    public void NothingToTradeSkipsTheTalk()
    {
        var shop = new FakeShop { Held = new() { [100] = 0, [200] = 0 } };
        var npc = new FakeNpc(shop);
        var handIn = new CollectableHandIn(shop, () => now,
            () => new TalkTrade(npc, () => now, entry => entry == Exchange, string.Empty, null, () => shop.ShopOpen), 3,
            [new(100, () => shop.Held[100]), new(200, () => shop.Held[200])], () => false);
        handIn.Start();
        Assert.True(handIn.Finished);
        Assert.Equal(0, npc.Talks);
    }

    [Theory]
    [InlineData(140, 1)]
    [InlineData(35, 3)]
    [InlineData(20, 7)]
    public void CatchesFishInBatchesThatFitTheBags(int freeSlots, int expectedRounds)
    {
        uint caught = 0, held = 0;
        var rounds = 0;
        while (caught < 40)
        {
            var (step, amount) = FishBatch.Next(40 - caught, held, freeSlots - (int)held);
            Assert.NotEqual(FishStep.Full, step);
            Assert.True(freeSlots - held - amount >= FishBatch.SpareSlots);
            (caught, held) = step == FishStep.HandIn ? (caught, 0) : (caught + amount, held + amount);
            Assert.True(++rounds < 100);
        }

        Assert.Equal(expectedRounds, rounds);
    }

    [Theory]
    [InlineData(140, 1)]
    [InlineData(23, 1)]
    [InlineData(19, 3)]
    [InlineData(10, 7)]
    public void CraftsInSmallerBatchesThanFish(int freeSlots, int expectedRounds)
    {
        uint made = 0, held = 0;
        var rounds = 0;
        while (made < 18)
        {
            var (step, amount) = FishBatch.NextCraft(18 - made, held, freeSlots - (int)held);
            Assert.NotEqual(FishStep.Full, step);
            Assert.True(step == FishStep.HandIn ? held > 0 : amount > 0 && freeSlots - held - amount >= FishBatch.CraftSpareSlots);
            (made, held) = step == FishStep.HandIn ? (made, 0) : (made + amount, held + amount);
            Assert.True(++rounds < 100);
        }

        Assert.Equal(expectedRounds, rounds);
        Assert.Equal((FishStep.Full, 0u), FishBatch.NextCraft(1, 0, 9));
        Assert.Equal((FishStep.HandIn, 0u), FishBatch.NextCraft(1, 3, 9));
    }

    [Theory]
    [InlineData(140)]
    [InlineData(35)]
    [InlineData(20)]
    public void SideCatchesCountAndEndTheTripBeforeTheBagsAreFull(int freeSlots)
    {
        const int need = 170;
        ComponentSource face = new(41301, 902, 4, 0, [new(384, 3)]), bounty = new(41300, 21, 2, 0, [new(9, 1)]);
        uint owned = 0, faces = 0, bounties = 0, caught = 0;
        uint Value() => CollectableValue.Of(face, _ => faces) + CollectableValue.Of(bounty, _ => bounties);
        int Free() => freeSlots - (int)(faces + bounties);
        uint Left() => CollectableValue.Toward(need, face.PerCollectable, owned, Value()) is var (wanted, held, credit) ? wanted - held - credit : 0;
        for (var rounds = 0; Left() > 0; rounds++)
        {
            Assert.True(rounds < 100);
            var (step, amount) = FishBatch.Next(Left(), faces + bounties, Free());
            Assert.NotEqual(FishStep.Full, step);
            if (step == FishStep.HandIn)
            {
                (owned, faces, bounties) = (owned + Value(), 0, 0);
                continue;
            }

            for (var (target, bites) = (faces + amount, 0); faces < target && owned + Value() < need && !FishBatch.BagsLow(Free()); bites++)
            {
                (faces, bounties, caught) = bites % 4 == 3 ? (faces + 1, bounties, caught + 1) : (faces, bounties + 1, caught);
            }

            Assert.True(Free() >= FishBatch.SpareSlots);
        }

        Assert.True(owned + Value() >= need);
        Assert.InRange(caught, 1u, 18u);
    }

    [Fact]
    public void TradesOtherHeldCollectablesBeforeCallingTheBagsFull()
    {
        Assert.Equal((FishStep.HandIn, 0u), FishBatch.Next(40, 12, 3));
        Assert.Equal((FishStep.HandIn, 0u), FishBatch.Next(1, 12, FishBatch.SpareSlots + 1));
        Assert.Equal((FishStep.Full, 0u), FishBatch.Next(40, 0, FishBatch.SpareSlots + FishBatch.SmallestBatch - 1));
    }
}

public sealed class CollectableValueTests
{
    private static readonly ComponentSource Splendorous = new(38796, 1000, 3, 0, [new(570, 1)]);

    private static uint Value(ComponentSource source, params int[] collectability) =>
        CollectableValue.Of(source, minimum => (uint)collectability.Count(entry => entry >= minimum));

    [Fact]
    public void LowerCollectables_CountForWhatTheyGive()
    {
        Assert.Equal(0u, Value(Splendorous, 569));
        Assert.Equal(1u, Value(Splendorous, 999));
        Assert.Equal(5u, Value(Splendorous, 1000, 570, 700));
        Assert.Equal(10u, Value(new(1, 720, 5, 0, [new(360, 2), new(540, 3)]), 720, 540, 360));
        Assert.Equal(570, Splendorous.LowestCollectability);
    }

    [Theory]
    [InlineData(0u, 0u, 70u, 0u, 0u)]
    [InlineData(35u, 0u, 70u, 0u, 11u)]
    [InlineData(2u, 1u, 70u, 1u, 0u)]
    [InlineData(200u, 9u, 70u, 3u, 66u)]
    [InlineData(200u, 10u, 70u, 4u, 66u)]
    [InlineData(210u, 0u, 70u, 0u, 70u)]
    public void Toward_IsCoveredOnlyWithEnoughComponents(uint owned, uint value, uint need, uint held, uint credit) =>
        Assert.Equal((need, held, credit), CollectableValue.Toward(210, 3, owned, value));

    [Fact]
    public void Toward_UnevenNeedIsCoveredByTheExactAmount() => Assert.Equal((4u, 1u, 3u), CollectableValue.Toward(10, 3, 9, 1));
}

using RelicTracker.Runner.Retainers;
using Xunit;

namespace RelicTracker.Tests;

public class SaddlebagRestockTests
{
    private const uint Astral = 13575;
    private const uint Umbral = 13576;
    private long now;

    private sealed class FakeSaddlebag(params (uint Item, uint Quantity)[] stacks) : ISaddlebagWorld
    {
        private readonly List<(uint Item, uint Quantity)> saddlebag = [.. stacks];
        private uint? menu;
        public Dictionary<uint, uint> Bags = [];
        public bool Locked, BagsFull;
        public int Closed, Taken;
        public bool IsOpen { get; set; }
        public bool ItemMenuOpen => menu is not null;
        public void Open() => IsOpen = !Locked;
        public uint InBags(uint item, bool hq) => Bags.GetValueOrDefault(item);

        public void Close()
        {
            Closed++;
            IsOpen = false;
        }

        public bool OpenStack(uint item, bool hq)
        {
            menu = saddlebag.Any(stack => stack.Item == item) ? item : null;
            return ItemMenuOpen;
        }

        public void ChooseTakeAll()
        {
            var stack = saddlebag.First(entry => entry.Item == menu);
            menu = null;
            Taken++;
            if (!BagsFull)
            {
                saddlebag.Remove(stack);
                Bags[stack.Item] = InBags(stack.Item, false) + stack.Quantity;
            }
        }
    }

    private SaddlebagRestock Run(FakeSaddlebag world, params RetainerRequest[] requests)
    {
        var run = new SaddlebagRestock(world, () => now, requests);
        run.Start();
        for (var i = 0; i < 1000 && !run.Finished; i++)
        {
            run.Update();
            now += 100;
        }

        Assert.True(run.Finished);
        return run;
    }

    [Fact]
    public void Takes_stacks_until_every_item_is_covered()
    {
        var world = new FakeSaddlebag((Astral, 1), (Umbral, 2), (Umbral, 2), (Umbral, 2));
        Assert.Equal(RestockFailure.None, Run(world, new(Astral, false, 1), new(Umbral, false, 3)).Failure);
        Assert.Equal((1u, 4u, 3, 1), (world.Bags[Astral], world.Bags[Umbral], world.Taken, world.Closed));
    }

    [Fact]
    public void Leaves_a_saddlebag_the_player_opened_open()
    {
        var world = new FakeSaddlebag((Astral, 1)) { IsOpen = true };
        Assert.Equal(RestockFailure.None, Run(world, new RetainerRequest(Astral, false, 1)).Failure);
        Assert.Equal(0, world.Closed);
    }

    [Fact]
    public void Says_why_it_stopped()
    {
        RetainerRequest want = new(Astral, false, 2);
        Assert.Equal(RestockFailure.Window, Run(new((Astral, 2)) { Locked = true }, want).Failure);
        Assert.Equal(RestockFailure.NotReceived, Run(new((Astral, 2)) { BagsFull = true }, want).Failure);
        Assert.Equal(RestockFailure.NotEnough, Run(new((Astral, 1)), want).Failure);
    }

    [Fact]
    public void Abort_closes_the_saddlebag_it_opened()
    {
        var world = new FakeSaddlebag((Astral, 1));
        var run = new SaddlebagRestock(world, () => now, [new(Astral, false, 1)]);
        run.Start();
        run.Update();
        run.Abort();
        Assert.True(run.Finished);
        Assert.Equal((false, 1), (world.IsOpen, world.Closed));
    }
}

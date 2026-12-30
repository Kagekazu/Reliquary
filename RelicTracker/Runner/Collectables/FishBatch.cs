namespace RelicTracker.Runner.Collectables;

public enum FishStep { Catch, HandIn, Full }

public static class FishBatch
{
    // Each collectable takes a slot of its own, and so does every other kind of fish that bites.
    public const int SpareSlots = 10;
    public const int SmallestBatch = 10;

    // A craft's materials take up to 8 slots while their parts are made.
    public const int CraftSpareSlots = 5;
    public const int SmallestCraft = 5;

    public static (FishStep Step, uint Amount) Next(uint missing, uint held, int freeSlots)
    {
        var room = (uint)Math.Max(0, freeSlots - SpareSlots);
        return missing <= room && (held == 0 || room >= SmallestBatch) ? (FishStep.Catch, missing)
            : held > 0 ? (FishStep.HandIn, 0)
            : room >= SmallestBatch ? (FishStep.Catch, room)
            : (FishStep.Full, 0);
    }

    public static (FishStep Step, uint Amount) NextCraft(uint missing, uint held, int freeSlots)
    {
        var room = (uint)Math.Max(0, freeSlots - CraftSpareSlots);
        return room >= SmallestCraft && (held == 0 || missing <= room) ? (FishStep.Catch, Math.Min(missing, room))
            : (held > 0 ? FishStep.HandIn : FishStep.Full, 0);
    }

    public static bool BagsLow(int freeSlots) => freeSlots <= SpareSlots;
}

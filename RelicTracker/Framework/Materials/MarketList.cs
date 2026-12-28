namespace RelicTracker.Framework;

public static class MarketList
{
    public static string Text(IEnumerable<ShoppingMaterialRow> rows, Func<uint, string> name) => string.Join("\n", rows
        .Where(row => row.Resolved && row.Short > 0)
        .GroupBy(row => (row.ItemId, row.Hq))
        .Select(group => $"{group.Sum(row => row.Short)}x {name(group.Key.ItemId)}{(group.Key.Hq ? " HQ" : string.Empty)}"));
}

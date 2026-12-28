using RelicTracker.Framework;
using Xunit;

namespace RelicTracker.Tests;

public class MarketListTests
{
    private static ShoppingMaterialRow Row(uint item, uint need, uint owned = 0, bool hq = false, bool resolved = true) => new()
    {
        Step = "Step",
        StepOrder = 0,
        Material = "Material",
        DisplayMaterial = "Material",
        ItemId = item,
        Need = need,
        OwnedInventory = owned,
        OwnedQuestCredit = 0,
        Resolved = resolved,
        Hq = hq,
    };

    [Fact]
    public void Lists_only_what_is_missing_once_per_item() =>
        Assert.Equal("1200x Item 1\n3x Item 2 HQ", MarketList.Text(
            [Row(1, 1000), Row(2, 5, owned: 2, hq: true), Row(1, 200), Row(3, 4, owned: 4), Row(4, 1, resolved: false)], id => $"Item {id}"));
}

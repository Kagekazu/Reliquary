using RelicTracker.IPC;
using RelicTracker.Resources;
using RelicTracker.Resources.Materials;

namespace RelicTracker.Runner.Shopping;

// Its own purchase: the Materials tab clears the shared one when it sees it finish.
internal sealed class GameShopWorld(KnightshopperCurrency currency) : IShopWorld
{
    private Guid? operation;
    private KnightshopperStatus? last;

    // Occult Crescent vendors sell the same item for silver and for gold, and a purchase from a named vendor can't say which.
    public bool FindsVendors => currency != KnightshopperCurrency.OccultCrescent && KnightshopperIpc.FindsVendors;

    public Task<uint?> NearestVendor(uint item) => KnightshopperIpc.NearestVendor(currency, item);

    public bool Busy => KnightshopperIpc.IsBusy();

    public string? Buy(IReadOnlyList<(uint ItemId, uint Quantity)> items, uint vendor)
    {
        var started = KnightshopperIpc.TryStartItems(currency, [.. items], out var id, out var message, vendor);
        operation = started ? id : null;
        last = started ? new(KnightshopperPurchaseState.Running, 0, items.Count, 0, string.Empty) : null;
        return started ? null : message;
    }

    public bool Buying => operation is { } id
        && (last = KnightshopperIpc.GetStatus(id) ?? (KnightshopperIpc.IsReady ? last : null)) is { State: KnightshopperPurchaseState.Running or KnightshopperPurchaseState.CancellationRequested };

    public bool Bought => last is { State: KnightshopperPurchaseState.Succeeded };

    public string? Outcome => last is { Message.Length: > 0 } failed ? Loc.Format(MaterialsStrings.KnightshopperFailed, failed.Message) : null;

    public void Cancel()
    {
        if (operation is { } id)
        {
            KnightshopperIpc.Cancel(id);
        }
    }
}

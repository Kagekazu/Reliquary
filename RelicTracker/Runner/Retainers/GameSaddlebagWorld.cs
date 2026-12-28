using ECommons;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace RelicTracker.Runner.Retainers;

public sealed unsafe class GameSaddlebagWorld : ISaddlebagWorld
{
    private const byte TakeAll = 58; // Remove All from Saddlebag

    private static readonly InventoryType[] Pages =
        [InventoryType.SaddleBag1, InventoryType.SaddleBag2, InventoryType.PremiumSaddleBag1, InventoryType.PremiumSaddleBag2];

    private static AgentInterface* Agent => AgentModule.Instance()->GetAgentByInternalId(AgentId.InventoryBuddy);

    public bool IsOpen => GameRetainerWorld.Ready("InventoryBuddy", out _);

    public void Open()
    {
        // Show closes the saddlebag when it's already open.
        if (!GenericHelpers.IsOccupied() && !Agent->IsAgentActive())
        {
            Agent->Show();
        }
    }

    public void Close()
    {
        if (Agent->IsAgentActive())
        {
            Agent->Hide();
        }
    }

    public uint InBags(uint item, bool hq) => GameRetainerWorld.CountInBags(item, hq);

    public bool OpenStack(uint item, bool hq)
    {
        if ((GameRetainerWorld.FindStack(Pages, item, true) ?? (hq ? null : GameRetainerWorld.FindStack(Pages, item, false))) is not var (page, slot))
        {
            return false;
        }

        AgentInventoryContext.Instance()->OpenForItemSlot(page, slot, 0, Agent->GetAddonId());
        return true;
    }

    public bool ItemMenuOpen => GameRetainerWorld.Ready("ContextMenu", out _);

    public void ChooseTakeAll() => GameRetainerWorld.ChooseMenuRow(TakeAll);
}

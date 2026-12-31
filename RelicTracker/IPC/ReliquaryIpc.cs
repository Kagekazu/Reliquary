using ECommons.EzIpcManager;

namespace RelicTracker.IPC;

// What other plugins can call. Questionable hands its relic quests over with these.
internal sealed class ReliquaryIpc
{
    private readonly PluginUI ui;

    public ReliquaryIpc(PluginUI ui)
    {
        this.ui = ui;
        EzIPC.Init(this, "RelicTracker");
    }

    // The items the quest still needs, or none when it waits on something else.
    [EzIPC] public bool CanContinueQuest(uint quest, uint[] missing) => ui.CanContinueQuest(quest, missing);

    [EzIPC] public bool ContinueQuest(uint quest, uint[] missing) => ui.ContinueQuest(quest, missing);
}

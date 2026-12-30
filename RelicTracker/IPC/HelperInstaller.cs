using ECommons.Reflection;

namespace RelicTracker.IPC;

internal static class HelperInstaller
{
    private const string Punish = "https://love.puni.sh/ment.json";
    private const string PunishDirect = "https://puni.sh/api/plugins";
    private const string Publisher = "https://puni.sh/api/repository/";

    public static readonly Dictionary<string, (string InternalName, string Repo)> Sources = new()
    {
        ["MogVault"] = ("MogVault", Publisher + "knightmore"),
        ["Knightshopper"] = ("Knightshopper", Publisher + "knightmore"),
        ["Artisan"] = ("Artisan", Punish),
        ["Gather & Chill"] = ("GatherChill", Publisher + "ice"),
        ["WahTools"] = ("WahTools", Publisher + "wah"),
        ["Questionable"] = ("Questionable", Punish),
        ["MappingTheRealm"] = ("MappingTheRealm", Punish),
        ["Boss Mod"] = ("BossMod", Publisher + "veyn"),
        ["AutoDuty"] = ("AutoDuty", Publisher + "erdelf"),
        ["BOCCHI"] = ("BOCCHI", "https://raw.githubusercontent.com/OhKannaDuh/plugins/refs/heads/master/manifest.json"),
        ["Ice's Cosmic Exploration"] = ("ICE", Publisher + "ice"),
    };

    public static string? Installing { get; private set; }

    public static string? Failed { get; private set; }

    public static bool IsBlocked(string name) => name == "Boss Mod" && IpcGate.IsLoaded("BossModReborn");

    public static void Enable(string name) => Svc.Commands.ProcessCommand($"/xlenableplugin \"{Sources[name].InternalName}\"");

    public static async Task Install(string name)
    {
        if (Installing is not null)
        {
            return;
        }

        Installing = name;
        Failed = null;
        try
        {
            var (internalName, repo) = Sources[name];

            if (repo == Punish && DalamudReflector.HasRepo(PunishDirect))
            {
                repo = PunishDirect;
            }

            DalamudReflector.AddRepo(repo, true);
            DalamudReflector.SaveDalamudConfig();
            if (!await Task.Run(() => DalamudReflector.AddPlugin(repo, internalName)))
            {
                Failed = name;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[Reliquary] Could not install {Name}.", name);
            Failed = name;
        }
        finally
        {
            Installing = null;
        }
    }
}

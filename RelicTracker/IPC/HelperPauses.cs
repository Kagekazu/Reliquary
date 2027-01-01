namespace RelicTracker.IPC;

// YesAlready answers the same windows Reliquary does, so it waits for the whole run.
internal static class YesAlreadyPause
{
    private const string Key = "YesAlready.StopRequests";
    private const string Name = "Reliquary";

    private static bool _held;
    private static HashSet<string>? _requests;

    public static void Set(bool hold)
    {
        if (hold == _held)
        {
            return;
        }

        _held = hold;
        try
        {
            if (hold)
            {
                _requests = Svc.PluginInterface.GetOrCreateData<HashSet<string>>(Key, () => []);
                _requests.Add(Name);
            }
            else if (_requests is not null)
            {
                _requests.Remove(Name);
                _requests = null;
                Svc.PluginInterface.RelinquishData(Key);
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Warning(ex, "[Reliquary] Couldn't pause or resume YesAlready.");
        }
    }
}

// AutoRetainer answers the same retainer windows, so it waits while Reliquary is at the bell.
internal static class RetainerHelpersPause
{
    private static bool _suppressed;

    public static void Hold()
    {
        try
        {
            var getSuppressed = Svc.PluginInterface.GetIpcSubscriber<bool>("AutoRetainer.GetSuppressed");
            if (getSuppressed.HasFunction && !getSuppressed.InvokeFunc())
            {
                Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed").InvokeAction(true);
                _suppressed = true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Debug(ex, "[Reliquary] Couldn't pause AutoRetainer.");
        }
    }

    public static void Release()
    {
        if (_suppressed)
        {
            _suppressed = false;
            try
            {
                Svc.PluginInterface.GetIpcSubscriber<bool, object>("AutoRetainer.SetSuppressed").InvokeAction(false);
            }
            catch (Exception ex)
            {
                Svc.Log.Debug(ex, "[Reliquary] Couldn't resume AutoRetainer.");
            }
        }
    }
}

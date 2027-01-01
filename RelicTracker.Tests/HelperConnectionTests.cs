using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using ECommons.DalamudServices;
using ECommons.EzIpcManager;
using RelicTracker.IPC;
using Xunit;

namespace RelicTracker.Tests;

public class HelperConnectionTests
{
    private static readonly Assembly Dalamud = typeof(IDalamudPluginInterface).Assembly;
    private static readonly Dictionary<string, object> Channels = [];
    private static readonly List<IExposedPlugin> Plugins = [];

    public class FakeDalamud : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == "GetIpcSubscriber")
            {
                var types = targetMethod.GetGenericArguments();
                var gate = RuntimeHelpers.GetUninitializedObject(Dalamud.GetType($"Dalamud.Plugin.Ipc.Internal.CallGatePubSub`{types.Length}")!.MakeGenericType(types));
                Member(gate, "Channel").SetValue(gate, Channel((string)args![0]!));
                return gate;
            }

            if (targetMethod.Name == "get_AssemblyLocation")
            {
                return new FileInfo(typeof(BossModIpc).Assembly.Location);
            }

            if (targetMethod.Name == "get_InstalledPlugins")
            {
                return Plugins;
            }

            return targetMethod.ReturnType.IsValueType && targetMethod.ReturnType != typeof(void) ? Activator.CreateInstance(targetMethod.ReturnType) : null;
        }
    }

    public class FakePlugin : DispatchProxy
    {
        public string InternalName = "";

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            "get_InternalName" => InternalName,
            "get_IsLoaded" => true,
            _ => throw new NotSupportedException(targetMethod.Name),
        };
    }

    static HelperConnectionTests()
    {
        foreach (var service in new[] { typeof(IDalamudPluginInterface), typeof(IPluginLog) })
        {
            typeof(Svc).GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(property => property.PropertyType == service)
                .SetValue(null, DispatchProxy.Create(service, typeof(FakeDalamud)));
        }
    }

    public HelperConnectionTests() => Unload();

    private static PropertyInfo Member(object target, string name)
    {
        var type = target.GetType();
        while (type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly) is null)
        {
            type = type.BaseType!;
        }

        return type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)!;
    }

    private static object Channel(string name) =>
        Channels.TryGetValue(name, out var channel) ? channel : Channels[name] = Activator.CreateInstance(Dalamud.GetType("Dalamud.Plugin.Ipc.Internal.CallGateChannel")!,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, [name], null)!;

    private static void Offer(string name, Delegate call) =>
        Member(Channel(name), call.Method.ReturnType == typeof(void) ? "Action" : "Func").SetValue(Channel(name), call);

    private static void Send(string name, params object[] message) =>
        Channel(name).GetType().GetMethod("SendMessage", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.Invoke(Channel(name), [message]);

    private static void Load(string internalName)
    {
        var plugin = DispatchProxy.Create<IExposedPlugin, FakePlugin>();
        ((FakePlugin)(object)plugin).InternalName = internalName;
        Plugins.Add(plugin);
    }

    private static void Unload()
    {
        Plugins.Clear();
        foreach (var channel in Channels.Values)
        {
            Member(channel, "Func").SetValue(channel, null);
            Member(channel, "Action").SetValue(channel, null);
        }
    }

    private static T Broken<T>() => throw new InvalidOperationException("broken helper");

    [Fact]
    public void EveryCallIsConnected()
    {
        var connections = typeof(KnightshopperIpc).Assembly.GetTypes().Where(type => type.Namespace == "RelicTracker.IPC")
            .Select(type => (Type: type, Calls: type.GetProperties(BindingFlags.Static | BindingFlags.NonPublic)
                .Where(property => property.GetCustomAttribute<EzIPCAttribute>() is not null).ToList()))
            .Where(entry => entry.Calls.Count > 0).ToList();
        Assert.Equal(12, connections.Count);
        foreach (var (type, calls) in connections)
        {
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            Assert.All(calls, call => Assert.True(call.GetValue(null) is not null, $"{type.Name}.{call.Name}"));
        }
    }

    [Theory]
    [InlineData("{\"UseMogVaultForTotalAmounts\":true}", true)]
    [InlineData("{\"UseMogVaultForTotalAmounts\":false}", false)]
    [InlineData("{\"Version\":1}", false)]
    public void KnightshoppersStorageSettingIsRead(string settings, bool counts) => Assert.Equal(counts, KnightshopperIpc.CountsStorage(settings));

    [Theory]
    [InlineData(6, 4, 0, 10)]
    [InlineData(9, 7, 3, 13)]
    [InlineData(6, 0, 0, 6)]
    [InlineData(6, 1, 2, 6)]
    public void StoredItemsAreAddedToWhatKnightshopperBuysUpTo(uint bagTarget, uint owned, uint bags, uint expected) =>
        Assert.Equal(expected, PluginUI.AddStored(bagTarget, owned, bags));

    [Fact]
    public void ARepeatableQuestDoneBeforeCanStillStart()
    {
        Offer("Questionable.IsQuestAccepted", (string _) => false);
        Offer("Questionable.IsReadyToAcceptQuest", (string _) => false);
        Assert.False(QuestionableIpc.CanStart(4731));

        Offer("Questionable.CanRedoQuest", (string quest) => quest == "4731");
        Assert.True(QuestionableIpc.CanStart(4731));
        Assert.False(QuestionableIpc.CanStart(4732));
    }

    [Fact]
    public void ADoneMessageCountsForTheJobThatWasAskedFor()
    {
        Assert.False(QuestionableIpc.TryStart(361, out _));
        Send("Questionable.QuestCompleted", "361");
        Assert.True(QuestionableIpc.Completed(361));
        Assert.False(QuestionableIpc.Completed(360));
        QuestionableIpc.TryStart(361, out _);
        Assert.False(QuestionableIpc.Completed(361));

        Offer("WahTools.Feesh.Catch", (uint _, int _) => true);
        Assert.True(WahToolsIpc.TryCatch(5, 1, 0, out _));
        Send("WahTools.Feesh.CatchDone", 6u, true);
        Send("WahTools.Feesh.CatchDone", 5u, false);
        Assert.False(WahToolsIpc.Caught());
        Send("WahTools.Feesh.CatchDone", 5u, true);
        Assert.True(WahToolsIpc.Caught());
    }

    [Fact]
    public void MissingHelpersAreNotReadyAndNeverThrow()
    {
        Assert.False(MogVaultIpc.IsReady || ArtisanIpc.SupportsRelicToolLists || KnightshopperIpc.IsReady || GatherChillIpc.IsReady);
        Assert.False(WahToolsIpc.IsReady || QuestionableIpc.IsReady || MappingTheRealmIpc.IsReady || BossModIpc.IsReady);
        Assert.False(BocchiIpc.IsReady || AutoDutyIpc.IsReady || IceIpc.IsReady);
        Assert.False(AutoDutyIpc.IsRunningOurs() || ArtisanIpc.IsCrafting() || GatherChillIpc.IsOwnJobActive() || MappingTheRealmIpc.IsTravelling());
        Assert.Null(QuestionableIpc.StopReason());
    }

    [Fact]
    public async Task AFailedInstallIsReportedAndFreesTheButton()
    {
        await HelperInstaller.Install("AutoDuty");
        Assert.Null(HelperInstaller.Installing);
        Assert.Equal("AutoDuty", HelperInstaller.Failed);
    }

    [Fact]
    public void OnlyBossModIsBlockedByReborn()
    {
        Assert.False(HelperInstaller.IsBlocked("Boss Mod"));
        Load("BossModReborn");
        Assert.True(HelperInstaller.IsBlocked("Boss Mod"));
        Assert.False(HelperInstaller.IsBlocked("AutoDuty"));
    }

    [Fact]
    public void TheOldMappingTheRealmIsTooOldDespiteItsHigherVersion()
    {
        Offer("MappingTheRealm.ApiVersion", () => 10);
        Assert.False(MappingTheRealmIpc.IsReady);

        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.IsPathingForCaller", () => false);
        Assert.False(MappingTheRealmIpc.IsReady);

        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Assert.True(MappingTheRealmIpc.IsReady);
    }

    [Fact]
    public void ATripWaitsForAnotherPluginsWalkButNotForever()
    {
        var walking = true;
        List<uint> trips = [];
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.IsMoving", () => walking);
        Offer("MappingTheRealm.Stop", new Action(() => { }));
        Offer("MappingTheRealm.PathToTerritory", (uint zone, MappingTheRealmIpc.MovementOptions? _) =>
        {
            trips.Add(zone);
            return Task.CompletedTask;
        });

        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(1, out _));
        Assert.True(MappingTheRealmIpc.IsTravelling());
        Assert.Empty(trips);
        walking = false;
        MappingTheRealmIpc.IsTravelling();
        Assert.Equal([1u], trips);

        walking = true;
        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(2, out _));
        Assert.True(MappingTheRealmIpc.IsTravelling());
        typeof(MappingTheRealmIpc).GetField("_walkWaitUntil", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, 0L);
        MappingTheRealmIpc.IsTravelling();
        Assert.Equal([1u, 2u], trips);
    }

    [Fact]
    public void WalksStayInTheZoneAndFateTripsLand()
    {
        List<MappingTheRealmIpc.MovementOptions?> options = [];
        List<(ulong, float, float, bool)> approaches = [];
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.PathToArea", (uint _, Vector3 _, float _, bool _, MappingTheRealmIpc.MovementOptions? option) =>
        {
            options.Add(option);
            return Task.CompletedTask;
        });
        Offer("MappingTheRealm.FollowObject", (ulong id, float min, float max, bool approachOnly, MappingTheRealmIpc.MovementOptions? _) =>
        {
            approaches.Add((id, min, max, approachOnly));
            return Task.CompletedTask;
        });

        Assert.True(MappingTheRealmIpc.TryWalkTo(1, Vector3.Zero, 3, out _));
        Assert.True(MappingTheRealmIpc.TryTravelToArea(1, Vector3.Zero, 3, out _, land: true));
        Assert.True(MappingTheRealmIpc.TryTravelToArea(1, Vector3.Zero, 3, out _));
        Assert.Equal([(true, null), (null, true), (null, null)], options.Select(option => (option?.StayInZone, option?.LandAndDismount)));
        Assert.Equal([(false, false, false), (true, true, true), (true, true, true)], options.Select(option => (option?.UseMount, option?.UseFlight, option?.UseAetherytes)));
        Assert.Equal([(false, false, false), (true, true, true), (true, true, true)], options.Select(option => (option?.UseAethernet, option?.UseWarps, option?.UseChocoboPorter)));
        Assert.All(options, option => Assert.Equal((true, 0u, 30u), (option?.UseSprint, option?.MinMountDistance, option?.MinRunDistance)));
        Assert.All(options, option => Assert.Equal((true, 1u, 0), (option?.UseMountRoulette, option?.MountId, option?.MinimumGilReserve)));

        Assert.True(MappingTheRealmIpc.TryApproach(5, 3, 12, out _));
        Assert.Equal([(5ul, 3f, 12f, true)], approaches);
    }

    [Fact]
    public void TheTripClockStandsStillWhileTheZoneIsMapped()
    {
        var building = true;
        TaskCompletionSource trip = new();
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.Stop", new Action(() => { }));
        Offer("MappingTheRealm.GetMeshStatus", () => (1u, false, false, false, building, 0.42f));
        Offer("MappingTheRealm.PathToTerritory", (uint _, MappingTheRealmIpc.MovementOptions? _) => trip.Task);

        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(1, out _));
        Assert.Equal(42, MappingTheRealmIpc.MapProgress);
        var started = MappingTheRealmIpc.TripClock();
        Thread.Sleep(50);
        Assert.Equal(started, MappingTheRealmIpc.TripClock());

        building = false;
        MappingTheRealmIpc.TripClock();
        Thread.Sleep(50);
        Assert.True(MappingTheRealmIpc.TripClock() > started);
        Assert.Null(MappingTheRealmIpc.MapProgress);
        trip.SetResult();
        Assert.False(MappingTheRealmIpc.IsTravelling());
    }

    [Fact]
    public void ANewTripWaitsUntilTheStoppedOneHasEnded()
    {
        List<(uint Zone, TaskCompletionSource Done)> trips = [];
        var stops = 0;
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.Stop", new Action(() => stops++));
        Offer("MappingTheRealm.PathToTerritory", (uint zone, MappingTheRealmIpc.MovementOptions? _) =>
        {
            TaskCompletionSource done = new();
            var busy = trips.Any(trip => !trip.Done.Task.IsCompleted);
            trips.Add((zone, done));
            return busy ? Task.FromException(new InvalidOperationException("already executing a route")) : done.Task;
        });

        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(1, out _));
        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(2, out _));
        Assert.True(MappingTheRealmIpc.IsTravelling());
        Assert.Equal((1, 1), (trips.Count, stops));

        trips[0].Done.SetCanceled();
        Assert.True(MappingTheRealmIpc.IsTravelling());
        Assert.Null(MappingTheRealmIpc.RouteError());
        Assert.Equal([1u, 2u], trips.Select(trip => trip.Zone));

        MappingTheRealmIpc.StopOurs();
        Assert.False(MappingTheRealmIpc.IsTravelling());
        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(3, out _));
        MappingTheRealmIpc.StopOurs();
        trips[1].Done.SetCanceled();
        Assert.False(MappingTheRealmIpc.IsTravelling());
        Assert.Equal(2, trips.Count);

        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(4, out _));
        trips[2].Done.SetResult();
        stops = 0;
        MappingTheRealmIpc.StopOurs();
        Assert.Equal(0, stops);

        Assert.True(MappingTheRealmIpc.TryTravelToTerritory(5, out _));
        trips[3].Done.SetCanceled();
        Assert.True(MappingTheRealmIpc.RouteStopped);
        MappingTheRealmIpc.StopOurs();
        Assert.Equal((false, null), (MappingTheRealmIpc.RouteStopped, MappingTheRealmIpc.RouteError()));
    }

    [Theory]
    [InlineData("Failed", 1u, false, false, new[] { 8f, 8f })]
    [InlineData("Failed", 1u, false, true, new[] { 8f, 4f })]
    [InlineData("NoRoute", 1u, false, true, new[] { 8f })]
    [InlineData("Failed", 2u, false, true, new[] { 8f })]
    [InlineData("Failed", 1u, true, true, new[] { 8f })]
    public void ATripThatBreaksInItsOwnZoneIsMadeOnceMore(string code, uint zone, bool combat, bool land, float[] circles)
    {
        List<(float Radius, bool? Land)> made = [];
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.PathToArea", (uint _, Vector3 _, float radius, bool _, MappingTheRealmIpc.MovementOptions? option) =>
        {
            made.Add((radius, option?.LandAndDismount));
            return Task.FromException(new InvalidOperationException("no landing") { Data = { ["MappingTheRealm.Code"] = code } });
        });
        var (here, fighting) = (MappingTheRealmIpc.Zone, MappingTheRealmIpc.InCombat);
        (MappingTheRealmIpc.Zone, MappingTheRealmIpc.InCombat) = (() => zone, () => combat);
        try
        {
            Assert.True(MappingTheRealmIpc.TryTravelToArea(1, Vector3.Zero, 8, out _, land: land));
            Assert.Equal(circles.Length > 1 ? null : "no landing", MappingTheRealmIpc.RouteError());
            for (var tick = 0; tick < 5; tick++)
            {
                MappingTheRealmIpc.IsTravelling();
            }

            Assert.Equal(circles.Select(radius => (radius, land ? true : (bool?)null)), made);
            Assert.Equal("no landing", MappingTheRealmIpc.RouteError());
        }
        finally
        {
            MappingTheRealmIpc.StopOurs();
            (MappingTheRealmIpc.Zone, MappingTheRealmIpc.InCombat) = (here, fighting);
        }
    }

    [Theory]
    [InlineData(true, 0, 3, new float[0], new[] { 2f }, null)]
    [InlineData(true, 4, 3, new[] { 15f }, new[] { 6f }, null)]
    [InlineData(false, 9, 3, new[] { 15f }, new float[0], "no way there")]
    public async Task AnNpcTripEndsOnTheFirstRandomSpotThatCanBeReached(bool arrives, int blocked, int offered, float[] firstTrips, float[] walks, string? error)
    {
        List<float> approaches = [];
        List<Vector3> spots = [];
        List<bool?> queued = [];
        List<bool?> replaces = [];
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.PathToInteractableById", (uint _, uint _, float range, MappingTheRealmIpc.MovementOptions? option) =>
        {
            approaches.Add(range);
            queued.Add(option?.QueueIfBusy);
            return arrives ? Task.CompletedTask : Task.FromException(new InvalidOperationException("no way there"));
        });
        Offer("MappingTheRealm.CalculatePath", (Vector3 from, Vector3 spot, bool _, CancellationToken _) => Task.FromResult<Vector3[]>([spot.X > blocked ? spot : from]));
        Offer("MappingTheRealm.PathToArea", (uint _, Vector3 spot, float _, bool _, MappingTheRealmIpc.MovementOptions? option) =>
        {
            spots.Add(spot);
            queued.Add(option?.QueueIfBusy);
            replaces.Add(option?.ReplaceOwnRoute);
            return Task.CompletedTask;
        });
        var (zone, here, framework) = (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework);
        Task? trip = null;
        (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework) = (() => 1, () => new Vector3(-10, 0, 0), work => trip = work());
        try
        {
            Assert.True(MappingTheRealmIpc.TryTravelToNpc(1, 5, null, () => Enumerable.Range(1, offered).Select(x => new Vector3(x * 2, 0, 0)), out _));
            await Task.WhenAny(trip!);
            Assert.Equal(firstTrips, approaches);
            Assert.Equal(walks, spots.Select(spot => spot.X));
            Assert.All(queued.Concat(replaces), one => Assert.True(one));
            Assert.Equal((false, error), (MappingTheRealmIpc.IsTravelling(), MappingTheRealmIpc.RouteError()));
        }
        finally
        {
            MappingTheRealmIpc.StopOurs();
            (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework) = (zone, here, framework);
        }
    }

    [Fact]
    public async Task AStoppedNpcTripNeverWalksOnToItsSpot()
    {
        TaskCompletionSource<Vector3[]> path = new();
        var walks = 0;
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.Stop", new Action(() => { }));
        Offer("MappingTheRealm.PathToInteractableById", (uint _, uint _, float _, MappingTheRealmIpc.MovementOptions? _) => Task.CompletedTask);
        Offer("MappingTheRealm.CalculatePath", (Vector3 _, Vector3 _, bool _, CancellationToken _) => path.Task);
        Offer("MappingTheRealm.PathToArea", (uint _, Vector3 _, float _, bool _, MappingTheRealmIpc.MovementOptions? _) =>
        {
            walks++;
            return Task.CompletedTask;
        });
        var (zone, here, framework) = (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework);
        Task? trip = null;
        (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework) = (() => 1, () => Vector3.Zero, work => trip = work());
        try
        {
            Assert.True(MappingTheRealmIpc.TryTravelToNpc(1, 5, null, () => [Vector3.One], out _));
            Assert.True(MappingTheRealmIpc.IsTravelling());
            MappingTheRealmIpc.StopOurs();
            path.SetResult([Vector3.One]);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => trip!);
            Assert.Equal((0, false), (walks, MappingTheRealmIpc.IsTravelling()));
        }
        finally
        {
            (MappingTheRealmIpc.Zone, MappingTheRealmIpc.Here, MappingTheRealmIpc.OnFramework) = (zone, here, framework);
        }
    }

    [Fact]
    public void ATeleportWaitsForItsPauseAndCanBeStoppedInIt()
    {
        List<uint> visits = [];
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.VisitWorld", (uint world) =>
        {
            visits.Add(world);
            return Task.CompletedTask;
        });
        MappingTheRealmIpc.TeleportPause = () => 60_000;
        MappingTheRealmIpc.InCombat = () => false;
        try
        {
            Assert.True(MappingTheRealmIpc.TryVisitWorld(1, out _));
            Assert.Equal((true, true, true), (MappingTheRealmIpc.IsTravelling(), MappingTheRealmIpc.Pausing, MappingTheRealmIpc.PauseLeftMs > 50_000));
            Assert.Empty(visits);

            MappingTheRealmIpc.StopOurs();
            Assert.Equal((false, false), (MappingTheRealmIpc.IsTravelling(), MappingTheRealmIpc.Pausing));

            MappingTheRealmIpc.TeleportPause = () => 0;
            Assert.True(MappingTheRealmIpc.TryVisitWorld(2, out _));
            Assert.Equal([2u], visits);
        }
        finally
        {
            MappingTheRealmIpc.TeleportPause = null;
            MappingTheRealmIpc.StopOurs();
        }
    }

    [Fact]
    public void ATeleportWaitsOutCombatAndIsAskedForAgainWhenAnAttackStopsIt()
    {
        List<TaskCompletionSource> trips = [];
        var combat = true;
        Offer("MappingTheRealm.ApiVersion", () => 1);
        Offer("MappingTheRealm.StopAsync", () => Task.CompletedTask);
        Offer("MappingTheRealm.VisitWorld", (uint _) =>
        {
            trips.Add(new());
            return trips[^1].Task;
        });
        MappingTheRealmIpc.TeleportPause = () => 0;
        MappingTheRealmIpc.InCombat = () => combat;
        try
        {
            Assert.True(MappingTheRealmIpc.TryVisitWorld(1, out _));
            Assert.True(MappingTheRealmIpc.IsTravelling());
            Assert.Empty(trips);

            combat = false;
            Assert.True(MappingTheRealmIpc.IsTravelling());
            Assert.Single(trips);

            combat = true;
            trips[0].SetException(new InvalidOperationException("in combat"));
            Assert.True(MappingTheRealmIpc.IsTravelling());
            Assert.Null(MappingTheRealmIpc.RouteError());

            combat = false;
            Thread.Sleep(1_100);
            Assert.True(MappingTheRealmIpc.IsTravelling());
            Assert.Equal(2, trips.Count);

            trips[1].SetException(new InvalidOperationException("no route"));
            Assert.False(MappingTheRealmIpc.IsTravelling());
            Assert.Equal("no route", MappingTheRealmIpc.RouteError());
        }
        finally
        {
            MappingTheRealmIpc.TeleportPause = null;
            MappingTheRealmIpc.StopOurs();
        }
    }

    [Theory]
    [InlineData(true, "BossMod")]
    [InlineData(false, "BossModReborn")]
    [InlineData(false, "BossMod", "BossModReborn")]
    public void BossModRebornIsNeverTakenForBossMod(bool ready, params string[] loaded)
    {
        Offer("BossMod.Presets.SetActive", (string _) => true);
        Assert.False(BossModIpc.IsReady);

        Array.ForEach(loaded, Load);
        Assert.Equal(ready, BossModIpc.IsReady);
    }

    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    public void SkippyOnlyCountsWhenItSkipsThePraetorium(bool enabled, bool roulette, bool exempt, bool skipped)
    {
        Assert.False(SkippyIpc.PraetoriumSkipped);

        Load("Skippy");
        Offer("Skippy.GetConfig", () => new Dictionary<string, bool> { ["IsEnabled"] = enabled, ["SkipMSQRoulette"] = roulette, ["ExemptPrae"] = exempt });
        Assert.Equal(skipped, SkippyIpc.PraetoriumSkipped);
    }

    [Fact]
    public void PausingBossModKeepsThePlayersPresetsOffUntilTheEnd()
    {
        Load("BossMod");
        List<string> active = ["Mine"];
        Offer("BossMod.Presets.Create", (string _, bool _) => true);
        Offer("BossMod.Presets.Delete", (string _) => true);
        Offer("BossMod.Presets.GetForceDisabled", () => false);
        Offer("BossMod.Presets.GetActiveList", () => active.ToList());
        Offer("BossMod.Presets.SetActive", (string name) => { active = [name]; return true; });
        Offer("BossMod.Presets.SetActiveList", (List<string> names) => { active = names; return true; });
        Offer("BossMod.Presets.Deactivate", (string name) => active.Remove(name));

        Assert.True(BossModIpc.TryActivateLevePreset(out _));
        BossModIpc.PausePreset(true);
        Assert.Empty(active);
        BossModIpc.PausePreset(false);
        Assert.Equal([BossModIpc.LevePreset], active);
        BossModIpc.PausePreset(true);
        BossModIpc.DeactivatePreset();
        Assert.Equal(["Mine"], active);
    }

    [Fact]
    public void AStartThatThrowsIsNeverTakenForStarted()
    {
        Offer("Knightshopper.ApiVersion", () => 7);
        Offer("Knightshopper.Purchase.StartItems", (int _, (uint, uint)[] _) => Broken<(int, Guid, string)>());
        Offer("Knightshopper.List.SyncShoppingList", (int _, string _, (uint, uint)[] _) => Broken<(int, Guid, string)>());
        Assert.False(KnightshopperIpc.TryStartItems(KnightshopperCurrency.Gil, [(1, 1)], out _, out _));
        Assert.Null(KnightshopperIpc.ActiveOperation);
        Assert.False(KnightshopperIpc.SyncList(KnightshopperCurrency.Gil, "list", [(1, 1)]).Saved);

        Offer("GatherChill.ApiVersion", () => 6);
        Offer("GatherChill.StartListJob", (string _, (uint, int)[] _) => Broken<(int, Guid, string)>());
        Assert.False(GatherChillIpc.TryStartJob([(1, 1)], out _));

        Offer("Artisan.GetRelicToolListId", (int step, uint slot) => 900_000u + ((uint)step * 10) + slot);
        Offer("Artisan.StartListById", new Action<int>(_ => Broken<int>()));
        Assert.False(ArtisanIpc.TryStartRelicToolList("Lucis", 0, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void AllItemsGoToGatherAndChillAsOneJob()
    {
        List<(uint, int)[]> jobs = [];
        Offer("GatherChill.ApiVersion", () => 6);
        Offer("GatherChill.StartListJob", (string _, (uint, int)[] items) =>
        {
            jobs.Add(items);
            return (0, Guid.NewGuid(), string.Empty);
        });
        Assert.True(GatherChillIpc.TryStartJob([(1, 10), (2, 5)], out _));
        Assert.Equal([(1u, 10), (2u, 5)], Assert.Single(jobs));
        Assert.Equal((0, 15), GatherChillIpc.JobProgress());
    }

    [Fact]
    public void AFailedQuestionIsNotAnAnswer()
    {
        Offer("Knightshopper.ApiVersion", () => 7);
        Offer("Knightshopper.Purchase.GetStatus", (Guid _) => Broken<(int, int, int, uint, string)>());
        Assert.Null(KnightshopperIpc.GetStatus(Guid.NewGuid()));

        Offer("GatherChill.ApiVersion", () => 6);
        Offer("GatherChill.CanGather", (uint _) => Broken<bool>());
        Assert.False(GatherChillIpc.CanGather(77));
        Offer("GatherChill.CanGather", (uint _) => true);
        Assert.True(GatherChillIpc.CanGather(77));

        Offer("AutoDuty.PushConfigOverrides", (object _) => true);
        Offer("AutoDuty.Run", (uint _, int _, bool _) => { });
        Offer("AutoDuty.IsStopped", () => false);
        Assert.True(AutoDutyIpc.TryRun(1, "Support", false, out _));
        Offer("AutoDuty.IsStopped", () => Broken<bool>());
        Assert.False(AutoDutyIpc.IsRunningOurs());
    }

    [Fact]
    public void AnArtisanWithoutTheWeaponListsStillCraftsToolParts()
    {
        Offer("Artisan.GetRelicToolListId", (int step, uint _) => step <= 16 ? 900_130u : 0u);
        Assert.True(ArtisanIpc.SupportsRelicToolLists);
        Assert.True(ArtisanIpc.TryGetRelicToolListId("Lucis", 0, out _));
        Assert.False(ArtisanIpc.TryGetRelicToolListId("Zodiac", 8, out _));
    }

    [Fact]
    public void AReloadedHelperIsPickedUpAgain()
    {
        Offer("GatherChill.ApiVersion", () => 6);
        Assert.True(GatherChillIpc.IsReady);
        Unload();
        Assert.False(GatherChillIpc.IsReady);
        Offer("GatherChill.ApiVersion", () => 6);
        Assert.True(GatherChillIpc.IsReady);
    }

    [Fact]
    public void AnAutoDutyThatUnloadsMidRunCountsAsStopped()
    {
        Offer("AutoDuty.PushConfigOverrides", (object _) => true);
        Offer("AutoDuty.Run", (uint _, int _, bool _) => { });
        Offer("AutoDuty.IsStopped", () => false);
        Assert.True(AutoDutyIpc.TryRun(1, "Support", false, out _));
        Assert.True(AutoDutyIpc.IsRunningOurs());
        Unload();
        Assert.False(AutoDutyIpc.IsRunningOurs());
    }

    [Fact]
    public void ABuyReportsItsOwnStatus()
    {
        var operation = Guid.NewGuid();
        Offer("Knightshopper.ApiVersion", () => 7);
        Offer("Knightshopper.Purchase.StartItems", (int _, (uint, uint)[] _) => (0, operation, "ok"));
        Offer("Knightshopper.Purchase.GetStatus", (Guid _) => (1, 0, 1, 5u, "buying"));
        Assert.True(KnightshopperIpc.TryStartItems(KnightshopperCurrency.Gil, [(1, 1)], out var started, out _));
        Assert.Equal(operation, started);
        Assert.Equal(KnightshopperPurchaseState.Running, KnightshopperIpc.GetStatus(started)!.Value.State);
        KnightshopperIpc.ClearActive();
    }

    [Fact]
    public async Task ANamedVendorGetsTheOneItem()
    {
        Offer("Knightshopper.ApiVersion", () => 6);
        Assert.False(KnightshopperIpc.IsReady);
        Offer("Knightshopper.ApiVersion", () => 7);
        Assert.True(KnightshopperIpc.IsReady);
        Assert.Null(await KnightshopperIpc.NearestVendor(KnightshopperCurrency.Scrip, 5));
        Offer("Knightshopper.Vendor.FindClosestVendor", (int currency, uint item, int sub, CancellationToken _) =>
            Task.FromResult<(uint, uint, uint, uint, Vector3, int)?>((currency, item, sub) == (6, 5u, -1) ? (50, 1, 2, 819, Vector3.Zero, 0) : null));
        Assert.Equal(50u, await KnightshopperIpc.NearestVendor(KnightshopperCurrency.Scrip, 5));

        Offer("Knightshopper.Purchase.StartItemFromVendor", (int currency, uint item, uint total, uint vendor) =>
            (currency, item, total, vendor) == (6, 5u, 9u, 50u) ? (0, Guid.NewGuid(), "ok") : (7, Guid.Empty, "wrong"));
        Assert.True(KnightshopperIpc.TryStartItems(KnightshopperCurrency.Scrip, [(5, 9)], out _, out _, 50));
        KnightshopperIpc.ClearActive();
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void QuestionableRunsRelicDutiesOnlyWithBothOptionsOn(bool autoDuty, bool unsynced, bool expected) =>
        Assert.Equal(expected, QuestionableSettings.RunsDuties(
            $$"""{ "Duties": { "RunInstancedContentWithAutoDuty": {{(autoDuty ? "true" : "false")}}, "RunUnsynced": {{(unsynced ? "true" : "false")}} } }"""));

    [Theory]
    [InlineData("""{ "Fighter": 0, "FightJob": 31, "AfterHunt": 2 }""", false, true, true)]
    [InlineData("""{ "Fighter": 1, "FightJob": 0, "AfterHunt": 0 }""", true, false, false)]
    [InlineData("{}", false, false, false)]
    public void ReadsWhatAHuntWouldDo(string settings, bool bossMod, bool swaps, bool leaves) =>
        Assert.Equal(new HunterSettings(bossMod, swaps, leaves), HunterSettings.Read(settings));
}

using System.Numerics;
using System.Threading;
using ECommons.EzIpcManager;
using RelicTracker.Resources.Integrations;
using RelicTracker.Runner;

namespace RelicTracker.IPC;

internal static class MappingTheRealmIpc
{
    private const string InternalName = "MappingTheRealm";

    [EzIPC] private static Func<int> ApiVersion { get; set; } = null!;
    [EzIPC] private static Func<uint, uint, float, MovementOptions?, Task?> PathToInteractableById { get; set; } = null!;
    [EzIPC] private static Func<uint, Vector3, uint, float, MovementOptions?, Task?> PathToInteractable { get; set; } = null!;
    [EzIPC] private static Func<uint, Vector3, float, bool, MovementOptions?, Task?> PathToArea { get; set; } = null!;
    [EzIPC] private static Func<uint, MovementOptions?, Task?> PathToTerritory { get; set; } = null!;
    [EzIPC] private static Func<uint[], MovementOptions?, Task?> PathToNearestEobj { get; set; } = null!;
    [EzIPC] private static Func<uint[], MovementOptions?, Task?> PathToNearestEnpc { get; set; } = null!;
    [EzIPC] private static Func<ulong, float, float, bool, MovementOptions?, Task?> FollowObject { get; set; } = null!;
    [EzIPC] private static Func<uint, Task?> VisitWorld { get; set; } = null!;
    [EzIPC] private static Func<Vector3, bool, float, Vector3?> GetFloor { get; set; } = null!;
    [EzIPC] private static Func<Vector3, Vector3, bool, CancellationToken, Task<Vector3[]>?> CalculatePath { get; set; } = null!;
    [EzIPC] private static Func<bool> CanFly { get; set; } = null!;
    [EzIPC] private static Func<bool> IsMoving { get; set; } = null!;
    [EzIPC] private static Func<bool> IsPathfinding { get; set; } = null!;
    [EzIPC] private static Func<(uint TerritoryId, bool GroundReady, bool FlightReady, bool JumpsReady, bool IsBuilding, float Progress)> GetMeshStatus { get; set; } = null!;
    [EzIPC] private static Action Stop { get; set; } = null!;
    private const long StopWaitMs = 5_000;
    private const long WalkWaitMs = 5_000;
    private static Task? _route;
    private static Task? _stopped;
    private static long _stoppedAt;
    private static Func<Task?>? _next;
    private static string? _nextError;
    private static long _pausedUntil;
    private static long? _walkWaitUntil;
    private static long _mapBuildMs;
    private static long? _mapBuildSeen;
    private const int MaxCombatRetries = 3;
    private const long CombatRetryMs = 1_000;
    private static Func<Task?>? _teleport;
    private static bool _attacked;
    private static int _retries;
    private const string RouteBroke = "Failed";
    private static (Func<Task?> Start, Func<bool> LeavesZone)? _again;
    private static readonly MovementOptions Queued = new() { QueueIfBusy = true };
    private static CancellationTokenSource _spotWalk = new();

    static MappingTheRealmIpc() => EzIPC.Init(typeof(MappingTheRealmIpc), InternalName, SafeWrapper.AnyException);

    public static bool IsEnabled => IpcGate.IsLoaded(InternalName);

    public static bool IsReady => ApiVersion() > 0 && IpcGate.HasFunction("MappingTheRealm.StopAsync");

    public static bool VisitingWorld { get => field && IsTravelling(); private set; }

    public static Func<long>? TeleportPause { get; set; }

    public static Func<bool> InCombat { get; set; } = () => Svc.Condition[Dalamud.Game.ClientState.Conditions.ConditionFlag.InCombat];

    public static Func<uint> Zone { get; set; } = () => Svc.ClientState.TerritoryType;

    public static Func<Vector3?> Here { get; set; } = () => Svc.Objects.LocalPlayer?.Position;

    public static Func<Func<Task>, Task> OnFramework { get; set; } = work => Svc.Framework.Run(work);

    public static bool Pausing => _next is not null && _pausedUntil != 0;

    public static long PauseLeftMs => Pausing ? Math.Max(0, _pausedUntil - Environment.TickCount64) : 0;

    public static bool StandingStill => _route is { IsCompleted: false } && !SomeoneWalks;

    public static int? MapProgress => _route is { IsCompleted: false } && GetMeshStatus() is { IsBuilding: true, GroundReady: false } map
        ? (int)(Math.Clamp(map.Progress, 0f, 1f) * 100) : null;

    public static long TripClock()
    {
        var now = Environment.TickCount64;
        long? building = MapProgress is null ? null : now;
        _mapBuildMs += building - _mapBuildSeen ?? 0;
        _mapBuildSeen = building;
        return now - _mapBuildMs;
    }

    public static bool TryVisitWorld(uint worldId, out string? error) =>
        VisitingWorld = TryRoute(() => VisitWorld(worldId), out error, LeavesZone);

    public static Vector3? Floor(Vector3 point) => GetFloor(point, false, StandingSpot.FloorSearch);

    public static bool TryTravelToNpc(uint territoryId, uint dataId, Vector3? seen, Func<IEnumerable<Vector3>> spots, out string? error) =>
        TryRoute(() => WalkToSpot(territoryId, dataId, seen, spots), out error, () => LeavesFor(territoryId));

    private static Task WalkToSpot(uint territoryId, uint dataId, Vector3? seen, Func<IEnumerable<Vector3>> spots)
    {
        _spotWalk = new();
        var token = _spotWalk.Token;
        return OnFramework(() => StandingSpot.Walk(
            () => Started(seen is { } position ? PathToArea(territoryId, position, StandingSpot.ApproachRange, true, Queued)
                : PathToInteractableById(territoryId, dataId, StandingSpot.ApproachRange, Queued)),
            () => GetMeshStatus() is { IsBuilding: true, GroundReady: false },
            spots,
            spot => LengthTo(spot, token),
            spot => Started(PathToArea(territoryId, spot, StandingSpot.Reach, true, Queued with { ReplaceOwnRoute = true, StayInZone = true, LandAndDismount = true })),
            IntegrationsStrings.NoSpotNearNpc, token));
    }

    private static Task<float?> LengthTo(Vector3 spot, CancellationToken token) => Here() is { } here
        ? StandingSpot.LengthTo(fly => CalculatePath(here, spot, fly, token) ?? Task.FromResult<Vector3[]>([]), here, spot, CanFly())
        : Task.FromResult<float?>(null);

    private static Task Started(Task? route) =>
        route ?? Task.FromException(new InvalidOperationException(IntegrationsStrings.MappingTheRealmDidntStartTheRoute));

    public static bool TryTravelToObject(uint territoryId, Vector3 position, uint dataId, float range, out string? error) =>
        TryRoute(() => PathToInteractable(territoryId, position, dataId, range, Queued), out error, () => LeavesFor(territoryId));

    public static bool TryTravelToArea(uint territoryId, Vector3 center, float radius, out string? error, bool includeHeight = false, bool land = false)
    {
        var options = land ? Queued with { LandAndDismount = true } : Queued;
        // MappingTheRealm takes the nearest ground, so the same circle leads back to the spot where it couldn't land.
        return TryRoute(() => PathToArea(territoryId, center, radius, includeHeight, options), out error, () => LeavesFor(territoryId),
            () => PathToArea(territoryId, center, land ? radius / 2 : radius, includeHeight, options));
    }

    public static bool TryWalkTo(uint territoryId, Vector3 center, float radius, out string? error, bool includeHeight = false) =>
        TryRoute(() => PathToArea(territoryId, center, radius, includeHeight, Queued with { StayInZone = true, UseMount = false, UseFlight = false, UseAetherytes = false, UseAethernet = false, UseWarps = false, UseChocoboPorter = false }), out error);

    public static bool TryApproach(ulong objectId, float reach, float gap, out string? error) =>
        TryRoute(() => FollowObject(objectId, reach, gap, true, Queued), out error);

    public static bool TryTravelToTerritory(uint territoryId, out string? error) =>
        TryRoute(() => PathToTerritory(territoryId, Queued), out error, () => LeavesFor(territoryId));

    public static bool TryTravelToNearestObject(uint[] dataIds, out string? error) =>
        TryRoute(() => PathToNearestEobj(dataIds, Queued), out error, LeavesZone);

    public static bool TryTravelToNearestNpc(uint[] dataIds, out string? error) =>
        TryRoute(() => PathToNearestEnpc(dataIds, Queued), out error, LeavesZone);

    private static bool LeavesZone() => true;

    private static bool LeavesFor(uint territory) => territory != Zone();

    private static bool TryRoute(Func<Task?> start, out string? error, Func<bool>? teleports = null, Func<Task?>? retry = null)
    {
        error = null;
        VisitingWorld = false;
        if (!IsReady)
        {
            error = ApiVersion() > 0 ? IntegrationsStrings.MappingTheRealmIsTooOld : IntegrationsStrings.MappingTheRealmIsntLoaded;
            return false;
        }

        // MappingTheRealm refuses a route while another one is running or still stopping.
        if (IsTravelling())
        {
            StopOurs();
        }

        (_nextError, _walkWaitUntil) = (null, null);
        var leaves = TeleportPause is not null && teleports?.Invoke() == true;
        var pause = leaves ? TeleportPause!() : 0;
        (_teleport, _attacked, _retries) = (leaves ? start : null, false, 0);
        _again = teleports is null ? null : (retry ?? start, teleports);
        _pausedUntil = pause > 0 || (leaves && InCombat()) ? Environment.TickCount64 + pause : 0;
        if (_pausedUntil != 0 || Stopping || SomeoneWalks)
        {
            (_route, _next) = (null, start);
            return true;
        }

        return Begin(start, out error);
    }

    private static bool Stopping => _stopped is { IsCompleted: false } && Environment.TickCount64 - _stoppedAt < StopWaitMs;

    private static bool SomeoneWalks => IsMoving() || IsPathfinding();

    private static bool Begin(Func<Task?> start, out string? error)
    {
        error = null;
        if (start() is not { } route)
        {
            error = IntegrationsStrings.MappingTheRealmDidntStartTheRoute;
            return false;
        }

        route.ContinueWith(static task => _ = task.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        _route = route;
        return true;
    }

    public static bool IsTravelling()
    {
        if (_next is { } next)
        {
            // The game refuses a teleport in combat, and that would end the step.
            if (Stopping || (_pausedUntil != 0 && (Environment.TickCount64 < _pausedUntil || InCombat())))
            {
                return true;
            }

            // MappingTheRealm refuses a route while it walks for another plugin.
            if (SomeoneWalks && Environment.TickCount64 < (_walkWaitUntil ??= Environment.TickCount64 + WalkWaitMs))
            {
                return true;
            }

            _next = null;
            Begin(next, out _nextError);
        }

        if (_teleport is { } again && _route is { } route)
        {
            _attacked |= !route.IsCompletedSuccessfully && InCombat();
            if (route.IsFaulted && _attacked && _retries < MaxCombatRetries)
            {
                _retries++;
                (_route, _next, _attacked, _pausedUntil) = (null, again, false, Environment.TickCount64 + CombatRetryMs);
                return true;
            }
        }

        if (_again is { } trip && _route is { IsFaulted: true } broken)
        {
            _again = null;
            if (broken.Exception!.GetBaseException().Data["MappingTheRealm.Code"] is RouteBroke && !InCombat() && !trip.LeavesZone())
            {
                (_route, _next, _pausedUntil, _walkWaitUntil) = (null, trip.Start, 0, null);
                return true;
            }
        }

        return _route is { IsCompleted: false };
    }

    public static string? RouteError() => IsTravelling() ? null : _nextError ?? _route switch
    {
        { IsFaulted: true } route => route.Exception?.GetBaseException().Message,
        { IsCanceled: true } => IntegrationsStrings.MappingTheRealmRouteStopped,
        _ => null,
    };

    public static bool RouteStopped => _route is { IsCanceled: true };

    public static void StopOurs()
    {
        var route = _route;
        (_next, _nextError, _route, _teleport, _again) = (null, null, null, null, null);
        _spotWalk.Cancel();
        if (route is { IsCompleted: false })
        {
            (_stopped, _stoppedAt) = (route, Environment.TickCount64);
            Stop();
        }
    }

    // From MappingTheRealm's docs/MovementOptions.cs (via Questionable); null leaves its own settings.
    internal sealed record MovementOptions
    {
        public bool? QueueIfBusy { get; init; }
        public bool? ReplaceOwnRoute { get; init; }
        public bool? StayInZone { get; init; }
        public bool? LandAndDismount { get; init; }
        public string? Profile { get; init; }
        // MappingTheRealm's own defaults, or a player who changed one there gets no route.
        public bool? PreferCheapest { get; init; } = false;
        public bool? PreferFastest { get; init; } = false;
        public int? MinimumPaidTravelSavingsSeconds { get; init; } = 0;
        public bool? UseMount { get; init; } = true;
        public bool? UseMountRoulette { get; init; } = true;
        public uint? MountId { get; init; } = 1;
        public bool? UseFlight { get; init; } = true;
        public bool? UseJumps { get; init; } = true;
        public bool? UseSprint { get; init; } = true;
        public uint? MinMountDistance { get; init; } = 0;
        public uint? MinRunDistance { get; init; } = 30;
        public bool? UseAetherytes { get; init; } = true;
        public bool? UseAethernet { get; init; } = true;
        public bool? UseWarps { get; init; } = true;
        public bool? UseChocoboPorter { get; init; } = true;
        public bool? UseConnectionCheck { get; init; } = true;
        public int? MinimumGilReserve { get; init; } = 0;
        public uint[]? ExcludedAetheryteIds { get; init; } = [];
    }
}

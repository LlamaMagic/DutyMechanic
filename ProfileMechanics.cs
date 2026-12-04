using ff14bot;
using ff14bot.Behavior;
using ff14bot.Directors;
using ff14bot.Managers;
using ff14bot.NeoProfile;
using ff14bot.NeoProfiles;
using DutyMechanic.Managers;
using DutyMechanic.Logging;
using Buddy.Coroutines;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace DutyMechanic;

/// <summary>
/// Registration of mechanic callbacks supplied by the current OrderBot profile.
/// This source is compiled into DutyMechanic itself; no contracts assembly is required.
/// </summary>
/// <remarks>
/// Call from the bot thread. Built-in encounters, including protected floor logic,
/// remain ineligible for profile registration.
/// Registration proves integration, not authorization: PandaAuth still owns profile delivery.
/// </remarks>
public static class ProfileMechanics
{
    /// <summary>Version of the profile mechanic registration contract.</summary>
    public static int ApiVersion => 1;

    /// <summary>Checks the shared NPC party roster for profile-owned encounters.</summary>
    public static bool IsDutySupportPartyMember(uint npcId)
        => Data.PartyMembers.AllPartyMemberIds.Contains((Data.PartyMemberId)npcId);

    private static readonly object Gate = new();
    private static int _nextId;
    private static Registration _current;
    private static Registration _pendingRelease;
    private static bool _releasing;
    private static bool _runtimeEnabled;

    /// <summary>Registers the active profile's mechanic callback for the entered duty, across profile loads.</summary>
    /// <param name="zoneId">Nonzero territory with no built-in DutyMechanic handler.</param>
    /// <param name="runAsync">Cooperative bot-thread callback. Observe cancellation and never own a second movement channel.</param>
    /// <param name="cleanup">Releases only this registration's state; must not register a successor during cleanup.</param>
    /// <returns>An idempotent lease. Disposing an old lease cannot remove a newer registration.</returns>
    /// <exception cref="InvalidOperationException">No profile is active, a built-in handler exists, or another registration is active/releasing.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The territory is zero.</exception>
    /// <exception cref="ArgumentNullException">A callback is missing.</exception>
    public static IDisposable Register(ushort zoneId, Func<CancellationToken, Task<bool>> runAsync, Action cleanup)
        => RegisterCore(zoneId, runAsync, cleanup, null, null);

    /// <summary>Registers a profile's cooperative mechanic and optional non-yielding observer.</summary>
    /// <param name="zoneId">Territory associated with the loaded profile.</param>
    /// <param name="runAsync">Cooperative scheduler callback that observes cancellation.</param>
    /// <param name="cleanup">Idempotently releases only state owned by this registration.</param>
    /// <param name="onFault">Receives the first callback or cleanup failure for recoverable retry.</param>
    /// <param name="observe">Optional non-yielding bot-thread observation callback.</param>
    /// <returns>An idempotent registration lease.</returns>
    public static IDisposable RegisterProfile(ushort zoneId, Func<CancellationToken, Task<bool>> runAsync,
        Action cleanup, Action<string> onFault, Action<CancellationToken> observe = null)
    {
        if (onFault == null) throw new ArgumentNullException(nameof(onFault));
        return RegisterCore(zoneId, runAsync, cleanup, onFault, observe);
    }

    /// <summary>
    /// Registers callbacks with separate suspension and final cleanup. Use this when the
    /// built-in encounter released transient input during death or loading while retaining
    /// its native registrations until departure.
    /// </summary>
    /// <param name="zoneId">Territory associated with the loaded profile.</param>
    /// <param name="runAsync">Cooperative encounter callback that observes cancellation.</param>
    /// <param name="cleanup">Releases owned input and registrations on final teardown or fault.</param>
    /// <param name="suspend">Releases transient state while the same duty recovers.</param>
    /// <param name="onFault">Reports a failure so the active profile can recover in place.</param>
    /// <param name="observe">Optional non-yielding bot-thread observation callback.</param>
    /// <returns>An idempotent lease that cannot release a successor.</returns>
    public static IDisposable RegisterProfileWithSuspension(ushort zoneId,
        Func<CancellationToken, Task<bool>> runAsync, Action cleanup, Action suspend,
        Action<string> onFault, Action<CancellationToken> observe = null)
    {
        if (suspend == null) throw new ArgumentNullException(nameof(suspend));
        if (onFault == null) throw new ArgumentNullException(nameof(onFault));
        return RegisterCore(zoneId, runAsync, cleanup, onFault, observe, suspend);
    }

    /// <summary>Runs the shared damage limit break action after a profile has checked its encounter conditions.</summary>
    public static Task<bool> UseDamageLimitBreakThreeAsync() => Helpers.CombatHelpers.UseLB3();

    private static IDisposable RegisterCore(ushort zoneId, Func<CancellationToken, Task<bool>> runAsync,
        Action cleanup, Action<string> onFault, Action<CancellationToken> observe, Action suspend = null)
    {
        if (zoneId == 0) throw new ArgumentOutOfRangeException(nameof(zoneId));
        if (runAsync == null) throw new ArgumentNullException(nameof(runAsync));
        if (cleanup == null) throw new ArgumentNullException(nameof(cleanup));
        var profilePath = NeoProfileManager.CurrentProfile?.Path;
        if (string.IsNullOrWhiteSpace(profilePath)) throw new InvalidOperationException("A loaded profile is required.");
        profilePath = Path.GetFullPath(profilePath);
        // A territory identifies a map. Confirm duty entry so a registration cannot bind
        // to the next visit to that map while the player is still outside the instance.
        if (CommonBehaviors.IsLoading || WorldManager.ZoneId != zoneId || !DutyManager.InInstance)
            throw new InvalidOperationException("The duty must be entered before registering profile mechanics.");
        // This profile-owned trial requires a fault callback so the route can
        // leave and retry safely rather than silently falling back.
        if (zoneId == 922 && onFault == null)
            throw new InvalidOperationException("Seat replacement requires fault recovery.");
        if (DungeonManager.HasBuiltInHandler(zoneId))
            throw new InvalidOperationException("The prototype cannot replace a built-in duty handler.");

        lock (Gate)
        {
            if (!_runtimeEnabled)
                throw new InvalidOperationException("Duty Mechanic is not enabled.");
            if (_current != null && _current.ZoneId == zoneId && IsOrigin(_current, profilePath))
                return _current;
            if (_current != null || _releasing)
                throw new InvalidOperationException("The previous profile mechanic must finish releasing first.");
            _current = new Registration(++_nextId, zoneId, profilePath, runAsync, cleanup, onFault, observe, suspend ?? cleanup);
            Logger.Information("[ProfileMechanics] Registered #{0} in territory {1} from {2}.", _current.Id, zoneId, profilePath);
            return _current;
        }
    }

    internal static bool HasRegistration { get { lock (Gate) return _current != null; } }

    // Plugin lifecycle sets this explicitly; a profile cannot claim a dispatcher
    // that will not receive bot-thread pulses and coroutine ticks.
    internal static void SetRuntimeEnabled(bool enabled)
    {
        lock (Gate) _runtimeEnabled = enabled;
        if (!enabled) Clear();
    }

    /// <summary>Checks whether the currently loaded profile owns the given territory.</summary>
    /// <param name="zoneId">Territory required by the profile.</param>
    /// <returns>True only for its active registration, including a retained fault.</returns>
    public static bool IsRegistered(ushort zoneId)
    {
        string profilePath = NeoProfileManager.CurrentProfile?.Path;
        lock (Gate)
            return _current != null && _current.ZoneId == zoneId && IsOrigin(_current, profilePath);
    }

    private static bool IsOrigin(Registration registration, string profilePath)
        => !string.IsNullOrWhiteSpace(profilePath) &&
            string.Equals(registration.ProfilePath, Path.GetFullPath(profilePath), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets the current profile mechanic's first failure, or null while it has
    /// not failed. The route can use this to leave and retry the same duty.
    /// </summary>
    public static string FaultReason { get { lock (Gate) return _current?.Generation.Fault; } }

    /// <summary>True once the failed mechanic has released its owned state.</summary>
    public static bool FaultCleanupComplete { get { lock (Gate) return _current != null && _current.Generation.Faulted && !_current.CleanupPending; } }

    // Faulted and suspended registrations remain owners: falling back to the
    // built-in pulse during cleanup would create competing movement lifetimes.
    internal static bool Owns(ushort zoneId)
    {
        lock (Gate)
            return _pendingRelease?.ZoneId == zoneId || _current?.ZoneId == zoneId;
    }

    /// <summary>Runs the registered encounter for a caller that owns the bot coroutine instead of TreeStart.</summary>
    /// <param name="lease">The exact active profile registration returned by the runtime.</param>
    /// <returns>Whether the lease still owns the encounter and whether its tick owns further scheduling.</returns>
    public static Task<(bool Registered, bool Handled)> RunAttachedAsync(IDisposable lease)
        => lease is Registration
            ? RunAsync(WorldManager.ZoneId, NeoProfileManager.CurrentProfile?.Path, lease)
            : Task.FromResult((false, false));

    // The dispatcher owns invocation. Returning Registered separately from Handled prevents a
    // cooperative false result from also ticking a second mechanic handler in this scheduler pass.
    internal static async Task<(bool Registered, bool Handled)> RunAsync(ushort zoneId, string profilePath,
        IDisposable expectedLease = null)
    {
        // A stale attached caller cannot validate, release, or tick a successor.
        if (expectedLease != null)
        {
            lock (Gate)
                if (!ReferenceEquals(_current, expectedLease)) return (false, false);
        }
        Registration registration = RefreshDuty(zoneId);
        if (expectedLease != null && !ReferenceEquals(registration, expectedLease)) return (false, false);
        if (registration == null) return (false, false);
        if (!registration.Generation.TryBegin(out var stamp, out var token)) return (true, false);
        try
        {
            bool handled = await registration.RunAsync(token);
            bool finished;
            lock (Gate) finished = ReferenceEquals(_current, registration) && registration.Generation.Finish(stamp);
            if (finished) LogDispatchedProfile(registration, profilePath);
            return (true, finished && handled);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return (true, false);
        }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception ex)
        {
            if (registration.OnFault == null) { Release(registration); throw; }
            Fail(registration, ex);
            return (true, false);
        }
    }

    // Pulse and scheduler share a registration, not an input owner. Observation
    // cannot yield and is suppressed while the current generation is suspended.
    internal static void Observe(ushort zoneId)
    {
        Registration registration = RefreshDuty(zoneId);
        if (registration == null) return;
        if (registration.Generation.Faulted)
        {
            RetryFailedCleanup(registration);
            return;
        }
        if (registration.Observe == null || registration.Generation.Suspended) return;
        try { registration.Observe(registration.Generation.Token); }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception ex) { Fail(registration, ex); }
    }

    internal static void ValidateDuty(ushort zoneId) => RefreshDuty(zoneId);

    private static void SetSuspended(Registration registration, bool suspended)
    {
        if (!suspended)
        {
            if (registration.Generation.Resume())
                Logger.Information("[ProfileMechanics] Resumed #{0} in territory {1}.", registration.Id, registration.ZoneId);
            return;
        }
        try
        {
            if (registration.Generation.Suspend())
            {
                Logger.Information("[ProfileMechanics] Suspended #{0} in territory {1}.", registration.Id, registration.ZoneId);
                registration.Suspend();
            }
        }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception ex) { Fail(registration, ex); }
    }

    private static void Fail(Registration registration, Exception exception)
    {
        bool isNew;
        try { isNew = registration.Generation.Fail(exception.Message); }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception cancelError)
        {
            // The generation records its fault before cancellation callbacks run.
            // Keep that first reason and continue recovery even if one callback fails.
            Logger.Error("Profile mechanic cancellation failed: {0}", cancelError);
            isNew = registration.Generation.Faulted && !registration.FaultNotified;
        }
        if (!isNew) return;
        // Failure remains registered and suppresses public fallback until the
        // profile's recovery path explicitly disposes the lease and exits.
        registration.CleanupPending = true;
        RetryFailedCleanup(registration);
        registration.FaultNotified = true;
        try { registration.OnFault?.Invoke(registration.Generation.Fault); }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception notifyError) { Logger.Error("Profile mechanic fault notification failed: {0}", notifyError); }
    }

    private static void RetryFailedCleanup(Registration registration)
    {
        if (!registration.CleanupPending || DateTime.UtcNow < registration.NextCleanup) return;
        registration.NextCleanup = DateTime.UtcNow.AddSeconds(1);
        try { registration.Cleanup(); registration.CleanupPending = false; }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception cleanupError) { Logger.Error("Profile mechanic cleanup failed; will retry: {0}", cleanupError); }
    }

    private static Registration RefreshDuty(ushort zoneId)
    {
        Registration registration;
        lock (Gate) registration = _current;
        if (registration == null) return null;

        // Duty membership can be read outside TreeStart, so even two visits to the
        // same territory get separate registrations. Unreadable world state is a pause.
        if (CommonBehaviors.IsLoading || zoneId == 0 || Core.Me is not { IsValid: true })
        {
            SetSuspended(registration, true);
            return registration;
        }

        if (zoneId != registration.ZoneId || !DutyManager.InInstance)
        {
            Release(registration);
            return null;
        }

        SetSuspended(registration, !Core.Me.IsAlive || DirectorManager.ActiveDirector is not InstanceContentDirector);
        return registration;
    }

    private static void LogDispatchedProfile(Registration registration, string profilePath)
    {
        if (string.Equals(registration.LastDispatchedProfile, profilePath, StringComparison.OrdinalIgnoreCase))
            return;

        registration.LastDispatchedProfile = profilePath;
        if (!IsOrigin(registration, profilePath))
            Logger.Information("[ProfileMechanics] Dispatched #{0} in territory {1} under {2}; in combat: {3}.",
                registration.Id, registration.ZoneId, profilePath, Core.Me?.InCombat == true);
    }

    internal static void Clear()
    {
        Registration registration;
        lock (Gate) registration = _current;
        if (registration != null) Release(registration);
    }

    private static void Release(Registration registration)
    {
        lock (Gate)
        {
            if (!ReferenceEquals(_current, registration)) return;
            _current = null;
            _releasing = true;
            _pendingRelease = registration;
        }
        // No successor may register while old cleanup runs. Clear ownership first so reentrant
        // disposal is harmless, then cancel before cleanup so pending work sees its revoked token.
        try { registration.Generation.Dispose(); }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception error) { Logger.Error("Profile mechanic cancellation during release failed: {0}", error); }
        RetryRelease();
        Logger.Information("[ProfileMechanics] Retired #{0} in territory {1}.", registration.Id, registration.ZoneId);
    }

    // A failed cleanup must fence successors and the old built-in owner. Keep
    // retrying on the plugin pulse; a missing successor is safer than two movers.
    internal static void RetryRelease()
    {
        Registration registration;
        lock (Gate) registration = _pendingRelease;
        if (registration == null || DateTime.UtcNow < registration.NextReleaseCleanup) return;
        registration.NextReleaseCleanup = DateTime.UtcNow.AddSeconds(1);
        try { registration.Cleanup(); }
        catch (CoroutineStoppedException) { throw; }
        catch (Exception error) { Logger.Error("Profile mechanic release cleanup failed; will retry: {0}", error); return; }
        lock (Gate)
        {
            if (!ReferenceEquals(_pendingRelease, registration)) return;
            _pendingRelease = null;
            _releasing = false;
        }
    }

    private sealed class Registration : IDisposable
    {
        internal readonly int Id;
        internal readonly ushort ZoneId;
        internal readonly string ProfilePath;
        internal readonly Func<CancellationToken, Task<bool>> RunAsync;
        internal readonly Action Cleanup;
        internal readonly Action Suspend;
        internal readonly Action<string> OnFault;
        internal readonly Action<CancellationToken> Observe;
        internal readonly ProfileMechanicGeneration Generation = new();
        internal string LastDispatchedProfile;
        internal bool CleanupPending, FaultNotified;
        internal DateTime NextCleanup, NextReleaseCleanup;

        internal Registration(int id, ushort zoneId, string profilePath, Func<CancellationToken, Task<bool>> runAsync, Action cleanup,
            Action<string> onFault, Action<CancellationToken> observe, Action suspend)
        {
            Id = id;
            ZoneId = zoneId;
            ProfilePath = profilePath;
            LastDispatchedProfile = profilePath;
            RunAsync = runAsync;
            Cleanup = cleanup;
            Suspend = suspend;
            OnFault = onFault;
            Observe = observe;
        }

        public void Dispose() => Release(this);
    }
}

using System;
using System.Threading.Tasks;
using DutyMechanic.Logging;
using ff14bot;
using ff14bot.Behavior;
using ff14bot.Enums;
using ff14bot.Helpers;
using ff14bot.Managers;
using ff14bot.RemoteWindows;
using TreeSharp;

namespace DutyMechanic.Dungeons;

// RebornBuddy's default death task stops after a missing revive notification.
// Registered profile mechanics need retryable in-instance recovery and must not
// replace another plugin's death owner or affect unrelated duties.
internal static class TrialDeathRecovery
{
    private const string ReviveHook = "DeathReviveLogic";
    private const string ReturnHook = "DeathReturnLogic";
    private static readonly Composite Revive = new ActionRunCoroutine(_ => HandleRevive());
    private static readonly Composite Return = new ActionRunCoroutine(_ => HandleReturn());
    private static DateTime nextAttempt;
    private static DateTime completedDeadExitAt;
    private static bool installed, deathRecorded;

    // A stopped-host resume can begin with Hermes already dead. The default
    // death behavior then runs before the first profile tag and can stop on a
    // missing Raise prompt. Match the loaded route and live director to arm the
    // shared hooks while profile registration is still pending.
    private static bool IsAbyssalFractureProfile() =>
        WorldManager.ZoneId == 1168 &&
        ff14bot.NeoProfiles.NeoProfileManager.CurrentProfile?.Name == "The Abyssal Fracture" &&
        DirectorManager.ActiveDirector is ff14bot.Directors.InstanceContentDirector { IsValid: true, DungeonId: 20091 };

    private static bool IsProfileTrial() =>
        IsAbyssalFractureProfile() ||
        (WorldManager.ZoneId is 922 or 559 or 992 or 1140) &&
        ProfileMechanics.Owns(WorldManager.ZoneId, ff14bot.NeoProfiles.NeoProfileManager.CurrentProfile?.Path);

    internal static void Update()
    {
        bool inTrial = TreeRoot.IsRunning && DutyManager.InInstance && IsProfileTrial();
        if (!inTrial) { Release(); return; }
        if (Core.Me is { IsAlive: true })
        {
            deathRecorded = false;
            completedDeadExitAt = default;
        }
        var hooks = TreeHooks.Instance.Hooks;
        hooks.TryGetValue(ReviveHook, out var revive);
        hooks.TryGetValue(ReturnHook, out var after);
        // The exact Abyssal Fracture entry or death path may start before
        // either hook exists. Missing entries are empty for this trial only.
        if ((revive == null || after == null) && !IsAbyssalFractureProfile()) return;
        // A later competing owner takes precedence; do not keep two death
        // controllers registered merely because ours was installed first.
        if (installed && revive?.Count == 1 && after?.Count == 1 &&
            revive.Contains(Revive) && after.Contains(Return)) return;
        Release();
        // Any existing handler owns the whole death path; leave it untouched.
        if (revive is { Count: > 0 } || after is { Count: > 0 }) return;
        TreeHooks.Instance.AddHook(ReviveHook, Revive);
        TreeHooks.Instance.AddHook(ReturnHook, Return);
        installed = true;
        Logger.Information("[TrialRecovery] Retryable trial revive hooks installed.");
    }

    private static Task<bool> HandleRevive()
    {
        if (!TreeRoot.IsRunning || CommonBehaviors.IsLoading || QuestLogManager.InCutscene ||
            !DutyManager.InInstance || !IsProfileTrial() ||
            Core.Me == null || !Core.Me.IsValid || Core.Me.IsAlive) return Task.FromResult(true);
        // RB's default task increments this statistic once per death. Retain
        // that accounting when its built-in retry loop is bypassed.
        if (!deathRecorded)
        {
            GameStatsManager.Died();
            deathRecorded = true;
        }
        // A dead character cannot reach the profile's ordinary leave tag. Only
        // the game-confirmed end of this exact trial permits a direct exit.
        // Give the matched party the same 30–60 second commendation window.
        if (IsAbyssalFractureProfile() && DirectorManager.ActiveDirector is
            ff14bot.Directors.InstanceContentDirector { IsValid: true, DungeonId: 20091, InstanceEnded: true })
        {
            var now = DateTime.UtcNow;
            if (completedDeadExitAt == default)
                completedDeadExitAt = now.AddSeconds(Random.Shared.Next(30, 61));
            if (now >= completedDeadExitAt)
            {
                completedDeadExitAt = now.AddSeconds(5);
                Logger.Information("[TrialRecovery] Leaving the confirmed completed Abyssal Fracture while dead.");
                DutyManager.LeaveActiveDuty();
            }
            return Task.FromResult(true);
        }

        // Reuse RB's supported dead-state confirmation flow. A missing window
        // means wait and retry; it is not a terminal error or permission to stop.
        if (DateTime.UtcNow >= nextAttempt && ClientGameUiRevive.ReviveState == ReviveState.Dead)
        {
            nextAttempt = DateTime.UtcNow.AddSeconds(3);
            if (WorldManager.ZoneId is 1140 or 1168)
            {
                // Both trials held visible Raise offers when the generic revive action did not accept them.
                // Require both the offer notification and the Raise status so
                // an unrelated confirmation cannot consume the death hook.
                if (!NotificationRevive.IsOpen || !Core.Me.HasAura(148))
                    return Task.FromResult(true);

                if (SelectYesno.IsOpen)
                {
                    Logger.Information("[TrialRecovery] Confirming the active Raise offer.");
                    SelectYesno.Yes();
                }
                else
                {
                    Logger.Information("[TrialRecovery] Opening the active Raise offer.");
                    NotificationRevive.Click();
                }
                return Task.FromResult(true);
            }

            if (SelectYesno.IsOpen) ClientGameUiRevive.Revive();
            else if (NotificationRevive.IsOpen) NotificationRevive.Click();
        }
        return Task.FromResult(true);
    }

    private static Task<bool> HandleReturn()
    {
        if (TreeRoot.IsRunning && !CommonBehaviors.IsLoading && DutyManager.InInstance &&
            IsProfileTrial() && Core.Me is { IsAlive: true } && Poi.Current.Type == PoiType.Death)
        {
            // The trial profile owns the next target; never teleport to a stale
            // pre-death point after an in-place raise or arena restart.
            Poi.Clear("Live trial revive completed");
        }
        return Task.FromResult(true);
    }

    internal static void Release()
    {
        if (!installed) return;
        TreeHooks.Instance.RemoveHook(ReviveHook, Revive);
        TreeHooks.Instance.RemoveHook(ReturnHook, Return);
        installed = false;
        nextAttempt = completedDeadExitAt = DateTime.MinValue;
        deathRecorded = false;
    }
}

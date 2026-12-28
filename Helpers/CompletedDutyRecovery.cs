using System;
using System.Linq;
using DutyMechanic.Logging;
using ff14bot;
using ff14bot.Behavior;
using ff14bot.Directors;
using ff14bot.Enums;
using ff14bot.Managers;
using ff14bot.NeoProfiles;
using ff14bot.RemoteWindows;
using LlamaLibrary.ScriptConditions;

namespace DutyMechanic.Helpers;

// Some death hooks wait for a teammate to Raise or for the party to wipe.
// An independent bot-thread pulse can finish the native Return after a clear
// even while that wait blocks the active profile and its normal exit tags.
internal sealed class CompletedDutyRecovery
{
    // Raise's pending-offer status is also used by the ordinary trial death handler.
    private const int RaiseAuraId = 148;
    private static readonly TimeSpan PromptGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RaidRecoveryGrace = TimeSpan.FromSeconds(18);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private (ushort Zone, uint Content)? livePartyDuty;
    private DateTime? nextReturn;

    internal void Pulse(DateTime now)
    {
        if (!TreeRoot.IsRunning)
        {
            Reset();
            return;
        }

        var player = Core.Me;
        if (CommonBehaviors.IsLoading || player is not { IsValid: true })
        {
            nextReturn = null;
            return;
        }

        // This pulse runs independently of the encounter hook. A field
        // timeout must never authorize the dungeon's automatic Return.
        if (!DutyManager.InInstance || WorldManager.InPvP || DutyMechanicPlugin.IsEureka(WorldManager.ZoneId))
        {
            Reset();
            return;
        }

        ushort zone = WorldManager.ZoneId;
        if (zone == 0 || DirectorManager.ActiveDirector is not InstanceContentDirector { IsValid: true, DungeonId: > 0 } director)
        {
            nextReturn = null;
            return;
        }

        var duty = (Zone: zone, Content: (uint)director.DungeonId);
        if (livePartyDuty != duty)
        {
            Reset();
            // Keep this evidence for the attempt: teammates can leave after the
            // clear while the dead player is still in the instance. NPC parties
            // already return through the game and have no party Raise to wait for.
            if (Extras.IsInNPCParty() || !PartyManager.VisibleMembers.Any(member => !member.IsMe &&
                    member.BattleCharacter is { IsValid: true, Type: GameObjectType.Pc }))
                return;

            livePartyDuty = duty;
        }

        if (!director.InstanceEnded || player.IsAlive || player.HasAura(RaiseAuraId) ||
            QuestLogManager.InCutscene || ClientGameUiRevive.ReviveState != ReviveState.Dead ||
            !SelectYesno.IsOpen)
        {
            nextReturn = null;
            return;
        }

        // Let the native death hook and a late Raise offer take priority. Retry
        // only while the exact completed duty and Return prompt stay eligible.
        // Some alliance profiles already attempt Return. Give that route its
        // normal quiet window and cover a blocked or inactive profile afterward.
        nextReturn ??= now + (HasExistingRaidRecovery(duty) ? RaidRecoveryGrace : PromptGrace);
        if (now < nextReturn.Value)
            return;

        nextReturn = now + RetryDelay;
        Logger.Information("Live-party duty {0} ended while dead. Accepting in-duty Return.", duty.Content);
        ClientGameUiRevive.Revive();
    }

    internal void Reset()
    {
        livePartyDuty = null;
        nextReturn = null;
    }

    private static bool HasExistingRaidRecovery((ushort Zone, uint Content) duty)
    {
        // Released Panda Farmer builds already pulse these two route-specific
        // handlers. Prefer their own confirmation while the profile is active.
        if (duty is not ((174, 30001) or (151, 30020)) ||
            !PluginManager.Plugins.Any(plugin => plugin.Enabled && plugin.Plugin.Name == "Panda Farmer WPF"))
            return false;

        var profile = NeoProfileManager.CurrentProfile;
        return duty.Zone == 174
            ? profile?.GrindAreas?.Any(area => area.Name == "Phlegethon") == true
            : profile?.Name == "World of Darkness";
    }
}

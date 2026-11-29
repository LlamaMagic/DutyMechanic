using Buddy.Coroutines;
using Clio.Utilities;
using DutyMechanic.Data;
using ff14bot;
using ff14bot.Managers;
using ff14bot.Navigation;
using ff14bot.Objects;
using ff14bot.Pathing.Avoidance;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace DutyMechanic.Helpers;

/// <summary>
/// Miscellaneous functions related to movement.
/// </summary>
internal static class MovementHelpers
{
    private static AvoidInfo spreadInfo = default;

    /// <summary>
    /// List of subzones where we don't want Movement speed to be used.
    /// </summary>
    private static readonly List<uint> dontUseSprint =
    [
        (uint)SubZoneId.PathofDyingLight,
    ];

    /// <summary>
    /// Gets the nearest party member.
    /// </summary>
    public static BattleCharacter GetClosestAlly => GameObjectManager.GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && PartyMembers.SafePartyMemberIds.Contains((PartyMemberId)obj.NpcId))
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest Player Character party member.
    /// </summary>
    public static BattleCharacter GetClosestPCAlly => GameObjectManager.GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead)
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the furthest Ally from the Player.
    /// </summary>
    public static BattleCharacter GetFurthestAlly => GameObjectManager
        .GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && PartyMembers.SafePartyMemberIds.Contains((PartyMemberId)obj.NpcId))
        .OrderByDescending(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest DPS party member.
    /// </summary>
    public static BattleCharacter GetClosestDps => GameObjectManager.GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && PartyMembers.AllPartyMemberIds.Contains((PartyMemberId)obj.NpcId) &&
                      ClassJobRoles.DPS.Contains(obj.CurrentJob))
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest Tank party member.
    /// </summary>
    public static BattleCharacter GetClosestTank => GameObjectManager.GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && PartyMembers.AllPartyMemberIds.Contains((PartyMemberId)obj.NpcId) &&
                      ClassJobRoles.Tanks.Contains(obj.CurrentJob))
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest Player Character Tank party member.
    /// </summary>
    public static BattleCharacter GetClosestPCTank => GameObjectManager.GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && ClassJobRoles.Tanks.Contains(obj.CurrentJob))
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest melee party member.
    /// </summary>
    public static BattleCharacter GetClosestMelee => GameObjectManager
        .GetObjectsOfType<BattleCharacter>(true, false)
        .Where(obj => !obj.IsDead && PartyMembers.AllPartyMemberIds.Contains((PartyMemberId)obj.NpcId) &&
                      ClassJobRoles.Melee.Contains(obj.CurrentJob))
        .OrderBy(r => r.Distance())
        .FirstOrDefault();

    /// <summary>
    /// Gets the nearest party member to a point.
    /// </summary>
    /// <param name="location">Point to measure from.</param>
    /// <returns>Nearest party member.</returns>
    public static BattleCharacter GetClosestPartyMember(Vector3 location)
    {
        if (location == null)
        {
            return null;
        }

        return PartyManager.VisibleMembers
            .Select(pm => pm.BattleCharacter)
            .OrderBy(bc => bc.Distance())
            .FirstOrDefault(bc =>
                !bc.IsMe
                && bc.IsAlive
                && (!bc.IsNpc || PartyMembers.SafePartyMemberIds.Contains((PartyMemberId)bc.NpcId)));
    }

    /// <summary>
    /// Avoids all party members for a certain amount of time.
    /// </summary>
    /// <param name="duration">Time to stay spread out, in milliseconds.</param>
    /// <param name="radius">Minimum distance between party members.</param>
    /// <returns><see langword="true"/> if this behavior expected/handled execution.</returns>
    public static Task<bool> Spread(double duration, float radius = 6.5f)
    {
        if (spreadInfo == default || !spreadInfo.CanRun)
        {
            AvoidanceManager.RemoveAvoid(spreadInfo);

            DateTime spreadEndsAt = DateTime.Now.AddMilliseconds(duration);
            uint[] partyMemberIds = [.. PartyManager.VisibleMembers.Select(p => p.BattleCharacter.ObjectId)];

            spreadInfo = AvoidanceManager.AddAvoidObject<BattleCharacter>(
                () => Core.Player.InCombat && DateTime.Now < spreadEndsAt,
                radius: radius,
                unitIds: partyMemberIds);
        }

        return Task.FromResult(true);
    }

    /// <summary>
    /// Tries to increase out-of-combat movement speed by using various abilities (e.g., Sprint, Peloton).
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    public static async Task TryIncreaseMovementSpeedAsync()
    {
        if (!Core.Me.InCombat && MovementManager.IsMoving && !dontUseSprint.Contains(WorldManager.SubZoneId))
        {
            if (ActionManager.IsSprintReady)
            {
                ActionManager.Sprint();
                await Coroutine.Wait(1_000, () => !ActionManager.IsSprintReady);
            }
            else if (!Core.Player.HasAura(1199) && ActionManager.CanCast(7557, Core.Player))
            {
                ActionManager.DoAction(7557, Core.Player);
            }
        }
    }
}

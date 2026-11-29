using DutyMechanic.Extensions;
using DutyMechanic.Helpers;
using System.Threading;
using System.Threading.Tasks;

namespace DutyMechanic;

/// <summary>Exposes the existing NPC party follow behavior to profile-owned mechanics.</summary>
public static class ProfilePartyMovement
{
    /// <summary>Follows the nearest living NPC ally from DutyMechanic's existing safe party-member list.</summary>
    /// <param name="cancellation">Cancels any further movement when the profile loses ownership.</param>
    /// <returns>Whether the existing follow completed, including when no eligible ally is present.</returns>
    public static Task<bool> FollowNearestNpcAllyAsync(CancellationToken cancellation)
        => BattleCharacterExtensions.Follow(MovementHelpers.GetClosestAlly, 0.5f, 0, false, cancellation);

    /// <summary>Follows the nearest NPC damage dealer using DutyMechanic's existing party selection.</summary>
    /// <param name="cancellation">Cancels any further movement when the profile loses ownership.</param>
    /// <returns>Whether the existing follow completed, including when no eligible ally is present.</returns>
    public static Task<bool> FollowNearestNpcDpsAsync(CancellationToken cancellation)
        => BattleCharacterExtensions.Follow(MovementHelpers.GetClosestDps, 0.5f, 0, false, cancellation);

    /// <summary>Follows the nearest living NPC ally using an encounter's existing follow spacing and cadence.</summary>
    /// <param name="distance">Distance, in yalms, at which to stop following.</param>
    /// <param name="interval">Delay between movement updates in milliseconds.</param>
    /// <param name="cancellation">Cancels further input when the profile loses ownership.</param>
    /// <returns>Whether the existing follow completed, including when no eligible ally is present.</returns>
    public static Task<bool> FollowNearestNpcAllyWithSpacingAsync(float distance, int interval, CancellationToken cancellation)
        => BattleCharacterExtensions.Follow(MovementHelpers.GetClosestAlly, distance, interval, false, cancellation);
}

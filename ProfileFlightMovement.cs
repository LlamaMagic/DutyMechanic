using Buddy.Coroutines;
using Clio.Utilities;
using ff14bot.Enums;
using ff14bot.Navigation;
using ff14bot.Pathing;
using LlamaLibrary.Helpers;
using System.Threading;
using System.Threading.Tasks;

namespace DutyMechanic;

/// <summary>Runs a profile mechanic's existing Flightor travel with registration-scoped cleanup.</summary>
public sealed class ProfileFlightMovement
{
    private bool ownsMovement;

    /// <summary>Moves to a point using the same route and result as FlightorMove.</summary>
    /// <param name="destination">The navigation destination.</param>
    /// <param name="cancellation">The registration's cancellation token.</param>
    /// <returns>True when Flightor reports that it reached the destination.</returns>
    public async Task<bool> MoveAsync(Vector3 destination, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        var target = new FlyToParameters(destination);
        var result = MoveResult.GeneratingPath;
        // A canceled generation must never reach the stop call after a successor
        // starts. Its registration releases input while it still owns this move.
        ownsMovement = true;
        while (result is not (MoveResult.Done or MoveResult.ReachedDestination or
            MoveResult.Failed or MoveResult.Failure or MoveResult.PathGenerationFailed))
        {
            cancellation.ThrowIfCancellationRequested();
            result = Flightor.MoveTo(target);
            await Coroutine.Yield();
        }

        cancellation.ThrowIfCancellationRequested();
        Release();
        await Coroutine.Wait(5000, () => cancellation.IsCancellationRequested || !GeneralFunctions.IsJumping);
        return result == MoveResult.ReachedDestination;
    }

    /// <summary>Stops this registration's outstanding move before it releases ownership.</summary>
    public void Release()
    {
        if (!ownsMovement)
            return;
        Navigator.PlayerMover.MoveStop();
        Navigator.NavigationProvider.ClearStuckInfo();
        Navigator.Stop();
        ownsMovement = false;
    }
}

using Buddy.Coroutines;
using DutyMechanic.Data;
using DutyMechanic.Helpers;
using DutyMechanic.Localization;
using DutyMechanic.Logging;
using DutyMechanic.Managers;
using ff14bot;
using ff14bot.AClasses;
using ff14bot.Behavior;
using ff14bot.Managers;
using ff14bot.NeoProfiles;
using ff14bot.Settings;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TreeSharp;

namespace DutyMechanic;
/// <summary>
/// Main RebornBuddy plugin class for Duty Mechanic.
/// </summary>
public class DutyMechanicPlugin : BotPlugin
{
    private Composite _root;
    private bool _restoreEncounterHook;
    private readonly CompletedDutyRecovery _completedDutyRecovery = new();
    // Enable only when collecting encounter diagnostics during development.
    private const bool EnableMechanicDiagnostics = false;
    // The in-duty TreeStart decorator does not tick while the instance director is absent,
    // so DungeonManager cannot observe the open-world zone between back-to-back runs. Plugin
    // pulses continue during that interval; retaining this edge lets the next instance force
    // a fresh dungeon object even when both duty runs use the same zone ID.
    private bool _wasInInstance;
    /// <inheritdoc/>
    public override string Author => "DW, Manta, Athlon";
    /// <inheritdoc/>
    public override string Name => Translations.PROJECT_NAME;
    /// <summary>
    /// List of plugins we disable to prevent conflicts.
    /// </summary>
    protected static List<string> ConflictingPluginsToDisable => ["RBTrust", "Trust"];
    /// <inheritdoc/>
    public override string Description => "Handles advanced duty and boss mechanics. Formerly known as RBTrust/Trust.";
    /// <inheritdoc/>
    public override Version Version => new(7, 5, 04282015, 135);
    /// <inheritdoc/>
    public override bool WantButton => false;

    /// <inheritdoc/>
    public override void OnInitialize()
    {
        PluginContainer plugin = PluginHelpers.GetSideStepPlugin();
        if (plugin != null)
        {
            plugin.Enabled = true;
        }

        _root = new Decorator(c => CanTrust(), new ActionRunCoroutine(r => RunTrust()));
    }

    /// <inheritdoc/>
    public override void OnEnabled()
    {
        ProfileMechanics.SetRuntimeEnabled(true);
        TreeRoot.OnStart += OnBotStart;
        TreeRoot.OnStop += OnBotStop;
        TreeHooks.Instance.OnHooksCleared += OnHooksCleared;
        if (TreeRoot.IsRunning)
        {
            AddHooks();
        }
    }

    /// <inheritdoc/>
    public override void OnDisabled()
    {
        _restoreEncounterHook = false;
        _completedDutyRecovery.Reset();
        ProfileMechanics.SetRuntimeEnabled(false);
        ResetEncounters();
        TreeRoot.OnStart -= OnBotStart;
        TreeRoot.OnStop -= OnBotStop;
        TreeHooks.Instance.OnHooksCleared -= OnHooksCleared;
        RemoveHooks();
        LoggingHelpers.UpdateMechanicDiagnostics(false);
    }

    /// <inheritdoc/>
    public override void OnShutdown()
    {
        OnDisabled();
    }

    /// <inheritdoc/>
    public override void OnPulse()
    {
        ProfileMechanics.RetryRelease();
        ProfileMechanics.ValidateDuty(WorldManager.ZoneId);
        if (_restoreEncounterHook)
        {
            _restoreEncounterHook = false;
            if (TreeRoot.IsRunning && ProfileMechanics.HasRegistration)
                AddHooks();
        }
        _completedDutyRecovery.Pulse(DateTime.UtcNow);
        // Retry trial death recovery only when no other plugin owns the hooks.
        Dungeons.TrialDeathRecovery.Update();
        // Release boss movement and avoidance ownership even when a hook yields.
        // Qitana's cast fences and input cleanup must survive yielding profile hooks.
        // Keep Mt. Gulg ownership and cleanup active while profile hooks yield.
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 822)
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 823)
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        // Keep Dohn's mechanic ownership and cleanup active through yielding hooks.
        // Keep Zot cast snapshots and owned input current while profile hooks yield.
        // Keep Malikah's mechanic ownership and cleanup active through yielding hooks.
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 836)
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        // Keep Titania movement and SideStep cleanup alive through yielding trial hooks.
        // Trial readiness and SideStep ownership survive yielding profile hooks.
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 846)
        {
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        }
        // Release Pool of Tribute input even when a combat hook yields.
        Dungeons.PoolOfTributeCoordinator.CheckLifecycle();
        // Trial combat/cutscene coroutines can retain TreeStart. Keep the shared
        // diagnostic collector on the bot-thread pulse for future Ravana captures.
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 432)
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        if (TreeRoot.IsRunning && WorldManager.ZoneId is 1036 or 1037 or 1038 or 1039 or 1040 or 1041 or 1042 or 1063 or 1064 or 1065)
        {
            // Door/combat coroutines can retain TreeStart; observe boss impacts
            // here too so a delayed hook cannot misattribute vulnerability gains.
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        }
        // Observe impacts even while another coroutine retains TreeStart; otherwise
        // the reported vulnerability time can lag behind the actual sphere hit.
        if (TreeRoot.IsRunning && WorldManager.ZoneId == 974)
        {
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        }
        if (TreeRoot.IsRunning && BotManager.Current is ff14bot.BotBases.OrderBot)
        {
            if (WorldManager.ZoneId == 847)
            {
                LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
            }

            if (WorldManager.ZoneId is 922 or 992)
            {
                LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
            }

            // Only a registered profile supplies encounter mechanics. Observation
            // runs on the bot thread and yields ownership during loading or death.
            if (ProfileMechanics.HasRegistration)
                ProfileMechanics.Observe(WorldManager.ZoneId);
        }

        // Keep Royal Menagerie capture available while a yielding profile hook owns TreeStart.
        if (TreeRoot.IsRunning && BotManager.Current is ff14bot.BotBases.OrderBot && WorldManager.ZoneId == 679)
        {
            LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        }

        // Enabled plugins pulse on the bot thread even while OrderBot's cutscene/profile
        // coroutine owns TreeStart. RB's native QTE API supplies one input per frame without
        // keyboard simulation or a blocking coroutine. Keep this outside CanTrust so solo
        // story QTEs do not require a registered dungeon or an instance-director match.
        if (TreeRoot.IsRunning && BotManager.Current is ff14bot.BotBases.OrderBot && ff14bot.RemoteWindows.QTE.IsOpen)
        {
            ff14bot.RemoteWindows.QTE.Pulse();
        }

        // Panda Farmer owns the ARR alliance raid tags and their guarded death recovery.
        // Do not pulse them here: two plugin owners can race the same Return confirmation.
        bool isInInstance = LoadingHelpers.IsInInstance;
        if (isInInstance && !_wasInInstance)
        {
            // Zone IDs identify duty maps, not individual duty sessions. Marking the manager
            // stale on the entry edge ensures per-run avoids and state are rebuilt after a
            // same-duty requeue without repeatedly clearing them on every plugin pulse.
            DungeonManager.ClearCurrent();
        }

        _wasInInstance = isInInstance;
    }

    /// <inheritdoc/>
    public override void OnButtonPress()
    {
        base.OnButtonPress();
    }

    private void AddHooks()
    {
        _restoreEncounterHook = false;
        Logger.Information("Adding DutyMechanic Hook");
        DungeonManager.ClearCurrent();
        TreeHooks.Instance.AddHook("TreeStart", _root);
    }

    private void RemoveHooks()
    {
        Logger.Information("Removing DutyMechanic Hook");
        TreeHooks.Instance.RemoveHook("TreeStart", _root);
        DungeonManager.ClearCurrent();
    }

    private void OnBotStop(BotBase bot)
    {
        _restoreEncounterHook = false;
        _completedDutyRecovery.Reset();
        ResetEncounters();
        RemoveHooks();
        LoggingHelpers.UpdateMechanicDiagnostics(false);
    }

    // Stop and hook replacement must release encounter leases before a new mover runs.
    private static void ResetEncounters()
    {
        // Revoke profile callbacks before another profile or movement owner can take over.
        ProfileMechanics.Clear();
        // The trial's movement owner must not outlive a stop or hook replacement.
        Dungeons.PoolOfTributeCoordinator.Reset();
        // Stop and hook replacement must release the trial movement lease.
        // Pillar holds must release their borrowed navigation and targeting on stop.
        // Titan's native escape input and floor callbacks must not survive an exit.
        // Native escape input must not outlive the owning Ifrit run.
        // Boss ownership is encounter-local and must not survive a stopped run.
        Dungeons.TrialDeathRecovery.Release();
        // Release encounter-owned input even when a stop bypasses its combat hook.
        Dungeons.Lahabrea.ResetActive();
    }

    private void OnBotStart(BotBase bot)
    {
        AddHooks();
    }

    private void OnHooksCleared(object sender, EventArgs e)
    {
        // Hook rebuilds can occur within the same bot run. Put the dispatcher
        // back on the next pulse, after the host finishes rebuilding its hooks.
        if (TreeRoot.IsRunning && ProfileMechanics.HasRegistration)
            _restoreEncounterHook = true;
        else
            ResetEncounters();
        RemoveHooks();
        LoggingHelpers.UpdateMechanicDiagnostics(false);
    }

    // Anemos, Pagos, Pyros and Hydatos can report an active instance.
    // Leave movement and KO decisions to the field owner even on that path.
    internal static bool IsEureka(ushort territory) => territory is 732 or 763 or 795 or 827;

    private static bool CanTrust()
    {
        ushort zone = WorldManager.ZoneId;
        return !IsEureka(zone) && (LoadingHelpers.IsInInstance ||
            zone is (ushort)ZoneId.UltimaThule or (ushort)ZoneId.SouthHorn);
    }

    private async Task<bool> RunTrust()
    {
        // Keep ready-check handling for trials whose existing owner supplied it.
        if ((WorldManager.ZoneId is 922 or 559 or 992) && ProfileMechanics.Owns(WorldManager.ZoneId))
            await UsefulTasks.HandleReadyCheck();

        if (ProfileMechanics.Owns(WorldManager.ZoneId))
        {
            if (WorldManager.ZoneId is (ushort)ZoneId.Sastaha
                or (ushort)ZoneId.TheTamTaraDeepcroft
                or (ushort)ZoneId.CopperbellMines
                or (ushort)ZoneId.TheThousandMawsOfTotoRak
                or (ushort)ZoneId.HaukkeManor
                or (ushort)ZoneId.BrayfloxsLongstop
                or (ushort)ZoneId.Halatali7_1
                or (ushort)ZoneId.Halatali
                or (ushort)ZoneId.DzemaelDarkhold
                or (ushort)ZoneId.TheAurumVale
                or (ushort)ZoneId.TheBowlOfEmbers
                or (ushort)ZoneId.TheNavel
                or (ushort)ZoneId.SunkenTempleofQarn
                or (ushort)ZoneId.TheStoneVigil
                or (ushort)ZoneId.TheHowlingEye
                or (ushort)ZoneId.TheAurumVale7_4
                or (ushort)ZoneId.HullbreakerIsle
                or (ushort)ZoneId.TheWanderersPalace
                or (ushort)ZoneId.CastrumMeridianum
                or (ushort)ZoneId.PharosSirius
                or (ushort)ZoneId.TheCopperbellMinesHard
                or (ushort)ZoneId.Snowcloak
                or (ushort)ZoneId.TheKeeperOfTheLake
                or (ushort)ZoneId.ThePortaDecumana
                or 377
                or 292
                or 294
                or 293
                or 374
                or 281
                or 1067
                or 426
                or (ushort)ZoneId.ThePraetorium
                or (ushort)ZoneId.SohmAl
                or 432
                or (ushort)ZoneId.TheAery
                or (ushort)ZoneId.DuskVigil
                or (ushort)ZoneId.TheVault
                or (ushort)ZoneId.LimitlessBlue
                or (ushort)ZoneId.TheGreatGubalLibrary
                or (ushort)ZoneId.TheAetherochemicalResearchFacility
                or (ushort)ZoneId.SohrKai
                or (ushort)ZoneId.Xelphatol
                or (ushort)ZoneId.BaelsarsWall
                or (ushort)ZoneId.TheAntitower
                or (ushort)ZoneId.ContainmentBayP1T6
                or (ushort)ZoneId.ContainmentBayS1T7
                or (ushort)ZoneId.ContainmentBayZ1T9
                or 437
                or (ushort)ZoneId.TheSirensongSea
                or (ushort)ZoneId.ShisuioftheVioletTides
                or (ushort)ZoneId.BardamsMettle
                or (ushort)ZoneId.DomaCastle
                or (ushort)ZoneId.Emanation
                or (ushort)ZoneId.CastrumAbania
                or (ushort)ZoneId.AlaMhigo
                or (ushort)ZoneId.TheDrownedCityOfSkalla
                or (ushort)ZoneId.TheBurn
                or (ushort)ZoneId.TheGhimlytDark
                or (ushort)ZoneId.TheRoyalMenagerie
                or (ushort)ZoneId.CastrumFluminis
                or (ushort)ZoneId.YuweyawataFieldStation
                or (ushort)ZoneId.ThePoolOfTribute
                or (ushort)ZoneId.DohnMheg
                or (ushort)ZoneId.MtGulg
                or (ushort)ZoneId.TheQitanaRavel
                or (ushort)ZoneId.MalikahsWell
                or (ushort)ZoneId.HolminsterSwitch
                or (ushort)ZoneId.Amaurot
                or 845
                or 846
                or 847
                or (ushort)ZoneId.TheGrandCosmos
                or (ushort)ZoneId.AnamnesisAnyder
                or (ushort)ZoneId.TheHeroesGauntlet
                or (ushort)ZoneId.MatoyasRelict
                or (ushort)ZoneId.Paglthan
                or (ushort)ZoneId.TheTowerOfZot
                or (ushort)ZoneId.TheTowerOfBabil
                or (ushort)ZoneId.Vanaspati
                or (ushort)ZoneId.TheDeadEnds
                or (ushort)ZoneId.KtisisHyperboreia
                or (ushort)ZoneId.TheAitiascope
                or (ushort)ZoneId.TheFellCourtOfTroia
                or (ushort)ZoneId.LapisManalis
                or (ushort)ZoneId.TheAetherfont
                or (ushort)ZoneId.TheLunarSubterrane
                or (ushort)ZoneId.Ihuykatumu
                or (ushort)ZoneId.WorqorZormor
                or (ushort)ZoneId.SkydeepCenote
                or (ushort)ZoneId.WorqorLarDor
                or (ushort)ZoneId.Vanguard
                or (ushort)ZoneId.Alexandria
                or (ushort)ZoneId.Everkeep
                or (ushort)ZoneId.Origenics
                or (ushort)ZoneId.Underkeep
                or (ushort)ZoneId.Recollection
                or (ushort)ZoneId.MesoTerminal
                or (ushort)ZoneId.AgelessNecropolis
                or (ushort)ZoneId.HellOnRails
                or (ushort)ZoneId.Mistwake
                or (ushort)ZoneId.Clyteum
                or (ushort)ZoneId.TheUnmaking)
            {
                // These duties return through profile dispatch. Keep the
                // standard dungeon setup and diagnostics on its old tick path.
                DisableConflictingPlugins();
                await MovementHelpers.TryIncreaseMovementSpeedAsync();
                LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
                LoggingHelpers.LogZoneChanges();
            }

            var profileResult = await ProfileMechanics.RunAsync(WorldManager.ZoneId, NeoProfileManager.CurrentProfile?.Path);
            return profileResult.Registered && profileResult.Handled;
        }

        DisableConflictingPlugins();
        await MovementHelpers.TryIncreaseMovementSpeedAsync();
        // Frame-scoped wrappers must be sampled on the bot thread, never from the UI.
        LoggingHelpers.UpdateMechanicDiagnostics(EnableMechanicDiagnostics);
        LoggingHelpers.LogZoneChanges();
        return await DungeonManager.RunAsync();
    }

    /// <summary>
    /// Disables conflicting plugins. See <seealso cref = "ConflictingPluginsToDisable"/>.
    /// </summary>
    protected static void DisableConflictingPlugins()
    {
        foreach (var pluginName in ConflictingPluginsToDisable)
        {
            PluginContainer enabledPlugin = PluginManager.Plugins.FirstOrDefault(p => p.Plugin.Name == pluginName && p.Enabled);
            if (enabledPlugin != null)
            {
                Logger.Warning($"Disabling {pluginName} plugin to prevent conflicts. Consider uninstalling the {pluginName} plugin.");
                enabledPlugin.Enabled = false;
            }
        }
    }
}

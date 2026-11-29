using DutyMechanic.Data;
using DutyMechanic.Dungeons;
using DutyMechanic.Helpers;
using DutyMechanic.Logging;
using ff14bot.Behavior;
using ff14bot.Managers;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace DutyMechanic.Managers;

/// <summary>
/// Maintains list of available dungeons and exposes dungeon logic handlers.
/// </summary>
internal static class DungeonManager
{
    private static readonly Dictionary<ZoneId, Type> AvailableDungeons = new Dictionary<ZoneId, Type>()
    {
            // Solo Variant territories are separate from Criterion and Savage.
            // Each handler selects its route mechanics from live encounter actors.
            { (ZoneId)1069, typeof(SildihnSubterrane) },
            { (ZoneId)1137, typeof(MountRokkon) },
            { (ZoneId)1176, typeof(AloaloIsland) },
            { (ZoneId)1315, typeof(MerchantsTale) },

            // Crucible territories 1339-1343 belong to the standalone botbase.


            // 2.0 - A Realm Reborn
            { ZoneId.HallOfTheNoviceArena, typeof(HallOfTheNoviceArena) },
            { ZoneId.HallOfTheNoticeWesternLa, typeof(HallOfTheNoviceWesternLa) },
            // The standalone Sastasha profile registers territory 1036 through ProfileMechanics.
            // The standalone Tam-Tara profile registers territory 1037 through ProfileMechanics.
            // The standalone Copperbell profile registers territory 1038 through ProfileMechanics.
            // The standalone Bowl of Embers profile registers territory 1045 through ProfileMechanics.
            // Hard-mode clones/helpers share Ifrit's name row but use their own territory.
            // The standalone profile registers territory 292 through ProfileMechanics.
            { ZoneId.Halatali, typeof(Halatali) },
            // Halatali 7.1 is registered by its protected profile for territory 1245.
            // The standalone Qarn 7.2 profile registers territory 1267 through ProfileMechanics.
            { ZoneId.DzemaelDarkhold, typeof(DzemaelDarkhold) },
            // The standalone Toto-Rak profile registers territory 1039 through ProfileMechanics.
            // The standalone Haukke Manor profile registers territory 1040 through ProfileMechanics.
            // The standalone Brayflox profile registers territory 1041 through ProfileMechanics.
            // The standalone Navel profile registers territory 1046 through ProfileMechanics.
            // The standalone profile registers territory 361 through ProfileMechanics.
            // The standalone Stone Vigil profile registers territory 1042 through ProfileMechanics.
            // The standalone Howling Eye profile registers territory 1047 through ProfileMechanics.
            // Hard-mode shelter and wind phases are separate from the normal trial.
            // The standalone profile registers territory 294 through ProfileMechanics.
            // Hard-mode floor collapse and bomb ordering do not use the normal NPC-follow handler.
            // The standalone profile registers territory 293 through ProfileMechanics.
            { ZoneId.TheAurumVale, typeof(AurumVale) },
            // The Aurum Vale 7.4 profile registers territory 1331 through ProfileMechanics.
            // The standalone profile registers territory 1043 through ProfileMechanics.
            // The standalone profile registers territory 159 through ProfileMechanics.
            // The standalone profile registers territory 160 through ProfileMechanics.
            // The standalone profile registers territory 349 through ProfileMechanics.
            // The standalone profile registers territory 1044 through ProfileMechanics.
            // The standalone profile registers territory 1048 through ProfileMechanics.
            // The reworked Hard trial has its own guard and king choreography.
            // The standalone profile registers territory 1067 through ProfileMechanics.
            // Hard-mode Shiva uses spread markers and a stationary Thin Ice response.
            // The standalone profile registers territory 377 through ProfileMechanics.
            // Hard mode retains its ship rails; Extreme uses different arena mechanics.
            // The standalone profile registers territory 281 through ProfileMechanics.
            // Keep Ramuh's status/marker evidence separate from the Extreme territory.
            // The standalone profile registers territory 374 through ProfileMechanics.
            // Nabriales uses two rooms and status-dependent orb/portal positioning.
            // The standalone profile registers territory 426 through ProfileMechanics.
            { (ZoneId)1052, typeof(Lahabrea) },
            // The standalone profile registers territory 1062 through ProfileMechanics.
            // The standalone profile registers territory 1063 through ProfileMechanics.
            { ZoneId.TheStepsOfFaith, typeof(StepsOfFaith) },

            // 2.0 Alliance Raids
            { ZoneId.SyrcusTower, typeof(SyrcusTower) },

            // 3.0 - Heavensward
            // Ravana's story trial has different helpers and rail mechanics from Extreme.
            // Thok ast Thok (Hard) registers territory 432 from its duty profile.
            // The Dusk Vigil duty profile registers territory 1366 through ProfileMechanics.
            // The Sohm Al duty profile registers territory 1064 through ProfileMechanics.
            // The Aery duty profile registers territory 1065 through ProfileMechanics.
            // The Vault duty profile registers territory 1066 through ProfileMechanics.
            // The Great Gubal Library duty profile registers territory 1109 through ProfileMechanics.
            // The Aetherochemical Research Facility profile registers territory 1110 through ProfileMechanics.
            // The Antitower registers territory 1111 from its duty profile.
            // The Sohr Khai duty profile registers territory 1112 through ProfileMechanics.
            // The Xelphatol duty profile registers territory 1113 through ProfileMechanics.
            // Baelsar's Wall registers territory 1114 from its duty profile.
            // The Limitless Blue duty profile registers territory 436 through ProfileMechanics.
            // Story Thordan has a separate territory from the Extreme trial.
            // The Singularity Reactor profile registers territory 437 through ProfileMechanics.
            // Containment Bay S1T7 registers territory 517 from its trial profile.
            // Containment Bay P1T6 registers territory 576 from its trial profile.
            // Containment Bay Z1T9 registers territory 637 from its trial profile.
            { ZoneId.AlexanderA1FistoftheFather, typeof(AlexanderA1FistoftheFather) },
            { ZoneId.AlexanderA2CuffoftheFather, typeof(AlexanderA2CuffoftheFather) },
            { ZoneId.AlexanderA3ArmoftheFather, typeof(AlexanderA3ArmoftheFather) },
            { ZoneId.AlexanderA4BurdenoftheFather, typeof(AlexanderA4BurdenoftheFather) },

            // 4.0 - Stormblood
            // The Sirensong Sea profile registers territory 1142 through ProfileMechanics.
            // The story trial has a dedicated territory, preventing this conservative normal-mode
            // action set from activating in the mechanically different Extreme encounter.
            { ZoneId.ThePoolOfTribute, typeof(PoolOfTribute) },
            // The standalone Bardam profile registers territory 1143 through ProfileMechanics.
            // The standalone Doma Castle profile registers territory 1144 through ProfileMechanics.
            // The standalone Emanation profile registers territory 719 through ProfileMechanics.
            // The standalone Castrum Abania profile registers territory 1145 through ProfileMechanics.
            // The standalone Ala Mhigo profile registers territory 1146 through ProfileMechanics.
            // The standalone Royal Menagerie profile registers territory 679 through ProfileMechanics.
            // The standalone Skalla profile registers territory 1172 through ProfileMechanics.
            // The standalone Burn profile registers territory 1173 through ProfileMechanics.
            // The standalone Ghimlyt Dark profile registers territory 1174 through ProfileMechanics.

            // 5.0 - Shadowbringers
            // Story Titania uses a distinct territory from the Extreme trial.
            { (ZoneId)845, typeof(DancingPlague) },
            // Innocence normal has its own territory; Extreme uses a different handler.
            { (ZoneId)846, typeof(Immaculate) },
            // Normal Hades owns its readiness and trial-specific movement leases.
            { (ZoneId)847, typeof(DyingGasp) },
            // The Holminster Switch duty profile owns territory 837 through ProfileMechanics.
            { ZoneId.DohnMheg, typeof(DohnMheg) },
            { ZoneId.TheQitanaRavel, typeof(QitanaRavel) },
            { ZoneId.MalikahsWell, typeof(MalikahsWell) },
            { ZoneId.MtGulg, typeof(MtGulg) },
            { ZoneId.Amaurot, typeof(Amaurot) },
            { ZoneId.TheGrandCosmos, typeof(GrandCosmos) },
            { ZoneId.AnamnesisAnyder, typeof(AnamnesisAnyder) },
            { ZoneId.TheHeroesGauntlet, typeof(HeroesGauntlet) },
            { ZoneId.MatoyasRelict, typeof(MatoyasRelict) },
            { ZoneId.Paglthan, typeof(Paglthan) },
            // The Shisui duty profile registers territory 1367 through ProfileMechanics.
            { ZoneId.EurekaAnemos, typeof(EurekaAnemos) },
            { ZoneId.EurekaPagos, typeof(EurekaPagos) },
            { ZoneId.EurekaPyros, typeof(EurekaPyros) },

            // 6.0 - Endwalker
            { ZoneId.TheTowerOfZot, typeof(TowerOfZot) },
            { ZoneId.TheTowerOfBabil, typeof(TowerOfBabil) },
            { ZoneId.Vanaspati, typeof(Vanaspati) },
            { ZoneId.KtisisHyperboreia, typeof(KtisisHyperboreia) },
            { ZoneId.TheAitiascope, typeof(Aitiascope) },
            // The standalone Mothercrystal profile registers territory 995 through ProfileMechanics.
            { ZoneId.TheDeadEnds, typeof(DeadEnds) },
            // The standalone Alzadaal's Legacy profile owns encounter registration in territory 1050.
            { ZoneId.TheFellCourtOfTroia, typeof(FellCourtOfTroia) },
            { ZoneId.LapisManalis, typeof(LapisManalis) },
            { ZoneId.TheAetherfont, typeof(Aetherfont) },
            { ZoneId.TheLunarSubterrane, typeof(LunarSubterrane) },

            // 6.0 - Endwalker - Fates
            { ZoneId.UltimaThule, typeof(UltimaThule) },

            // 7.0 - Dawntrail
            { ZoneId.AFatherFirst, typeof(FatherFirst) },
            { ZoneId.YakTel, typeof(FeatOfBrotherhood) },
            { ZoneId.Ihuykatumu, typeof(Ihuykatumu) },
            { ZoneId.WorqorZormor, typeof(WorqorZormor) },
            { ZoneId.WorqorLarDor, typeof(WorqorLarDor) },
            { ZoneId.SkydeepCenote, typeof(SkydeepCenote) },
            { ZoneId.Vanguard, typeof(Vanguard) },
            { ZoneId.Origenics, typeof(Origenics) },
            { ZoneId.Everkeep, typeof(Everkeep) },
            // Territory 1202 is registered by its standalone profile.
            { ZoneId.Alexandria, typeof(Alexandria) },
            { ZoneId.YuweyawataFieldStation, typeof(YuweyawataFieldStation) },
            { ZoneId.SouthHorn, typeof(SouthHorn) },
            { ZoneId.Underkeep, typeof(Underkeep) },
            // Normal Recollection has a dedicated territory, so it can be registered without
            // risking activation in the separate Extreme encounter.
            { ZoneId.Recollection, typeof(Recollection) },
            { ZoneId.MesoTerminal, typeof(MesoTerminal) },
            { ZoneId.AgelessNecropolis, typeof(AgelessNecropolis) },
            { ZoneId.Mistwake, typeof(Mistwake) },
            // The normal trial has a dedicated territory, so its elevation-aware movement cannot
            // leak into the mechanically different Extreme encounter.
            { ZoneId.HellOnRails, typeof(HellOnRails) },
            { ZoneId.Clyteum, typeof(Clyteum) },
            // Normal Enuo has distinct stack, shelter and arena behavior from Extreme.
            { ZoneId.TheUnmaking, typeof(Unmaking) },
            // Normal Tsukuyomi has its own trial lifecycle and mechanic ownership.
            // The standalone Castrum Fluminis profile registers territory 778 through ProfileMechanics.
        };
    private static AbstractDungeon _currentDungeon = null;
    private static bool _clear = false;

    // The prototype cannot override built-ins: their pulse owners remain unchanged.
    internal static bool HasBuiltInHandler(ushort zoneId) => AvailableDungeons.ContainsKey((ZoneId)zoneId);

    internal static void ClearCurrent()
    {
        _clear = true;
    }

    /// <summary>
    /// Executes dungeon logic for the current dungeon.
    /// </summary>
    /// <returns><see langword="true"/> if this behavior expected/handled execution.</returns>
    public static async Task<bool> RunAsync()
    {
        await CommonTasks.HandleLoading();

        ZoneId currentZoneId = (ZoneId)WorldManager.ZoneId;

        if (!AvailableDungeons.ContainsKey(currentZoneId) && _currentDungeon == null)
        {
            var profileResult = await ProfileMechanics.RunAsync((ushort)currentZoneId,
                ff14bot.NeoProfiles.NeoProfileManager.CurrentProfile?.Path);
            if (profileResult.Registered) return profileResult.Handled;
        }

        if (_currentDungeon?.ZoneId != currentZoneId || _clear)
        {
            //Logger.Debug($"Current dungeon: {_currentDungeon?.ZoneId}, Current zone: {currentZoneId}, Clear flag: {_clear}");
            // Doma preserves the user’s SideStep setting across the base lifecycle.
            if (_currentDungeon is DohnMheg departingDohn)
                departingDohn.PrepareBoundary(leaving: true);
            // Preserve Ihuykatumu's borrowed SideStep state across the base callback.
            if (_currentDungeon is Ihuykatumu departingIhuykatumu)
                departingIhuykatumu.PrepareBoundary(leaving: true);
            // Preserve Zot's SideStep lease across the inherited boundary callback.
            if (_currentDungeon is TowerOfZot departingZot)
                departingZot.PrepareBoundary(leaving: true);
            // Preserve Malikah's borrowed SideStep value across the base callbacks.
            if (_currentDungeon is MalikahsWell departingMalikah)
                departingMalikah.PrepareBoundary(leaving: true);
            await (_currentDungeon?.OnExitDungeonAsync() ?? Task.CompletedTask);

            if (AvailableDungeons.TryGetValue(currentZoneId, out Type newDungeon))
            {
                //Logger.Debug($"Instantiating dungeon class {newDungeon}");
                _currentDungeon = (AbstractDungeon)Activator.CreateInstance(newDungeon);
                if (_currentDungeon is DohnMheg enteringDohn)
                    enteringDohn.PrepareBoundary(leaving: false);
                if (_currentDungeon is Ihuykatumu enteringIhuykatumu)
                    enteringIhuykatumu.PrepareBoundary(leaving: false);
                if (_currentDungeon is TowerOfZot enteringZot)
                    enteringZot.PrepareBoundary(leaving: false);
                if (_currentDungeon is MalikahsWell enteringMalikah)
                    enteringMalikah.PrepareBoundary(leaving: false);
                await (_currentDungeon?.OnEnterDungeonAsync() ?? Task.CompletedTask);
            }
            else
            {
                _currentDungeon = null;
            }

            _clear = false;
        }

        return await (_currentDungeon?.RunAsync() ?? Task.FromResult(false));
    }
}

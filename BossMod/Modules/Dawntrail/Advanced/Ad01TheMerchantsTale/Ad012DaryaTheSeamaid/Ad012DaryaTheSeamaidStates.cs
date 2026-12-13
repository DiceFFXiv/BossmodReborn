namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid;

sealed class Ad012DaryaTheSeamaidStates : StateMachineBuilder
{
    public Ad012DaryaTheSeamaidStates(BossModule module) : base(module)
    {
        TrivialPhase()
            .ActivateOnEnter<PiercingPlunge>()
            .ActivateOnEnter<SurgingCurrent>()
            .ActivateOnEnter<AquaBall>()
            .ActivateOnEnter<Hydrocannon>()
            .ActivateOnEnter<CeaselessCurrent>()
            .ActivateOnEnter<Hydrofall>()
            .ActivateOnEnter<SwimmingInTheAir>()
            .ActivateOnEnter<NearFarTide>()
            .ActivateOnEnter<EchoedSerenade>()
            .ActivateOnEnter<SunkenTreasure>()
            .ActivateOnEnter<SunkenTreasureAssign>()
            .ActivateOnEnter<Hydrobullet>()
            .ActivateOnEnter<SeaShackles>()
            .ActivateOnEnter<AquaSpear>()
            .ActivateOnEnter<AquaSpearGather>()
            .ActivateOnEnter<TidalWave>()
            .ActivateOnEnter<TidalWaveSafeZones>()
            .ActivateOnEnter<BossRecenter>()
            .ActivateOnEnter<HydrobulletSpread>()
            .ActivateOnEnter<TidalSpout>()
            .ActivateOnEnter<AlluringOrder>();
    }
}

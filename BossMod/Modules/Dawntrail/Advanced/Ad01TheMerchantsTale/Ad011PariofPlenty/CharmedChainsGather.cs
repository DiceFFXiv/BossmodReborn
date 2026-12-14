namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad011PariofPlenty;

// Charméd Chains: the chain breaks once the pair is about 24 m farther apart than when it was attached
// (replays: attached at 1.0-3.1 m -> broke at 24.7-27.0 m; attached at 19.5 m -> still holding at 38 m, about the arena width, and both died).
// So when the boss starts the cast, everyone gathers on the boss's position at that moment; once the chain is attached,
// breaking it is left to the generic Chains AI. Movement hints are only given in auto mode.
sealed class CharmedChainsGather(BossModule module) : BossComponent(module)
{
    // the spot keeps this distance from the half-arena Fableflight cleave, which starts casting right after the chains (0.6 s later in the replays);
    // same value as AutoMode.HoldAt's arrival tolerance, so a player held near the spot stays out of the cleave
    private const float CleaveMargin = 1f;
    // gathered players keep this far from each other, so lag can't make them walk back and forth through each other
    private const float PlayerClearance = 2f;
    private const float SearchStep = 0.5f;
    private const float SearchMaxRadius = 40f; // arena is 40 x 40
    private const int SearchDirections = 72; // 5 degree steps, 0 = north, clockwise

    private WPos? _bossSpot;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (caster != Module.PrimaryActor)
            return;
        // safety net: any other boss cast means the gathering is over even if no chain was seen
        _bossSpot = spell.Action.ID == (uint)AID.CharmdChains ? caster.Position : null;
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.CharmedChain)
            _bossSpot = null;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (_bossSpot is not WPos bossSpot || !AutoMode.Enabled)
            return;

        AutoMode.HoldAt(hints, actor, GatherSpot(slot, actor, bossSpot));

        var party = Raid.WithoutSlot(false, true, true);
        var len = party.Length;
        for (var i = 0; i < len; ++i)
        {
            var p = party[i];
            if (p != actor)
                hints.AddForbiddenZone(new SDCircle(p.Position, PlayerClearance));
        }
    }

    // the boss's position, or the nearest point to it that is in the arena and at least CleaveMargin outside every Fableflight cleave;
    // candidates are searched in a fixed order so every client picks the same point
    private WPos GatherSpot(int slot, Actor actor, WPos bossSpot)
    {
        var fableflight = Module.FindComponent<SimpleFableFlight>();
        if (fableflight == null)
            return bossSpot;
        var cleaves = fableflight.ActiveAOEs(slot, actor);
        if (cleaves.Length == 0 || IsSafe(bossSpot, cleaves))
            return bossSpot;

        for (var r = SearchStep; r <= SearchMaxRadius; r += SearchStep)
        {
            for (var i = 0; i < SearchDirections; ++i)
            {
                var p = bossSpot + r * (180f - i * 360f / SearchDirections).Degrees().ToDirection();
                if (Arena.InBounds(p) && IsSafe(p, cleaves))
                    return p;
            }
        }
        return bossSpot;
    }

    private static bool IsSafe(WPos p, ReadOnlySpan<Components.GenericAOEs.AOEInstance> cleaves)
    {
        var len = cleaves.Length;
        for (var i = 0; i < len; ++i)
        {
            ref readonly var c = ref cleaves[i];
            if (c.Check(p))
                return false;
            // margin: the point must stay outside even when moved CleaveMargin in any of 8 directions
            for (var d = 0; d < 8; ++d)
            {
                if (c.Check(p + CleaveMargin * (d * 45f).Degrees().ToDirection()))
                    return false;
            }
        }
        return true;
    }
}

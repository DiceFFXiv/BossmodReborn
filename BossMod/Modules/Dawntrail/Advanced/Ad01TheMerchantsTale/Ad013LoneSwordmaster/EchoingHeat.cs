namespace BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster;

// Echoing Heat / Wolf's Crossing / Echoing Eight: 4 rounds of 8m circles baited on every player (rounds 1-3 leave puddles, round 4 is followed by 8-way crosses),
// a boss-centered cross (Wolf's Crossing) is fixed before round 2 and resolves together with it
// when automated, everyone drops all circles on the same planned spots, computed only from shared data (boss position at Echoing Heat cast start,
// arena center, Wolf's Crossing cast) so that every client agrees:
// - after Heaven's Confluence (both in/out hits and the near/far hit resolved) go to the boss position at that moment (stop on arrival or when Echoing Heat starts)
// - drop 1: on the line boss -> arena center, 8m from the boss (arena center if closer)
// - drop 2: 9m from drop 1 in direction d1, chosen by the quadrant of drop 1, or of the boss if drop 1 is the arena center (NE: S, NW: E, SW: N, SE: W, exact center: N)
// - drop 3: 9m from drop 2 in direction d2 = d1 rotated 90 degrees clockwise, pushed further along d2 if that spot is inside the Wolf's Crossing cross
// - drop 4: 9m from drop 3 in direction d3 = d2 rotated 90 degrees clockwise
// players move to the next spot as soon as the previous circle is fixed (cast start); after round 4 is fixed, normal AI avoidance takes over
// nothing is drawn or restricted during manual play
sealed class EchoingHeatDrops(BossModule module) : BossComponent(module)
{
    private const float Drop1Distance = 8f;
    private const float Step = 9f; // puddle radius 8 + margin
    private const float CrossHalfWidth = 4f;
    private const float CrossLength = 40f;
    private const float CrossMargin = 1f;
    private const float MaxCrossSlide = 10f; // full arm width incl. margin
    private const float SlideStep = 0.25f;
    private const float ArrivalDistance = 1f;
    private const int Rounds = 4;

    // confluence -> gather
    private bool _confluenceDone;
    private bool _nearFarDone;
    private WPos? _gather;
    private readonly HashSet<ulong> _arrived = [];

    // drops
    private bool _active;
    private int _fixedRounds;
    private DateTime _lastHush;
    private readonly WPos[] _drops = new WPos[Rounds];
    private WDir _d1, _d2;
    private readonly List<(WPos origin, Angle rotation)> _crosses = [];

    private static WDir RotateCW(WDir d) => new(-d.Z, d.X); // N -> E -> S -> W (north = -Z)

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.HeavensConfluenceIn1:
            case (uint)AID.HeavensConfluenceOut1:
                _confluenceDone = false;
                _nearFarDone = false;
                break;
            case (uint)AID._Weaponskill_EchoingHeat:
                // during the Malefic Alignment / Will of the Underworld combo the drops are planned by MaleficHeatSequence
                if (Module.FindComponent<MaleficHeatSequence>()?.Active ?? false)
                {
                    _gather = null;
                    _active = false;
                }
                else
                {
                    StartDrops(caster.Position);
                }
                break;
            case (uint)AID.WolfsCrossing:
                _crosses.Add((spell.LocXZ, spell.Rotation));
                break;
            case (uint)AID.EchoingHush:
            case (uint)AID.EchoingHush1:
                if (_active)
                {
                    var now = WorldState.CurrentTime;
                    if (now > _lastHush.AddSeconds(1d))
                    {
                        OnRoundFixed();
                    }
                    _lastHush = now;
                }
                break;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID.HeavensConfluenceIn2:
            case (uint)AID.HeavensConfluenceOut2:
                _confluenceDone = true;
                TryStartGather();
                break;
            case (uint)AID.NearToHeavenSolo:
            case (uint)AID.NearToHeavenMulti:
            case (uint)AID.FarFromHeavenSolo:
            case (uint)AID.FarFromHeavenMulti:
                _nearFarDone = true;
                TryStartGather();
                break;
        }
    }

    private void TryStartGather()
    {
        if (_confluenceDone && _nearFarDone)
        {
            _confluenceDone = false;
            _nearFarDone = false;
            _gather = Module.PrimaryActor.Position;
            _arrived.Clear();
        }
    }

    private void StartDrops(WPos boss)
    {
        _gather = null;
        _crosses.Clear();
        _fixedRounds = 0;
        _active = true;

        var center = Arena.Center;
        var toCenter = center - boss;
        var isCenter = toCenter.LengthSq() <= Drop1Distance * Drop1Distance;
        var drop1 = isCenter ? center : boss + Drop1Distance * toCenter.Normalized();
        _drops[0] = drop1;

        // quadrant of drop 1 relative to the arena center, x = east, y = north
        // if drop 1 is the arena center, use the quadrant of the boss instead, so that drop 2 always moves away from the boss
        // (this keeps drop 3 out of the cross arm parallel to d2)
        var r = isCenter ? boss - center : drop1 - center;
        var x = r.X;
        var y = -r.Z;
        WDir north = new(0f, -1f), south = new(0f, 1f), east = new(1f, 0f), west = new(-1f, 0f);
        _d1 = x == 0f && y == 0f ? north
            : x > 0f && y >= 0f ? south // 1st quadrant
            : x <= 0f && y > 0f ? east // 2nd quadrant
            : x < 0f && y <= 0f ? north // 3rd quadrant
            : west; // 4th quadrant
        _d2 = RotateCW(_d1);
    }

    private void OnRoundFixed()
    {
        ++_fixedRounds;
        switch (_fixedRounds)
        {
            case 1:
                _drops[1] = _drops[0] + Step * _d1;
                break;
            case 2:
                _drops[2] = Drop3();
                break;
            case 3:
                _drops[3] = _drops[2] + Step * RotateCW(_d2);
                break;
            default:
                _active = false; // round 4 fixed: normal avoidance from now on
                break;
        }
    }

    private WPos Drop3()
    {
        var basePos = _drops[1] + Step * _d2;
        for (var slide = 0f; slide <= MaxCrossSlide; slide += SlideStep)
        {
            var p = basePos + slide * _d2;
            if (!InCross(p))
            {
                return p;
            }
        }
        return basePos; // could not leave the cross: keep the regular spot, forbidden zones handle the rest
    }

    private bool InCross(WPos p)
    {
        const float halfWidth = CrossHalfWidth + CrossMargin;
        var count = _crosses.Count;
        for (var i = 0; i < count; ++i)
        {
            var (origin, rotation) = _crosses[i];
            var dir = rotation.ToDirection();
            var offset = p - origin;
            var along = offset.Dot(dir);
            var across = offset.Dot(dir.OrthoL());
            if (Math.Abs(across) < halfWidth && Math.Abs(along) <= CrossLength || Math.Abs(along) < halfWidth && Math.Abs(across) <= CrossLength)
            {
                return true;
            }
        }
        return false;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Ad01TheMerchantsTale.AutoMode.Enabled)
        {
            return;
        }
        if (_active)
        {
            // stand on the spot of the next round until its circle is fixed
            hints.GoalZones.Add(AIHints.GoalProximity(_drops[Math.Min(_fixedRounds, Rounds - 1)], 60f, 100f));
        }
        else if (_gather is WPos gather && !_arrived.Contains(actor.InstanceID))
        {
            if ((actor.Position - gather).LengthSq() <= ArrivalDistance * ArrivalDistance)
            {
                _arrived.Add(actor.InstanceID);
            }
            else
            {
                hints.GoalZones.Add(AIHints.GoalProximity(gather, 60f, 100f));
            }
        }
    }
}

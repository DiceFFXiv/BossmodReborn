namespace BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster;

// Malefic Alignment x2 -> Lash of Light x2 -> Will of the Underworld x4 (half-room burns from the edges) + Echoing Heat x3
// identified by the boss casting Malefic Alignment without Malefic Quartering right before it (the other Alignment combo always follows a Quartering)
// when automated (same plan on every client, computed only from shared data):
// - 1st Alignment: stand 3m south of the center (weak point north), after its hit: 3m west (weak point east)
// - Lash of Light cones: normal AI avoidance
// - after both Lash rounds: go to P1; P(k) -> P(k+1) once Echoing Heat circle k is fixed and half-room burn k has fired; P4 only dodges burn 4
// - P(k) is chosen per quadrant (point on the quadrant diagonal 10m from the center, 19m if one of our puddles is already there):
//   prefer the quadrant safe from burn k and burn k+1 (checked against the actual burn casts, weak points assumed north + east),
//   then the shortest move, then a fixed order; P(k) is locked when circle k is fixed
// - ends when burn 4 fires; nothing is drawn or restricted during manual play
sealed class MaleficHeatSequence(BossModule module) : BossComponent(module)
{
    private const float AlignmentOffset = 3f;
    private const float InnerDistance = 10f;
    private const float OuterDistance = 19f; // inner + puddle radius 8 + margin
    private const float BurnLength = 40f;
    private const float BurnHalfWidth = 10f;
    private const float BurnMargin = 1f;
    private const int Rounds = 4;
    private const int Drops = 3;

    private static readonly float Diag = MathF.Sqrt(0.5f);
    private static readonly WDir[] Quadrants = [new(Diag, -Diag), new(-Diag, -Diag), new(-Diag, Diag), new(Diag, Diag)]; // NE, NW, SW, SE (north = -Z)

    private enum Stage { None, Alignment1, Alignment2, Burns }

    private uint _lastBossCast;
    private Stage _stage;
    private bool _alignment2Cast;
    private DateTime _lastAlignmentHit, _lastLash, _lastBurnCast, _lastBurnHit, _lastCircle;
    private int _lashRounds, _burnRoundsCast, _burnsFired, _circlesFixed;
    private bool _echoingHeatStarted;
    private readonly List<(WPos origin, Angle rotation)>[] _burns = [[], [], [], []];
    private readonly WPos[] _plan = new WPos[Rounds];
    private int _locked; // number of locked positions

    public bool Active => _stage != Stage.None;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        if (caster == Module.PrimaryActor)
        {
            if (id == (uint)AID._Weaponskill_MaleficAlignment && _lastBossCast != (uint)AID._Weaponskill_MaleficQuartering)
            {
                if (_stage is Stage.Alignment1 or Stage.Alignment2)
                {
                    _alignment2Cast = true; // second Alignment of the pair
                }
                else
                {
                    Start();
                }
            }
            _lastBossCast = id;
        }
        if (_stage == Stage.None)
        {
            return;
        }
        var now = WorldState.CurrentTime;
        switch (id)
        {
            case (uint)AID._Weaponskill_EchoingHeat:
                _echoingHeatStarted = true;
                break;
            case (uint)AID.WillOfTheUnderworld:
                if (now > _lastBurnCast.AddSeconds(1d))
                {
                    ++_burnRoundsCast;
                }
                _lastBurnCast = now;
                if (_burnRoundsCast <= Rounds)
                {
                    _burns[_burnRoundsCast - 1].Add((spell.LocXZ, spell.Rotation));
                }
                break;
            case (uint)AID.EchoingHush:
            case (uint)AID.EchoingHush1:
                if (now > _lastCircle.AddSeconds(1d))
                {
                    ++_circlesFixed;
                    if (_circlesFixed <= Drops && _locked < _circlesFixed)
                    {
                        _plan[_circlesFixed - 1] = Plan(_circlesFixed - 1);
                        _locked = _circlesFixed;
                    }
                }
                _lastCircle = now;
                break;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (_stage == Stage.None)
        {
            return;
        }
        var now = WorldState.CurrentTime;
        switch (spell.Action.ID)
        {
            case (uint)AID.MaleficAlignment:
                if (now > _lastAlignmentHit.AddSeconds(1d))
                {
                    if (_stage == Stage.Alignment1)
                    {
                        _stage = Stage.Alignment2;
                    }
                    else if (_stage == Stage.Alignment2 && _alignment2Cast)
                    {
                        _stage = Stage.Burns;
                    }
                }
                _lastAlignmentHit = now;
                break;
            case (uint)AID.LashOfLight:
                if (now > _lastLash.AddSeconds(1d))
                {
                    ++_lashRounds;
                }
                _lastLash = now;
                break;
            case (uint)AID.WillOfTheUnderworld:
                if (now > _lastBurnHit.AddSeconds(1d))
                {
                    if (++_burnsFired >= Rounds)
                    {
                        _stage = Stage.None; // done
                    }
                }
                _lastBurnHit = now;
                break;
        }
    }

    private void Start()
    {
        _stage = Stage.Alignment1;
        _alignment2Cast = false;
        _lashRounds = _burnRoundsCast = _burnsFired = _circlesFixed = _locked = 0;
        _echoingHeatStarted = false;
        foreach (var b in _burns)
        {
            b.Clear();
        }
    }

    // index (0-based) of the position we should currently be heading to
    private int CurrentStep()
    {
        var j = 0;
        while (j < Rounds - 1 && _circlesFixed > j && _burnsFired > j)
        {
            ++j;
        }
        return j;
    }

    private WPos Plan(int step)
    {
        var center = Arena.Center;
        var prev = step == 0 ? center + new WDir(-AlignmentOffset, 0f) : _plan[step - 1];
        var bestTier = int.MaxValue;
        var bestDist = float.MaxValue;
        var best = center;
        for (var q = 0; q < Quadrants.Length; ++q)
        {
            var inner = center + InnerDistance * Quadrants[q];
            var outer = center + OuterDistance * Quadrants[q];
            var free = !Occupied(inner, step);
            var p = free ? inner : outer;
            free = free || !Occupied(outer, step);
            var safeNow = !InWeakBurn(p, step);
            var safeNext = step + 1 >= Rounds || !InWeakBurn(p, step + 1);
            var tier = (safeNow && safeNext ? 0 : safeNow ? 1 : 2) + (free ? 0 : 3);
            var dist = (p - prev).LengthSq();
            if (tier < bestTier || tier == bestTier && dist < bestDist - 0.01f)
            {
                bestTier = tier;
                bestDist = dist;
                best = p;
            }
        }
        return best;
    }

    // our own puddles are at the locked drop positions before this step; a spot closer than puddle radius + margin is occupied
    private bool Occupied(WPos p, int step)
    {
        const float minDistSq = (OuterDistance - InnerDistance) * (OuterDistance - InnerDistance) - 0.01f;
        var count = Math.Min(step, Drops);
        for (var i = 0; i < count; ++i)
        {
            if ((p - _plan[i]).LengthSq() < minDistSq)
            {
                return true;
            }
        }
        return false;
    }

    // is p hit by a burn of the given round coming from north or east (planned weak points)?
    private bool InWeakBurn(WPos p, int round)
    {
        var burns = _burns[round];
        var count = burns.Count;
        for (var i = 0; i < count; ++i)
        {
            var (origin, rotation) = burns[i];
            var dir = rotation.ToDirection();
            var fromNorth = dir.Z > 0.7f; // facing south
            var fromEast = dir.X < -0.7f; // facing west
            if (!fromNorth && !fromEast)
            {
                continue;
            }
            var offset = p - origin;
            var along = offset.Dot(dir);
            var across = offset.Dot(dir.OrthoL());
            if (along >= -BurnMargin && along <= BurnLength + BurnMargin && Math.Abs(across) <= BurnHalfWidth + BurnMargin)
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
        WPos? goal = null;
        var center = Arena.Center;
        switch (_stage)
        {
            case Stage.Alignment1:
                goal = center + new WDir(0f, AlignmentOffset);
                break;
            case Stage.Alignment2:
                goal = center + new WDir(-AlignmentOffset, 0f);
                break;
            case Stage.Burns:
                if (_lashRounds >= 2 || _echoingHeatStarted || _circlesFixed > 0)
                {
                    var step = CurrentStep();
                    goal = step < _locked ? _plan[step] : Plan(step);
                }
                break;
        }
        if (goal is WPos g)
        {
            hints.GoalZones.Add(AIHints.GoalProximity(g, 60f, 100f));
        }
    }
}

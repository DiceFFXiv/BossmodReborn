namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad011PariofPlenty;

// Burning Pillar: 4 rounds of 10m circles on every player at once, each leaves a persistent fire puddle
// the puddle actor spawns slightly after the cast resolves, so the cast position is kept as a predicted puddle until the real one appears
sealed class BurningPillar(BossModule module) : Components.VoidzoneAtCastTarget(module, 10f, (uint)AID.BurningPillar, GetPuddles, 0.8d)
{
    private static Actor[] GetPuddles(BossModule module)
    {
        var enemies = module.Enemies((uint)OID.SparkPuddle);
        var count = enemies.Count;
        var index = 0;
        var puddles = new Actor[count];
        for (var i = 0; i < count; ++i)
        {
            var z = enemies[i];
            if (z.EventState != 7)
            {
                puddles[index++] = z;
            }
        }
        return puddles[..index];
    }
}

// common drop spot for Burning Pillar, so that all puddles overlap and never split the arena before the final stack
// every client must pick the same spot, so the choice depends only on shared state:
// arena center, visible map aoes (Impassioned Sparks), cast positions of previous pillars, existing puddles and the previous drop direction
// player positions and timers are never used; the spot is recomputed whenever this state changes (map aoe appears/resolves, pillar cast, puddle spawn),
// which happens in the same order on every client
// spots lie on a ring around the stationary boss; the first spot is the first free direction clockwise from north,
// later spots rotate ~90 degrees from the previous one (just outside the previous puddle), preferring the previous rotation direction
// once the 4th round is fixed, the same planner gives a 5th spot (away from all puddles and the 4th circles) where everyone stacks for Fire Well,
// otherwise everyone waits inside the 4th circles for the stack partners and nobody moves; ends when Fire Well resolves
sealed class BurningPillarDrop(BossModule module) : BossComponent(module)
{
    private const int Directions = 16; // 22.5 degree steps, 0 = north, clockwise
    private const int MaxDrops = 4;
    private const float Ring = 8f; // chord for 4 steps (90 degrees) = 11.3m > puddle radius
    private const float PuddleRadius = 10f;
    private const float MapAoeRadius = 8f;
    private const float Margin = 1.5f;
    private const float BoundsMargin = 1.5f;
    private static readonly float[] FallbackRings = [11f, 14f, 17f];
    private static readonly int[] RotationOffsets = [4, -4, 5, -5, 6, -6, 7, -7, 8, 3, -3, 2, -2, 1, -1, 0];

    private bool _active;
    private int _rounds;
    private DateTime _lastPillar;
    private int _prevDir = -1;
    private int _rotation = 1; // +1 clockwise, -1 counterclockwise
    private int _targetDir = -1;
    private WPos? _target;
    private readonly List<WPos> _drops = []; // cast positions of all pillars so far
    private readonly List<(Actor caster, WPos pos)> _mapAoes = [];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        // safety net: after the last round, the boss starting another cast means the stack is over
        if (_active && _rounds >= MaxDrops && caster == Module.PrimaryActor && spell.Action.ID != (uint)AID.ImpassionedSparks)
        {
            _active = false;
            _target = null;
        }
        switch (spell.Action.ID)
        {
            case (uint)AID.ImpassionedSparks:
                _active = true;
                _rounds = 0;
                _prevDir = -1;
                _rotation = 1;
                _targetDir = -1;
                _target = null;
                _drops.Clear();
                _mapAoes.Clear();
                break;
            case (uint)AID.ImpassionedSparks3:
                _mapAoes.Add((caster, spell.LocXZ));
                break;
            case (uint)AID.BurningPillar:
                if (!_active)
                {
                    break;
                }
                var now = WorldState.CurrentTime;
                if (now > _lastPillar.AddSeconds(1d))
                {
                    // new round: remember the planned direction as the base for the next spot
                    if (_targetDir >= 0)
                    {
                        if (_prevDir >= 0)
                        {
                            var diff = ((_targetDir - _prevDir) % Directions + Directions) % Directions;
                            if (diff != 0 && diff != Directions / 2)
                            {
                                _rotation = diff < Directions / 2 ? 1 : -1;
                            }
                        }
                        _prevDir = _targetDir;
                    }
                    ++_rounds; // after the last round, the next planned spot becomes the stack spot for Fire Well
                }
                _lastPillar = now;
                _drops.Add(caster.Position);
                break;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.FireWell && _active && _rounds >= MaxDrops)
        {
            _active = false; // stack resolved
            _target = null;
        }
    }

    public override void OnCastFinished(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.ImpassionedSparks3)
        {
            var count = _mapAoes.Count;
            for (var i = 0; i < count; ++i)
            {
                if (_mapAoes[i].caster == caster)
                {
                    _mapAoes.RemoveAt(i);
                    break;
                }
            }
        }
    }

    public override void Update()
    {
        if (_active)
        {
            Plan();
        }
    }

    private void Plan()
    {
        var center = Arena.Center;
        // ring candidates, in preference order
        for (var r = -1; r < FallbackRings.Length; ++r)
        {
            var radius = r < 0 ? Ring : FallbackRings[r];
            for (var i = 0; i < Directions; ++i)
            {
                var dir = CandidateDirection(i);
                var p = center + radius * DirVector(dir);
                if (IsValid(p))
                {
                    _targetDir = dir;
                    _target = p;
                    return;
                }
            }
        }
        // last resort: free grid point closest to the center, ties resolved by scan order
        var half = Arena.Bounds.Radius - BoundsMargin;
        WPos? best = null;
        var bestDistSq = float.MaxValue;
        for (var x = -half; x <= half; x += 1f)
        {
            for (var z = -half; z <= half; z += 1f)
            {
                var p = center + new WDir(x, z);
                var distSq = x * x + z * z;
                if (distSq < bestDistSq && IsValid(p))
                {
                    best = p;
                    bestDistSq = distSq;
                }
            }
        }
        _targetDir = -1;
        _target = best;
    }

    // i-th preferred direction: first drop scans clockwise from north, later drops try 90 degrees first, preferring the previous rotation
    private int CandidateDirection(int i)
    {
        if (_prevDir < 0)
        {
            return i;
        }
        var dir = _prevDir + _rotation * RotationOffsets[i];
        return (dir % Directions + Directions) % Directions;
    }

    private static WDir DirVector(int dir)
    {
        var a = dir * (2f * MathF.PI / Directions);
        return new(MathF.Sin(a), -MathF.Cos(a));
    }

    private bool IsValid(WPos p)
    {
        var half = Arena.Bounds.Radius - BoundsMargin;
        var d = p - Arena.Center;
        if (Math.Abs(d.X) > half || Math.Abs(d.Z) > half)
        {
            return false;
        }
        const float mapLimitSq = (MapAoeRadius + Margin) * (MapAoeRadius + Margin);
        var countMap = _mapAoes.Count;
        for (var i = 0; i < countMap; ++i)
        {
            if ((p - _mapAoes[i].pos).LengthSq() < mapLimitSq)
            {
                return false;
            }
        }
        const float puddleLimitSq = (PuddleRadius + Margin) * (PuddleRadius + Margin);
        var countDrops = _drops.Count;
        for (var i = 0; i < countDrops; ++i)
        {
            if ((p - _drops[i]).LengthSq() < puddleLimitSq)
            {
                return false;
            }
        }
        var puddles = Module.Enemies((uint)OID.SparkPuddle);
        var countPuddles = puddles.Count;
        for (var i = 0; i < countPuddles; ++i)
        {
            var z = puddles[i];
            if (z.EventState != 7 && (p - z.Position).LengthSq() < puddleLimitSq)
            {
                return false;
            }
        }
        return true;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (AutoMode.Enabled && _active && _target is WPos target)
        {
            // map aoes and puddles stay forbidden zones; the goal only pulls everyone towards the same spot
            AutoMode.HoldAt(hints, actor, target);
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_active && _target != null)
        {
            hints.Add(_rounds >= MaxDrops ? "Stack on the marked spot!" : "Drop fire puddle on the marked spot together!", false);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_active && _target is WPos target)
        {
            Arena.ZoneCircleOutline(target, 1f, Colors.Safe);
        }
    }
}

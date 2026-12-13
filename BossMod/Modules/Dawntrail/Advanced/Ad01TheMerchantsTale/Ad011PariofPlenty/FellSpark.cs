namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad011PariofPlenty;

// Fell Spark (during the four half-room cleaves, Wheel of Fireflight): boss tethers a player, every hit on the tethered player applies Dark Resistance Down,
// a second hit while the debuff is active is lethal; debuff duration depends on party size, so the same player may take the tether again later
// all players rank the party by (remaining debuff time, instance ID), players without the debuff count as 0s; the top ranked player should hold the tether
// the receiver is chosen once, when the current holder receives the debuff, and kept until the tether moves (re-chosen if the receiver dies)
//
// when automated, everyone follows a fixed choreography so the tether never jumps to someone by accident; coordinates: boss center = origin,
// x = east, y = north, r = boss hitbox radius, angles from +x counterclockwise; s = +1 if the next half-room cleave leaves north safe, -1 for south
// (only north/south cleaves are handled; for east/west the same layout would be rotated by 90 degrees)
// first round (cleave side may or may not be known yet, cleave danger zones are ignored by the AI until everyone reached its first spot):
// - approach (from the first tether): the holder walks along its line to the boss, to 1m from the boss center; everyone else walks along its own line
//   to the boss until y = +-3 (sign = side it started on, y >= 0 counts as north; players already closer than 3m move away to y = +-3 keeping x);
//   targets are fixed from the positions at the first tether; arrival is judged by y only, since the next steps never change y again
//   (other clients see positions with lag and may miss a short stay at the exact target point, but y stays put afterwards);
//   non-holders always avoid the area within 1m of the holder's tether line (target shifted along y = +-3 if it falls inside), until everyone arrived
// - align x: x only: holder to x = r*cos45 (east), everyone else to x = r*cos105 (west)
// - wait until the first cleave side s is known, then y only (= spread below): holder to H, everyone else to O
// - spread: the holder goes to H = (r, s*45deg), everyone else to O = (r, s*105deg); stay still there
// - pass: after a hit, the receiver goes to the middle between boss and holder; holder and everyone else stay still until the tether moves
// - after the pass: the previous holder goes to (0, y of H) (straight west); the new holder waits until the previous holder's x is smaller than its own, then goes to H;
//   everyone else stays still until the new holder arrived (judged by x only, no timeout);
//   then the next cleave's side is used for the next spread (new holder to H, everyone else to O)
// dashes are forbidden from the first tether until the 4th tether hit; casts are allowed, but cancelled whenever we have to move
// the choreography ends on the 4th hit, when the tether disappears for good, or when the boss starts another cast (safety nets, since it uses forced movement
// which ignores danger areas and arena bounds); destinations outside the arena are never forced
sealed class FellSpark(BossModule module) : BossComponent(module)
{
    private const double TieMargin = 0.5d; // remaining times differ slightly between clients, treat small differences as a tie
    private const float ArrivalTolerance = 0.5f; // used for own stopping and for waiting on others (others are seen with lag, so keep it generous)
    private const float ReceiverTolerance = 0.2f; // the receiver stops more precisely, otherwise it could end up beside the tether line
    private const int Hits = 4;
    private const float ApproachY = 3f; // non-holders approach until y = +-3
    private const float HolderApproach = 1f; // holder approaches until 1m from the boss center
    private const float LineClearance = 1f; // non-holders keep this far from the holder's tether line during the approach

    private enum Phase { None, Approach, AlignX, WaitSide, Spread, AfterPass }

    private Actor? _holder;
    private Actor? _source;
    private Actor? _receiver;
    private Actor? _lastHolder;
    private Actor? _passer; // previous holder right after a pass

    private Phase _phase;
    private int _hits;
    private DateTime _untetheredAt; // tether removed without a new one yet; if none appears in the same frame, the mechanic is over
    private float _side; // +1 north safe, -1 south safe
    private bool _firstSpreadDone; // everyone reached its first H/O spot
    private readonly Dictionary<ulong, (float x, float y)> _startPos = []; // instance ID -> position (boss-centered x east, y north) at the first tether
    private void SetPhase(Phase phase) => _phase = phase;

    // the AI must not react to the first cleave while walking to the first spots
    public bool SuppressCleaveHints => _phase is Phase.Approach or Phase.AlignX or Phase.WaitSide || _phase == Phase.Spread && !_firstSpreadDone;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        // safety net: the boss starting any other cast means the mechanic is over
        if (_phase != Phase.None && caster == Module.PrimaryActor
            && spell.Action.ID is not ((uint)AID.LeftFireflightFourLongNights or (uint)AID.RightFireflightFourLongNights))
        {
            EndChoreography();
        }
    }

    private void EndChoreography()
    {
        SetPhase(Phase.None);
        _passer = null;
        _untetheredAt = default;
    }

    public override void Update()
    {
        if (_phase != Phase.None && _holder == null && _untetheredAt != default && WorldState.CurrentTime > _untetheredAt)
        {
            EndChoreography(); // tether gone for good
        }

        if (_holder == null || _holder.IsDead)
        {
            _receiver = null;
        }
        else if (_receiver != null && _receiver.IsDead)
        {
            ChooseReceiver();
        }

        switch (_phase)
        {
            case Phase.Approach:
                if (_holder != null && AllArrived(a => ApproachTarget(a), Axis.Y))
                {
                    SetPhase(Phase.AlignX);
                }
                break;
            case Phase.AlignX:
                if (_holder != null && AllArrived(a => AlignXTarget(a), Axis.X))
                {
                    SetPhase(Phase.WaitSide);
                }
                break;
            case Phase.WaitSide:
                if (NextSafeSide() is float side)
                {
                    _side = side;
                    SetPhase(Phase.Spread);
                }
                break;
            case Phase.Spread:
                if (!_firstSpreadDone && _receiver == null && _holder != null && AllArrived(a => a == _holder ? HolderSpot() : OthersSpot(), Axis.Both))
                {
                    _firstSpreadDone = true;
                }
                break;
            case Phase.AfterPass:
                // x only: afterwards the new holder only moves along y (to the mirrored spot) or not at all, so a short stay is caught up later by other clients
                var arrived = _holder == null || _source == null || MathF.Abs(_holder.Position.X - HolderSpot().X) <= ArrivalTolerance;
                if (arrived && NextSafeSide() is float next)
                {
                    _side = next;
                    _passer = null;
                    SetPhase(Phase.Spread);
                }
                break;
        }
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID != (uint)TetherID.FellSpark || WorldState.Actors.Find(tether.Target) is not Actor target)
        {
            return;
        }
        var (player, enemy) = Raid.FindSlot(source.InstanceID) >= 0 ? (source, target) : (target, source);
        var passed = _receiver != null && player == _receiver;
        _untetheredAt = default;
        _holder = player;
        _source = enemy;
        _receiver = null; // tether moved, a new receiver is chosen when the new holder gets hit
        if (_phase == Phase.None)
        {
            _hits = 0;
            _firstSpreadDone = false;
            _startPos.Clear();
            foreach (var p in Raid.WithoutSlot(false, true, true))
            {
                _startPos[p.InstanceID] = (East(p.Position), North(p.Position));
            }
            SetPhase(Phase.Approach);
        }
        else if (passed && _phase == Phase.Spread)
        {
            _passer = _lastHolder;
            SetPhase(Phase.AfterPass);
        }
    }

    public override void OnUntethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.FellSpark && (source == _holder || tether.Target == _holder?.InstanceID))
        {
            _lastHolder = _holder;
            _holder = null;
            _source = null;
            _untetheredAt = WorldState.CurrentTime;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.FellSparkHit && _phase != Phase.None && ++_hits >= Hits)
        {
            EndChoreography(); // last hit: choreography over
        }
    }

    public override void OnStatusGain(Actor actor, ref ActorStatus status)
    {
        // the holder just got hit: decide who takes the tether for the next hit
        if (status.ID == (uint)SID.DarkResistanceDown && actor == _holder)
        {
            ChooseReceiver();
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (_receiver == null)
        {
            return;
        }
        if (actor == _holder)
        {
            hints.Add("Stay still until the tether is taken!");
        }
        else if (actor == _receiver)
        {
            hints.Add("Intercept the tether and stay still!");
        }
    }

    // side (+1 north, -1 south) left safe by the next queued half-room cleave, null if not known yet
    private float? NextSafeSide()
    {
        var wheel = Module.FindComponent<WheelOfFireflight>();
        if (wheel == null || wheel.Pending.Length == 0)
        {
            return null;
        }
        return wheel.Pending[0].Rotation.ToDirection().Z > 0f ? 1f : -1f; // cone facing south (+Z) hits the south half
    }

    // layout point (x east, y north) relative to the boss center
    private WPos Point(float x, float y) => Module.PrimaryActor.Position + new WDir(x, -y);
    private WPos Polar(float deg) => Point(R * MathF.Cos(deg.Degrees().Rad), R * MathF.Sin(deg.Degrees().Rad));
    private float R => Module.PrimaryActor.HitboxRadius;
    private WPos HolderSpot() => Polar(_side * 45f);
    private WPos OthersSpot() => Polar(_side * 105f);
    private float North(WPos p) => Module.PrimaryActor.Position.Z - p.Z;
    private float East(WPos p) => p.X - Module.PrimaryActor.Position.X;

    private enum Axis { Both, X, Y }

    private bool AllArrived(Func<Actor, WPos> target, Axis axis)
    {
        foreach (var p in Raid.WithoutSlot(false, true, true))
        {
            var d = target(p) - p.Position;
            var distSq = axis switch
            {
                Axis.X => d.X * d.X,
                Axis.Y => d.Z * d.Z, // y (north) is -Z
                _ => d.LengthSq()
            };
            if (distSq > ArrivalTolerance * ArrivalTolerance)
            {
                return false;
            }
        }
        return true;
    }

    // distance from p to the holder's tether line (boss center -> holder)
    private bool NearHolderLine(WPos p)
    {
        if (_holder == null)
        {
            return false;
        }
        var a = Module.PrimaryActor.Position;
        var ab = _holder.Position - a;
        var lenSq = ab.LengthSq();
        var t = lenSq > 0.0001f ? Math.Clamp((p - a).Dot(ab) / lenSq, 0f, 1f) : 0f;
        return (p - (a + t * ab)).LengthSq() < LineClearance * LineClearance;
    }

    private WPos ApproachTarget(Actor actor)
    {
        // fixed from the position at the first tether (current position for anyone not recorded then)
        var (x0, y0) = _startPos.TryGetValue(actor.InstanceID, out var start) ? start : (East(actor.Position), North(actor.Position));
        if (actor == _holder)
        {
            var len = MathF.Sqrt(x0 * x0 + y0 * y0);
            return len < 0.01f ? actor.Position : Point(HolderApproach / len * x0, HolderApproach / len * y0);
        }
        var sy = y0 >= 0f ? 1f : -1f;
        var x = x0;
        var y = y0;
        if (y * sy > ApproachY)
        {
            x *= ApproachY / Math.Abs(y); // intersection of the line to the boss with y = +-3
        }
        var target = Point(x, sy * ApproachY);
        if (!NearHolderLine(target))
        {
            return target;
        }
        // shift along y = +-3 to the closest point outside the holder's line area
        for (var d = 0.1f; d <= 40f; d += 0.1f)
        {
            var right = Point(x + d, sy * ApproachY);
            if (!NearHolderLine(right) && Arena.InBounds(right))
            {
                return right;
            }
            var left = Point(x - d, sy * ApproachY);
            if (!NearHolderLine(left) && Arena.InBounds(left))
            {
                return left;
            }
        }
        return target;
    }

    private WPos AlignXTarget(Actor actor)
        => Point(R * MathF.Cos((actor == _holder ? 45f : 105f).Degrees().Rad), North(actor.Position));

    private WPos? Destination(Actor actor)
    {
        switch (_phase)
        {
            case Phase.Approach:
                return ApproachTarget(actor);
            case Phase.AlignX:
                return AlignXTarget(actor);
            case Phase.WaitSide:
                return actor.Position; // wait for the first cleave side
            case Phase.Spread:
                if (_receiver != null && _holder != null && _source != null && actor != _holder)
                {
                    // pass: receiver steps between boss and holder, everyone else freezes
                    return actor == _receiver ? new WPos((_source.Position.X + _holder.Position.X) * 0.5f, (_source.Position.Z + _holder.Position.Z) * 0.5f) : actor.Position;
                }
                if (_receiver != null)
                {
                    return actor.Position; // holder waits for the tether to be taken
                }
                return actor == _holder ? HolderSpot() : OthersSpot();
            case Phase.AfterPass:
                if (actor == _holder)
                {
                    // wait until the previous holder has moved further west than us, otherwise walking outwards along the tether
                    // could make it pass back to them (east = +x in the boss-centered layout)
                    if (_passer != null && !_passer.IsDead && _passer.Position.X - Module.PrimaryActor.Position.X >= actor.Position.X - Module.PrimaryActor.Position.X)
                    {
                        return actor.Position;
                    }
                    return HolderSpot();
                }
                if (actor == _passer)
                {
                    return Point(0f, _side * R * MathF.Sqrt(0.5f));
                }
                return actor.Position; // not involved: freeze until the new holder arrived
        }
        return null;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!AutoMode.Enabled || _phase == Phase.None)
        {
            return;
        }
        hints.ForbidDashes = true;
        if (Destination(actor) is not WPos dest)
        {
            return;
        }
        if (_phase == Phase.Approach && actor != _holder)
        {
            // walk with normal pathfinding so the holder's line area can be avoided (top priority); the area is AI-only, not drawn
            if (_holder != null)
            {
                hints.AddForbiddenZone(new SDRect(Module.PrimaryActor.Position, _holder.Position, LineClearance));
                hints.AddForbiddenZone(new SDCircle(_holder.Position, LineClearance));
            }
            AutoMode.HoldAt(hints, actor, dest);
            return;
        }
        if (!Arena.InBounds(dest))
        {
            return; // forced movement ignores the arena bounds, never push anyone out of the walkable area
        }
        var offset = dest - actor.Position;
        var tolerance = _phase == Phase.Spread && _receiver != null && actor == _receiver ? ReceiverTolerance : ArrivalTolerance;
        if (offset.LengthSq() > tolerance * tolerance)
        {
            // move straight there (ignoring the AI's own positioning), cancelling any cast
            hints.ForcedMovement = offset.ToVec3();
            hints.MaxCastTime = 0f;
            hints.ForceCancelCastMechanic = true;
        }
        else
        {
            hints.ForcedMovement = new(0f);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_holder == null || _source == null)
        {
            return;
        }
        Arena.AddLine(_source.Position, _holder.Position, _receiver != null ? Colors.Danger : Colors.Safe);
    }

    public override PlayerPriority CalcPriority(int pcSlot, Actor pc, int playerSlot, Actor player, ref uint customColor)
    {
        if (_receiver == null)
        {
            return PlayerPriority.Irrelevant;
        }
        if ((pc == _receiver && player == _holder) || (pc == _holder && player == _receiver))
        {
            return PlayerPriority.Interesting;
        }
        return PlayerPriority.Irrelevant;
    }

    private void ChooseReceiver()
    {
        _receiver = null;
        if (_holder == null)
        {
            return;
        }
        Actor? best = null;
        foreach (var p in Raid.WithoutSlot(false, true, true))
        {
            if (best == null || Compare(p, best) < 0)
            {
                best = p;
            }
        }
        // if the holder is still the best choice (can't happen right after a hit, but be safe), nobody has to move
        if (best != null && best != _holder)
        {
            _receiver = best;
        }
    }

    private int Compare(Actor a, Actor b)
    {
        var ra = RemainingDebuff(a);
        var rb = RemainingDebuff(b);
        return Math.Abs(ra - rb) < TieMargin ? a.InstanceID.CompareTo(b.InstanceID) : ra.CompareTo(rb);
    }

    private double RemainingDebuff(Actor actor)
        => actor.FindStatus((uint)SID.DarkResistanceDown) is ActorStatus s ? Math.Max(0d, (s.ExpireAt - WorldState.CurrentTime).TotalSeconds) : 0d;
}

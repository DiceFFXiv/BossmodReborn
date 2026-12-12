namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad011PariofPlenty;

// Fell Spark (during the four half-room cleaves): boss tethers a player, every hit on the tethered player applies Dark Resistance Down,
// a second hit while the debuff is active is lethal; debuff duration depends on party size, so the same player may take the tether again later
// all players rank the party by (remaining debuff time, instance ID), players without the debuff count as 0s; the top ranked player should hold the tether
// the receiver is chosen once, when the current holder receives the debuff, and kept until the tether moves (re-chosen if the receiver dies)
// interception only works reliably with lag if both players stand still: the holder keeps 2.9m from the boss hitbox (backing off along the tether if closer,
// e.g. right after taking it near the boss center) and stays in place once a receiver is chosen until the tether is taken,
// the receiver walks onto the tether line 1m from the boss center ignoring AOEs and stays there until the tether moves to them
// (2.9m stays inside max melee range so attacking doesn't pull the holder back and forth; 1m from the center keeps the receiver away from other tether lines later)
sealed class FellSpark(BossModule module) : BossComponent(module)
{
    private const double TieMargin = 0.5d; // remaining times differ slightly between clients, treat small differences as a tie
    private const float InterceptTolerance = 0.5f;
    private const float HolderClearance = 1.5f; // don't try to intercept right on top of the holder
    private const float ReceiverDistance = 1f; // receiver stands this far from the boss center
    private const float HolderGap = 2.9f; // holder keeps this distance between the boss hitbox and itself (just inside max melee range)
    private const float HolderGapTolerance = 0.3f;

    private Actor? _holder;
    private Actor? _source;
    private Actor? _receiver;

    public override void Update()
    {
        if (_holder == null || _holder.IsDead)
        {
            _receiver = null;
        }
        else if (_receiver != null && _receiver.IsDead)
        {
            ChooseReceiver();
        }
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID != (uint)TetherID.FellSpark || WorldState.Actors.Find(tether.Target) is not Actor target)
        {
            return;
        }
        var (player, enemy) = Raid.FindSlot(source.InstanceID) >= 0 ? (source, target) : (target, source);
        _holder = player;
        _source = enemy;
        _receiver = null; // tether moved, a new receiver is chosen when the new holder gets hit
    }

    public override void OnUntethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID == (uint)TetherID.FellSpark && (source == _holder || tether.Target == _holder?.InstanceID))
        {
            _holder = null;
            _source = null;
            _receiver = null;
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

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!AutoMode.Enabled || _holder == null || _source == null)
        {
            return;
        }
        if (actor == _holder)
        {
            // keep 2.9m between the boss hitbox and us while holding, so the receiver has room on the tether (a player who just took the tether stands near the boss center)
            var toHolder = actor.Position - _source.Position;
            var dist = toHolder.Length();
            var gap = dist - _source.HitboxRadius;
            if (dist > 0.1f && gap < HolderGap - HolderGapTolerance)
            {
                // back off along the tether (direction unchanged), even through AOEs
                var target = _source.Position + (_source.HitboxRadius + HolderGap) * (toHolder / dist);
                hints.ForcedMovement = (target - actor.Position).ToVec3();
            }
            else if (_receiver != null)
            {
                // stay in place even if standing in an AOE, otherwise the receiver can't take the tether
                hints.ForcedMovement = new(0f);
            }
            else
            {
                // no receiver yet: move freely, but don't come closer to the boss again
                hints.AddForbiddenZone(new SDCircle(_source.Position, _source.HitboxRadius + HolderGap - HolderGapTolerance));
            }
        }
        else if (actor == _receiver)
        {
            // walk onto the tether line even through AOEs, then stay in place until the tether moves to us
            var offset = InterceptPoint(actor) - actor.Position;
            hints.ForcedMovement = offset.LengthSq() > InterceptTolerance * InterceptTolerance ? offset.ToVec3() : new(0f);
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_holder == null || _source == null)
        {
            return;
        }
        Arena.AddLine(_source.Position, _holder.Position, _receiver != null ? Colors.Danger : Colors.Safe);
        if (pc == _receiver)
        {
            Arena.ZoneCircleOutline(InterceptPoint(pc), 1f, Colors.Safe);
        }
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

    // point on the tether 1m from the boss center, kept a bit away from the holder
    private WPos InterceptPoint(Actor receiver)
    {
        var from = _source!.Position;
        var to = _holder!.Position;
        var dir = to - from;
        var length = dir.Length();
        if (length < 0.01f)
        {
            return from;
        }
        dir /= length;
        // stand on the tether 1m from the boss center (not next to the holder); if the holder is too close for that, take the middle
        var t = Math.Min(ReceiverDistance, Math.Max(length - HolderClearance, length * 0.5f));
        return from + t * dir;
    }
}

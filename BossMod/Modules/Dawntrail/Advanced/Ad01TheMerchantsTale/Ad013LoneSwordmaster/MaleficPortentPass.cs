namespace BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster;

// Malefic Portent: a single tether (player -> boss) marks which side of the holder will be hit; if that side is one of the holder's weak points,
// someone whose weak points don't include that side has to take the tether
// receiver = alive party member with the smallest instance ID among those safe for the tether side (same result on every client), locked until resolution
// when automated: the holder backs off radially (tether direction unchanged) until there is 2.9m between it and the boss hitbox, then stays still;
// the receiver steps onto the middle between boss and holder (a spot 0.5m from the boss center did not take the tether in a replay), and once the tether
// moved to it, stays still until the hit
// (holder gap 2.9m stays inside max melee range so attacking doesn't pull the holder back and forth)
// nothing is drawn or restricted during manual play (existing MaleficPortent hints still apply)
// NOTE: only a single tether is supported (2-player use); two simultaneous tethers (4 players) are not handled
sealed class MaleficPortentPass(BossModule module) : BossComponent(module)
{
    private const float Gap = 2.9f; // distance between boss hitbox and holder (just inside max melee range)
    private const float GapTolerance = 0.3f;
    private const float InterceptTolerance = 0.2f; // own stopping precision; a larger value could leave the receiver beside the line

    private readonly DebuffTracker _debuffs = module.FindComponent<DebuffTracker>()!;
    private uint _tetherID;
    private Actor? _holder;
    private Actor? _receiver;
    private bool _taken; // receiver holds the tether now

    private static bool IsMaleficTether(uint id) => id is (uint)TetherID.MaleficN or (uint)TetherID.MaleficE or (uint)TetherID.MaleficW or (uint)TetherID.MaleficS;

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (!IsMaleficTether(tether.ID) || Raid.FindSlot(source.InstanceID) < 0)
        {
            return;
        }
        _tetherID = tether.ID;
        _holder = source;
        if (_receiver != null && source == _receiver)
        {
            _taken = true;
        }
        else if (_receiver != null && IsSafe(source))
        {
            // someone else safe took it: nothing left to do
            _receiver = null;
        }
        else if (_receiver == null && !_taken)
        {
            ChooseReceiver();
        }
    }

    public override void OnUntethered(Actor source, in ActorTetherInfo tether)
    {
        if (IsMaleficTether(tether.ID) && source == _holder)
        {
            _holder = null;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.MaleficPortent)
        {
            _tetherID = default;
            _holder = null;
            _receiver = null;
            _taken = false;
        }
    }

    public override void Update()
    {
        if (_receiver != null && !_taken && _receiver.IsDead && _holder != null)
        {
            _receiver = null;
            ChooseReceiver();
        }
    }

    private void ChooseReceiver()
    {
        if (_holder == null || IsSafe(_holder))
        {
            return;
        }
        Actor? best = null;
        var party = Raid.WithoutSlot(false, true, true);
        var len = party.Length;
        for (var i = 0; i < len; ++i)
        {
            var p = party[i];
            if (p != _holder && IsSafe(p) && (best == null || p.InstanceID < best.InstanceID))
            {
                best = p;
            }
        }
        _receiver = best;
    }

    private bool IsSafe(Actor actor)
    {
        var slot = Raid.FindSlot(actor.InstanceID);
        if ((uint)slot >= (uint)_debuffs.Malefic.Length)
        {
            return true;
        }
        var malefic = _debuffs.Malefic[slot];
        var unsafeIDs = _tetherID switch
        {
            (uint)TetherID.MaleficN => _debuffs.GetDebuffsInDirections(DebuffTracker.Direction.North),
            (uint)TetherID.MaleficE => _debuffs.GetDebuffsInDirections(DebuffTracker.Direction.East),
            (uint)TetherID.MaleficW => _debuffs.GetDebuffsInDirections(DebuffTracker.Direction.West),
            (uint)TetherID.MaleficS => _debuffs.GetDebuffsInDirections(DebuffTracker.Direction.South),
            _ => []
        };
        return Array.IndexOf(unsafeIDs, malefic) < 0;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Ad01TheMerchantsTale.AutoMode.Enabled || _receiver == null)
        {
            return;
        }
        if (_taken)
        {
            if (actor == _receiver)
            {
                // tether is ours now: stay in place until the hit
                hints.ForcedMovement = new(0f);
            }
            return;
        }
        if (_holder == null)
        {
            return;
        }

        var boss = Module.PrimaryActor;
        var toHolder = _holder.Position - boss.Position;
        var dist = toHolder.Length();
        if (dist < 0.1f)
        {
            return;
        }
        var dir = toHolder / dist;
        var gap = dist - boss.HitboxRadius;

        if (actor == _holder)
        {
            // back off along the tether until there is enough room for the receiver, then stay still
            if (gap < Gap - GapTolerance)
            {
                var target = boss.Position + (boss.HitboxRadius + Gap) * dir;
                if (Arena.InBounds(target)) // forced movement ignores the arena bounds
                {
                    hints.ForcedMovement = (target - actor.Position).ToVec3();
                }
            }
            else
            {
                hints.ForcedMovement = new(0f);
            }
        }
        else if (actor == _receiver)
        {
            // step onto the middle of the tether between boss and holder
            var intercept = boss.Position + 0.5f * dist * dir;
            if (!Arena.InBounds(intercept))
            {
                return; // forced movement ignores the arena bounds
            }
            var offset = intercept - actor.Position;
            hints.ForcedMovement = offset.LengthSq() > InterceptTolerance * InterceptTolerance ? offset.ToVec3() : new(0f);
        }
    }
}

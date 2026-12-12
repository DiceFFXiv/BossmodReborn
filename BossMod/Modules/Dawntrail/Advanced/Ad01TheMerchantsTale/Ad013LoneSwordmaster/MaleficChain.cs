namespace BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster;

// Malefic Quartering (2 weak points: north+south or east+west) -> Malefic Alignment -> Lash of Light + edge sources -> chains -> Malefic Portent
// identified by Malefic Alignment cast right after Malefic Quartering while someone has a north+south or east+west weak point pair
// when automated (same assignment on every client, computed only from shared data):
// - Alignment: north+south pair -> east (west for the second player with the same pair, by instance ID),
//   east+west pair -> north (south for the second player); stand 3m from the center in that direction
// - Lash of Light cones: normal AI avoidance
// - chain marker: everyone gathers in the center; when a chain attaches: everyone moves along its Alignment direction towards the far end of its safe area
//   (farthest safe point on that line, using the danger areas of the edge sources as shown for this player), stopping once inside the safe area
//   and the chain is really gone (tether removed without being replaced in the same frame, or no chain at all); if that point is reached first, stay there
// - ends when Malefic Portent starts (tether pass is handled by MaleficPortentPass); nothing is drawn or restricted during manual play
sealed class MaleficChainSequence(BossModule module) : BossComponent(module)
{
    private const float AlignmentOffset = 3f;
    private const float RayStep = 0.5f;
    private const float EdgeMargin = 1.5f;

    private enum Stage { None, Alignment, Lash, Gather, Break }

    private readonly DebuffTracker _debuffs = module.FindComponent<DebuffTracker>()!;
    private uint _lastBossCast;
    private Stage _stage;
    private bool _directionsLocked;
    private readonly Dictionary<ulong, WDir> _directions = []; // instance ID -> Alignment direction
    private readonly Dictionary<ulong, Actor> _partners = [];
    private readonly HashSet<ulong> _broken = [];
    private readonly List<(ulong a, ulong b, DateTime time)> _pendingBreaks = [];
    private readonly Dictionary<ulong, WPos> _stopped = [];

    public bool Active => _stage != Stage.None;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        var id = spell.Action.ID;
        if (caster != Module.PrimaryActor)
        {
            return;
        }
        if (id == (uint)AID._Weaponskill_MaleficAlignment && _lastBossCast == (uint)AID._Weaponskill_MaleficQuartering && AnyWeakPair())
        {
            _stage = Stage.Alignment;
            _directionsLocked = false;
            _directions.Clear();
            _partners.Clear();
            _broken.Clear();
            _pendingBreaks.Clear();
            _stopped.Clear();
            AssignDirections();
        }
        else if (id == (uint)AID.MaleficPortentCast && _stage != Stage.None)
        {
            _stage = Stage.None;
        }
        _lastBossCast = id;
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.MaleficAlignment && _stage == Stage.Alignment)
        {
            _directionsLocked = true; // weak points change with the hit, keep the assignment from before it
            _stage = Stage.Lash;
        }
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        if (iconID == (uint)IconID.Chains && _stage == Stage.Lash)
        {
            _stage = Stage.Gather;
        }
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        // a tether ID change between the chained players fires untether + tether in the same frame: the chain still exists
        if (_stage == Stage.Break && _partners.TryGetValue(source.InstanceID, out var p) && p.InstanceID == tether.Target)
        {
            var sid = source.InstanceID;
            var tid = tether.Target; // 'in' parameters can't be captured by the lambda
            _pendingBreaks.RemoveAll(b => b.a == sid && b.b == tid || b.a == tid && b.b == sid);
            return;
        }
        if (tether.ID != (uint)TetherID.Chains || _stage is not (Stage.Lash or Stage.Gather or Stage.Break))
        {
            return;
        }
        _stage = Stage.Break;
        if (WorldState.Actors.Find(tether.Target) is Actor target)
        {
            _partners[source.InstanceID] = target;
            _partners[target.InstanceID] = source;
            _broken.Remove(source.InstanceID);
            _broken.Remove(target.InstanceID);
        }
    }

    public override void OnUntethered(Actor source, in ActorTetherInfo tether)
    {
        // any tether between chained partners going away counts as a break, unless a new one appears in the same frame (ID change)
        if (_stage == Stage.Break && _partners.TryGetValue(source.InstanceID, out var p) && p.InstanceID == tether.Target)
        {
            _pendingBreaks.Add((source.InstanceID, tether.Target, WorldState.CurrentTime));
        }
    }

    private bool AnyWeakPair()
    {
        var len = _debuffs.Malefic.Length;
        for (var i = 0; i < len; ++i)
        {
            if (_debuffs.Malefic[i] is (uint)SID.MaleficNS or (uint)SID.MaleficEW)
            {
                return true;
            }
        }
        return false;
    }

    private void AssignDirections()
    {
        if (_directionsLocked)
        {
            return;
        }
        _directions.Clear();
        var party = Raid.WithSlot(false, true, true);
        Array.Sort(party, static (a, b) => a.Item2.InstanceID.CompareTo(b.Item2.InstanceID));
        var seenNS = false;
        var seenEW = false;
        var len = party.Length;
        for (var i = 0; i < len; ++i)
        {
            var (slot, player) = party[i];
            var malefic = (uint)slot < (uint)_debuffs.Malefic.Length ? _debuffs.Malefic[slot] : 0u;
            if (malefic == (uint)SID.MaleficNS)
            {
                _directions[player.InstanceID] = seenNS ? new(-1f, 0f) : new(1f, 0f); // first: east, second: west
                seenNS = true;
            }
            else if (malefic == (uint)SID.MaleficEW)
            {
                _directions[player.InstanceID] = seenEW ? new(0f, 1f) : new(0f, -1f); // first: north, second: south (north = -Z)
                seenEW = true;
            }
        }
    }

    public override void Update()
    {
        if (_stage == Stage.Alignment)
        {
            AssignDirections(); // weak points may arrive slightly after the cast start
        }
        // untethers not followed by a new tether in the same frame are real breaks
        var now = WorldState.CurrentTime;
        for (var i = _pendingBreaks.Count - 1; i >= 0; --i)
        {
            var (a, b, time) = _pendingBreaks[i];
            if (now > time)
            {
                _broken.Add(a);
                _broken.Add(b);
                _pendingBreaks.RemoveAt(i);
            }
        }
    }

    private bool InDanger(int slot, Actor actor, WPos pos)
    {
        Components.GenericAOEs?[] comps = [Module.FindComponent<WillOfTheUnderworld>(), Module.FindComponent<WillOfTheUnderworld1>()];
        foreach (var comp in comps)
        {
            if (comp == null)
            {
                continue;
            }
            var aoes = comp.ActiveAOEs(slot, actor);
            var len = aoes.Length;
            for (var i = 0; i < len; ++i)
            {
                if (aoes[i].Check(pos))
                {
                    return true;
                }
            }
        }
        return false;
    }

    // farthest safe point along the ray from the center (arena edge if nothing is known to be safe)
    private WPos BreakTarget(int slot, Actor actor, WDir dir)
    {
        var center = Arena.Center;
        var maxT = Arena.Bounds.Radius - EdgeMargin;
        for (var t = maxT; t >= AlignmentOffset; t -= RayStep)
        {
            if (!InDanger(slot, actor, center + t * dir))
            {
                return center + t * dir;
            }
        }
        return center + maxT * dir;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Ad01TheMerchantsTale.AutoMode.Enabled || !_directions.TryGetValue(actor.InstanceID, out var dir))
        {
            return;
        }
        var center = Arena.Center;
        WPos? goal = null;
        switch (_stage)
        {
            case Stage.Alignment:
                goal = center + AlignmentOffset * dir;
                break;
            case Stage.Gather:
                goal = center;
                break;
            case Stage.Break:
                var id = actor.InstanceID;
                if (_stopped.TryGetValue(id, out var stop))
                {
                    goal = stop;
                    break;
                }
                var chainGone = !_partners.ContainsKey(id) || _broken.Contains(id);
                if (chainGone && !InDanger(slot, actor, actor.Position))
                {
                    _stopped[id] = actor.Position;
                    goal = actor.Position;
                    break;
                }
                goal = BreakTarget(slot, actor, dir);
                break;
        }
        if (goal is WPos g)
        {
            hints.GoalZones.Add(AIHints.GoalProximity(g, 60f, 100f));
        }
    }
}

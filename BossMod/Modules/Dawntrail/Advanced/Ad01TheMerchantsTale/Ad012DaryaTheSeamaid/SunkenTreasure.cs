namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid;

// Sunken Treasure: 2 orbs (18m circles) and 4 donuts (4-20m) at the corners; the first set to explode (orbs/donuts switching to EObjAnim 0x00100020 in the
// same frame) leaves exactly two donut holes outside every exploding orb; those are the safe spots for the first explosion
// when automated, the safe holes are ordered clockwise starting north-east (NE, SE, SW, NW) and alive party members sorted by instance ID take the 1st and 2nd
// (others are not assigned); everyone runs to its hole as soon as the first set is known, until the first set explodes (Sphere Shatter); after that normal AI
// nothing is drawn or restricted during manual play
sealed class SunkenTreasureAssign(BossModule module) : BossComponent(module)
{
    private const uint FirstStage = 0x00100020;
    private const float OrbRadius = 18f;
    private const int SafeSpots = 2;

    private readonly List<Actor> _firstSet = [];
    private DateTime _firstSetTime;
    private bool _planned;
    private bool _active;
    private readonly Dictionary<ulong, WPos> _assignments = []; // instance ID -> donut hole center

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (state != FirstStage || actor.OID is not ((uint)OID.SunkenTreasureOrb or (uint)OID.SunkenTreasureDonut))
        {
            return;
        }
        var now = WorldState.CurrentTime;
        if (!_active)
        {
            // first object of a new mechanic instance
            _firstSet.Clear();
            _assignments.Clear();
            _firstSetTime = now;
            _planned = false;
            _active = true;
        }
        if (now == _firstSetTime)
        {
            _firstSet.Add(actor); // only objects switching in the same frame belong to the first set
        }
    }

    public override void Update()
    {
        if (!_active || _planned || _firstSet.Count == 0 || WorldState.CurrentTime <= _firstSetTime)
        {
            return;
        }
        _planned = true;
        // safe holes: donuts of the first set not covered by any orb of the first set
        var center = Arena.Center;
        var safe = new List<WPos>();
        foreach (var d in _firstSet)
        {
            if (d.OID != (uint)OID.SunkenTreasureDonut)
            {
                continue;
            }
            var covered = false;
            foreach (var o in _firstSet)
            {
                if (o.OID == (uint)OID.SunkenTreasureOrb && (d.Position - o.Position).LengthSq() < OrbRadius * OrbRadius)
                {
                    covered = true;
                }
            }
            if (!covered)
            {
                safe.Add(d.Position);
            }
        }
        // clockwise from north-east: NE, SE, SW, NW (north = -Z)
        static int Quadrant(WDir d) => d.X >= 0f ? (d.Z <= 0f ? 0 : 1) : (d.Z >= 0f ? 2 : 3);
        safe.Sort((a, b) => Quadrant(a - center).CompareTo(Quadrant(b - center)));
        var party = Raid.WithoutSlot(false, true, true);
        Array.Sort(party, static (a, b) => a.InstanceID.CompareTo(b.InstanceID));
        var len = Math.Min(Math.Min(party.Length, safe.Count), SafeSpots);
        for (var i = 0; i < len; ++i)
        {
            _assignments[party[i].InstanceID] = safe[i];
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (_active && spell.Action.ID is (uint)AID.SphereShatter or (uint)AID.SphereShatterDonut)
        {
            // first set exploded: done, normal AI handles the rest
            _active = false;
            _planned = false;
            _firstSet.Clear();
            _assignments.Clear();
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (AutoMode.Enabled && _active && _assignments.TryGetValue(actor.InstanceID, out var spot))
        {
            AutoMode.HoldAt(hints, actor, spot);
        }
    }
}

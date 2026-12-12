namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid;

// Swimming in the Air: the boss places Hydrofall orbs one after another, first in the arena center, then on the 3x3 grid cell centers starting at
// north (12 o'clock) and going clockwise around the outer ring; exactly two outer cells are skipped and become the safe spots, one player each
// a cell counts as safe as soon as the boss places an orb on a later cell of the ring (or, after the 6th outer orb, all cells not visited yet)
// when automated, alive party members sorted by instance ID take the 1st and 2nd safe cell (others are not assigned) and run to the cell center
// as soon as it is known, straight through the placed orbs (they all explode together at the end, so crossing them early is safe);
// the shared order of orb spawns makes every client agree; ends when the orbs explode (Hydrofall), or when the boss starts its next cast after both cells are known
sealed class SwimmingInTheAir(BossModule module) : BossComponent(module)
{
    private const float CellSize = 40f / 3f;
    private const int OuterOrbs = 6; // 8 outer cells, 2 skipped
    private const int SafeCells = 2;
    private const float ArrivalTolerance = 0.5f;

    // outer ring, clockwise from north (north = -Z)
    private static readonly (int x, int z)[] Ring = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    private bool _active;
    private int _lastRingIndex;
    private int _outerOrbs;
    private readonly List<int> _safe = []; // ring indices in the order they were found
    private readonly Dictionary<ulong, int> _assignments = []; // instance ID -> safe cell order (0 or 1)

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (caster != Module.PrimaryActor)
        {
            return;
        }
        if (spell.Action.ID == (uint)AID._Ability_SwimmingInTheAir)
        {
            _active = true;
            _lastRingIndex = -1;
            _outerOrbs = 0;
            _safe.Clear();
            _assignments.Clear();
            var party = Raid.WithoutSlot(false, true, true);
            Array.Sort(party, static (a, b) => a.InstanceID.CompareTo(b.InstanceID));
            var len = Math.Min(party.Length, SafeCells);
            for (var i = 0; i < len; ++i)
            {
                _assignments[party[i].InstanceID] = i;
            }
        }
        else if (_active && _safe.Count >= SafeCells)
        {
            _active = false; // next mechanic
        }
    }

    public override void OnActorCreated(Actor actor)
    {
        if (!_active || actor.OID != (uint)OID.HydrofallOrb)
        {
            return;
        }
        var offset = actor.Position - Arena.Center;
        var cx = Math.Clamp((int)MathF.Round(offset.X / CellSize), -1, 1);
        var cz = Math.Clamp((int)MathF.Round(offset.Z / CellSize), -1, 1);
        var index = Array.IndexOf(Ring, (cx, cz));
        if (index < 0 || index <= _lastRingIndex)
        {
            return; // center orb, or an unexpected repeat
        }
        // every ring cell between the previous orb and this one was skipped
        for (var i = _lastRingIndex + 1; i < index; ++i)
        {
            AddSafe(i);
        }
        _lastRingIndex = index;
        if (++_outerOrbs >= OuterOrbs)
        {
            for (var i = index + 1; i < Ring.Length; ++i)
            {
                AddSafe(i); // nothing comes after the last orb
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.Hydrofall)
        {
            _active = false; // orbs exploded: mechanic over, don't pull anyone back to the old safe cell
        }
    }

    private void AddSafe(int index)
    {
        if (_safe.Count < SafeCells && !_safe.Contains(index))
        {
            _safe.Add(index);
        }
    }

    private WPos CellCenter(int ringIndex) => Arena.Center + CellSize * new WDir(Ring[ringIndex].x, Ring[ringIndex].z);

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (AutoMode.Enabled && _active && _assignments.TryGetValue(actor.InstanceID, out var order) && order < _safe.Count)
        {
            var spot = CellCenter(_safe[order]);
            var offset = spot - actor.Position;
            if (offset.LengthSq() > ArrivalTolerance * ArrivalTolerance && Arena.InBounds(spot))
            {
                // run straight there, ignoring the orb circles (they only explode together later) and the AI's own positioning
                hints.ForcedMovement = offset.ToVec3();
                hints.ForbidDashes = true;
                hints.MaxCastTime = 0f;
                hints.ForceCancelCastMechanic = true;
            }
            else
            {
                AutoMode.HoldAt(hints, actor, spot);
            }
        }
    }
}

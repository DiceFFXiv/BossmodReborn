namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid;

// Alluring Order: every player gets a march debuff (forward/back/left/right), 3 rounds of Aqua Ball (5m circles on every player) resolve before the march,
// and after the march every player gets a 15m Hydrobullet spread, so the marches have to end in different corners
// when the character is driven automatically, players are assigned by instance ID (same on every client): NE, SE, SW, NW
// everyone gathers in the middle, then baits each Aqua Ball just outside the previous one towards the corner before its own (NW for NE, NE for SE, ...),
// walks into that corner tile and faces so that the march goes towards its own corner (same handling as gazes: forbidden directions)
// no safe spots are drawn and nothing is restricted during manual play
sealed class AlluringOrder(BossModule module) : Components.StatusDrivenForcedMarch(module, 3f, (uint)SID.ForwardMarch, (uint)SID.AboutFace, (uint)SID.LeftFace, (uint)SID.RightFace)
{
    private const float CornerOffset = 16f; // centers of the corner tiles of the 5x5 grid (8m tiles)
    private const float AquaBallStep = 5.5f; // aqua ball radius + small margin
    private const int AquaBallRounds = 3;
    private const float AllowedFacing = 20f; // degrees around the desired facing

    private static readonly WDir[] Corners = [new(CornerOffset, -CornerOffset), new(CornerOffset, CornerOffset), new(-CornerOffset, CornerOffset), new(-CornerOffset, -CornerOffset)]; // NE, SE, SW, NW

    private bool _active;
    private int _aquaBalls;
    private DateTime _lastAquaBall;
    private readonly Dictionary<ulong, int> _assignments = []; // instance ID -> corner index
    private readonly HashSet<ulong> _done = [];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        switch (spell.Action.ID)
        {
            case (uint)AID._Ability_AlluringOrder:
                _active = true;
                _aquaBalls = 0;
                _assignments.Clear();
                _done.Clear();
                var party = Raid.WithoutSlot(false, true, true);
                Array.Sort(party, static (a, b) => a.InstanceID.CompareTo(b.InstanceID));
                var len = Math.Min(party.Length, Corners.Length);
                for (var i = 0; i < len; ++i)
                {
                    _assignments[party[i].InstanceID] = i;
                }
                break;
            case (uint)AID.AquaBall:
                if (_active)
                {
                    var now = WorldState.CurrentTime;
                    if (now > _lastAquaBall.AddSeconds(1d))
                    {
                        ++_aquaBalls;
                    }
                    _lastAquaBall = now;
                }
                break;
        }
    }

    public override void OnStatusLose(Actor actor, ref ActorStatus status)
    {
        base.OnStatusLose(actor, ref status);
        if (status.ID == Statuses[4] && _active)
        {
            _done.Add(actor.InstanceID);
            if (_done.Count >= _assignments.Count)
            {
                _active = false;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!AutoMode.Enabled)
        {
            return;
        }

        var assigned = _active && !_done.Contains(actor.InstanceID) && _assignments.TryGetValue(actor.InstanceID, out var corner) ? corner : -1;
        var center = Arena.Center;
        var state = State.GetValueOrDefault(actor.InstanceID);
        var marching = state != null && state.ForcedEnd > WorldState.CurrentTime;

        if (assigned >= 0 && !marching)
        {
            // positioning before the march
            var staging = Corners[(assigned + Corners.Length - 1) % Corners.Length];
            var goal = _aquaBalls switch
            {
                0 => center,
                < AquaBallRounds => center + _aquaBalls * AquaBallStep * staging.Normalized(),
                _ => center + staging
            };
            hints.GoalZones.Add(AIHints.GoalProximity(goal, 60f, 100f));
        }

        if (state == null || state.PendingMoves.Count == 0 || marching)
        {
            return;
        }

        // march direction = facing + move.dir
        ref var move = ref state.PendingMoves.Ref(0);
        var toCorner = assigned >= 0 ? center + Corners[assigned] - actor.Position : default;
        if (assigned >= 0 && toCorner.LengthSq() > 1f)
        {
            // only allow facings that march us towards our own corner
            var facing = Angle.FromDirection(toCorner) - move.dir;
            hints.ForbiddenDirections.Add((facing + 180f.Degrees(), (180f - AllowedFacing).Degrees(), move.activation));
        }
        else
        {
            // forbid facings that would march us out of the arena
            Arena.Bounds.Shape.AddForbiddenDirections(actor.Position - center, -move.dir, hints, move.activation, Duration * MovementSpeed);
        }
    }
}

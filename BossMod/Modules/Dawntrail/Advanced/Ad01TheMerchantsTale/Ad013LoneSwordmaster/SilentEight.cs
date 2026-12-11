namespace BossMod.Dawntrail.Advanced.Ad01MerchantsTale.Ad013LoneSwordmaster;

// Silent Eight: every player gets an 8m circle (Resounding Silence) on itself, followed by 8-way crosses from the same spots, so the circles go to the corners
// when automated, alive party members are sorted by instance ID (same on every client) and assigned to NE, NW, SW, SE (fewer players leave the last corners empty);
// everyone sprints to its corner from the boss cast start until the circles resolve, then normal AI avoidance takes over
// nothing is drawn or restricted during manual play (existing SilentEight hints still apply)
sealed class SilentEightCorners(BossModule module) : BossComponent(module)
{
    private const float CornerOffset = 18f;
    private const float SprintDistance = 3f;

    // 1st..4th quadrant: NE, NW, SW, SE (north = -Z)
    private static readonly WDir[] Corners = [new(CornerOffset, -CornerOffset), new(-CornerOffset, -CornerOffset), new(-CornerOffset, CornerOffset), new(CornerOffset, CornerOffset)];

    private readonly Dictionary<ulong, int> _assignments = []; // instance ID -> corner index

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID._Weaponskill_SilentEight)
        {
            _assignments.Clear();
            var party = Raid.WithoutSlot(false, true, true);
            Array.Sort(party, static (a, b) => a.InstanceID.CompareTo(b.InstanceID));
            var len = Math.Min(party.Length, Corners.Length);
            for (var i = 0; i < len; ++i)
            {
                _assignments[party[i].InstanceID] = i;
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.ResoundingSilence)
        {
            _assignments.Clear(); // circles resolved: normal avoidance from now on
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Ad01TheMerchantsTale.AutoMode.Enabled || !_assignments.TryGetValue(actor.InstanceID, out var corner))
        {
            return;
        }
        var target = Arena.Center + Corners[corner];
        hints.GoalZones.Add(AIHints.GoalProximity(target, 60f, 100f));
        if ((target - actor.Position).LengthSq() > SprintDistance * SprintDistance)
        {
            hints.ActionsToExecute.Push(ActionDefinitions.IDSprint, actor, ActionQueue.Priority.High);
        }
    }
}

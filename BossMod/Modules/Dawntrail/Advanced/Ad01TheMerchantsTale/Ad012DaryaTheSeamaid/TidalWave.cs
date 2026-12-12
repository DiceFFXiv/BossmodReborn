namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale.Ad012DaryaTheSeamaid;

// based on the Another Merchant's Tale implementation (Criterion/C01AMT/C011DaryaTheSeaMaid/SeaShackles.cs): same distance, but in the advanced version
// the chain becomes dangerous ~3s after it appears and stays dangerous until it disappears (AMT: 28s, which made the AI ignore the chain distance
// in favour of earlier danger zones such as the Tidal Wave knockback)
// unlike there, the advanced version only has 'too close' and 'distance is correct' tethers
sealed class SeaShackles(BossModule module) : Components.StretchTetherDuo(module, minimumDistance: 16f, activationDelay: 3d, tetherIDBad: (uint)TetherID.TetherBad, tetherIDGood: (uint)TetherID.TetherGood)
{
    public Actor? Partner(Actor actor)
    {
        var count = CurrentBaits.Count;
        for (var i = 0; i < count; ++i)
        {
            var b = CurrentBaits[i];
            if (b.Target == actor)
            {
                return b.Source;
            }
        }
        return null;
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (!IsShackle(tether.ID) || WorldState.Actors.Find(tether.Target) is not Actor partner || Raid.FindSlot(source.InstanceID) < 0 || Raid.FindSlot(partner.InstanceID) < 0)
        {
            return;
        }
        // tether might be reported from one side only, so register both players of the pair
        AddPlayer(source, partner, tether.ID);
        AddPlayer(partner, source, tether.ID);
    }

    public override void OnUntethered(Actor source, in ActorTetherInfo tether)
    {
        if (!IsShackle(tether.ID))
        {
            return;
        }
        var partnerID = tether.Target;
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
        {
            var b = CurrentBaits[i];
            if ((b.Target == source && b.Source.InstanceID == partnerID) || (b.Source == source && b.Target.InstanceID == partnerID))
            {
                CurrentBaits.RemoveAt(i);
            }
        }
        for (var i = TetherOnActor.Count - 1; i >= 0; --i)
        {
            var t = TetherOnActor[i].Item1;
            if (t == source || t.InstanceID == partnerID)
            {
                TetherOnActor.RemoveAt(i);
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (CurrentBaits.Count <= 1)
        {
            return;
        }
        base.DrawArenaForeground(pcSlot, pc);
        if (Partner(pc) is Actor partner)
        {
            Arena.AddLine(pc.Position, partner.Position, TetherState(pc) == (uint)TetherID.TetherGood ? Colors.Safe : Colors.Danger);
        }
    }

    public override PlayerPriority CalcPriority(int pcSlot, Actor pc, int playerSlot, Actor player, ref uint customColor)
    {
        if (CurrentBaits.Count <= 1)
        {
            return PlayerPriority.Irrelevant;
        }
        if (player == pc)
        {
            return PlayerPriority.Normal;
        }
        return Partner(pc) == player ? PlayerPriority.Interesting : PlayerPriority.Irrelevant;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (CurrentBaits.Count <= 1 || Partner(actor) == null)
        {
            return;
        }
        switch (TetherState(actor))
        {
            case (uint)TetherID.TetherGood:
                hints.Add("Tether distance is correct", false);
                break;
            case (uint)TetherID.TetherBad:
                hints.Add("Move away from tether partner!");
                break;
        }
    }

    private void AddPlayer(Actor player, Actor partner, uint tetherID)
    {
        // keep activation of the first tether, state changes re-send the tether
        var activation = default(DateTime);
        var count = ActivationDelayOnActor.Count;
        for (var i = 0; i < count; ++i)
        {
            if (ActivationDelayOnActor[i].Item1 == player)
            {
                activation = ActivationDelayOnActor[i].Item2;
                break;
            }
        }
        if (activation == default)
        {
            activation = WorldState.FutureTime(ActivationDelay);
            ActivationDelayOnActor.Add((player, activation));
        }

        if (Partner(player) == null)
        {
            CurrentBaits.Add(new(partner, player, Shape ?? new AOEShapeCircle(default), activation));
        }
        for (var i = TetherOnActor.Count - 1; i >= 0; --i)
        {
            if (TetherOnActor[i].Item1 == player)
            {
                TetherOnActor.RemoveAt(i);
            }
        }
        TetherOnActor.Add((player, tetherID));
    }

    private uint TetherState(Actor actor)
    {
        var count = TetherOnActor.Count;
        for (var i = 0; i < count; ++i)
        {
            if (TetherOnActor[i].Item1 == actor)
            {
                return TetherOnActor[i].Item2;
            }
        }
        return default;
    }

    private static bool IsShackle(uint tetherID) => tetherID is (uint)TetherID.TetherBad or (uint)TetherID.TetherGood;
}
sealed class AquaSpear(BossModule module) : Components.GenericAOEs(module)
{
    private readonly List<AOEInstance> _aoes = [];
    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor) => CollectionsMarshal.AsSpan(_aoes);
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.AquaSpear)
        {
            _aoes.Add(new(new AOEShapeRect(4f, 4f, 4f), caster.Position, activation: Module.CastFinishAt(spell)));
        }
    }
    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.AquaSpearVoidzone)
        {
            _aoes.Clear();
        }
    }
}

sealed class TidalWave(BossModule module) : Components.SimpleKnockbacks(module, (uint)AID.TidalWave, 25f, kind: Kind.DirForward)
{
    // kb roughly 3 squares away
    // without kb immune safe spots are behind squares on edges
    public readonly List<WPos> Puddles = [];
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        base.OnCastStarted(caster, spell);
        if (spell.Action.ID == (uint)AID.AquaSpear)
        {
            Puddles.Add(caster.Position);
        }
    }

    public override void OnActorDestroyed(Actor actor)
    {
        if (actor.OID == (uint)OID.AquaSpearVoidzone)
        {
            Puddles.Clear();
        }
    }

    public override bool DestinationUnsafe(int slot, Actor actor, WPos pos)
    {
        if (base.DestinationUnsafe(slot, actor, pos))
            return true;

        var puddles = CollectionsMarshal.AsSpan(Puddles);
        var len = puddles.Length;
        for (var i = 0; i < len; ++i)
        {
            if (pos.InSquare(puddles[i], 4f))
                return true;
        }
        return false;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (Casters.Count == 0)
            return;

        // only ever 1 caster at a time
        // players with knockback immunity still have to stand where the knockback would be safe, since their tether partner gets knocked back
        var kb = Casters[0];

        // forbid positions that would get knocked out of the arena
        var push = kb.Direction.ToDirection();
        hints.AddForbiddenZone(new SDKnockbackInAABBRectFixedDirection(Arena.Center, push * kb.Distance, 20f, 20f), kb.Activation);

        // want to avoid getting knocked back into and knocked back over puddles
        // forbid the lane upwind of each puddle (opposite to the push direction)
        var puddles = CollectionsMarshal.AsSpan(Puddles);
        var len = puddles.Length;
        for (var i = 0; i < len; ++i)
        {
            hints.AddForbiddenZone(new SDRect(puddles[i], -push, 30f, 4f, 4f), kb.Activation);
        }
    }
}

// splits the area that is safe from the knockback into the two safe zones and sends each player of a tethered pair to a different one
// there is no syncing between players, so the assignment has to be deterministic for both partners running the same logic:
// project both players onto the axis between the zones, whoever is further towards zone 0 takes it; near-ties are broken by instance ID
sealed class TidalWaveSafeZones(BossModule module) : BossComponent(module)
{
    private const float GridStep = 1f;
    private const float Margin = 1f; // keep target spots a bit away from walls and puddle lanes
    private const float TieMargin = 2f; // positions may differ slightly between clients, treat small differences as a tie
    private const float LaneLength = 30f; // same as the forbidden lanes in TidalWave AI hints
    private const float PuddleHalfSize = 4f;
    private const float NormalSpeed = 6f; // movement speed without sprint
    private const float DetourFactor = 1.3f; // path is usually longer than a straight line due to partner tether and puddles
    private const double SprintTimeMargin = 1d; // seconds

    private readonly TidalWave _kb = module.FindComponent<TidalWave>()!;
    private readonly SeaShackles _shackles = module.FindComponent<SeaShackles>()!;
    private readonly WPos[] _targets = new WPos[2];
    private readonly Dictionary<ulong, int> _assignments = [];
    private bool _active;

    public override void Update()
    {
        if (_kb.Casters.Count == 0)
        {
            _active = false;
            _assignments.Clear();
            return;
        }
        if (_active)
        {
            return;
        }

        var kb = _kb.Casters[0];
        if (!ComputeZones(kb.Direction.ToDirection(), kb.Distance, out var axis, out var mid))
        {
            return;
        }
        _active = true;

        // decide once for every tethered pair, using the same snapshot of positions
        foreach (var actor in Raid.WithoutSlot(false, true, true))
        {
            if (_assignments.ContainsKey(actor.InstanceID) || _shackles.Partner(actor) is not Actor partner)
            {
                continue;
            }
            var projActor = axis.Dot(actor.Position - mid);
            var projPartner = axis.Dot(partner.Position - mid);
            var actorTakesFirst = Math.Abs(projActor - projPartner) < TieMargin ? actor.InstanceID < partner.InstanceID : projActor > projPartner;
            _assignments[actor.InstanceID] = actorTakesFirst ? 0 : 1;
            _assignments[partner.InstanceID] = actorTakesFirst ? 1 : 0;
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (AutoMode.Enabled && _active && _assignments.TryGetValue(actor.InstanceID, out var zone))
        {
            // forbidden zones (partner tether circle, puddle lanes, knockback out of bounds) still apply:
            // if the partner blocks the way, AI waits at the edge of the tether circle and continues once the partner moved away
            var target = _targets[zone];
            hints.GoalZones.Add(AIHints.GoalProximity(target, 60f, 100f));

            // sprint if we probably won't make it before the knockback at normal speed
            if (_kb.Casters.Count != 0)
            {
                var remaining = (_kb.Casters[0].Activation - WorldState.CurrentTime).TotalSeconds - SprintTimeMargin;
                var travel = (target - actor.Position).Length() / NormalSpeed * DetourFactor;
                if (travel > remaining)
                {
                    hints.ActionsToExecute.Push(ActionDefinitions.IDSprint, actor, ActionQueue.Priority.High);
                }
            }
        }
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (_active && _assignments.TryGetValue(pc.InstanceID, out var zone))
        {
            Arena.ZoneCircleOutline(_targets[zone], 1f, Colors.Safe);
        }
    }

    private bool ComputeZones(WDir pushDir, float distance, out WDir axis, out WPos mid)
    {
        axis = default;
        mid = default;
        var center = Arena.Center;
        var half = Arena.Bounds.Radius;
        var n = (int)(2f * half / GridStep);
        var push = pushDir * distance;
        var puddles = CollectionsMarshal.AsSpan(_kb.Puddles);

        var safe = new bool[n * n];
        for (var z = 0; z < n; ++z)
        {
            for (var x = 0; x < n; ++x)
            {
                safe[z * n + x] = IsSafeStart(CellCenter(x, z), push, -pushDir, puddles);
            }
        }

        // connected components of safe cells, keep the two largest
        var component = new int[n * n];
        Array.Fill(component, -1);
        var zones = new List<List<WPos>>();
        var queue = new Queue<int>();
        for (var i = 0; i < n * n; ++i)
        {
            if (!safe[i] || component[i] >= 0)
            {
                continue;
            }
            var cells = new List<WPos>();
            var id = zones.Count;
            component[i] = id;
            queue.Enqueue(i);
            while (queue.Count != 0)
            {
                var idx = queue.Dequeue();
                var cx = idx % n;
                var cz = idx / n;
                cells.Add(CellCenter(cx, cz));
                Visit(cx - 1, cz);
                Visit(cx + 1, cz);
                Visit(cx, cz - 1);
                Visit(cx, cz + 1);
            }
            zones.Add(cells);

            void Visit(int vx, int vz)
            {
                if (vx < 0 || vz < 0 || vx >= n || vz >= n)
                {
                    return;
                }
                var v = vz * n + vx;
                if (safe[v] && component[v] < 0)
                {
                    component[v] = id;
                    queue.Enqueue(v);
                }
            }
        }
        if (zones.Count < 2)
        {
            return false;
        }
        // zones are computed from server data (puddles, knockback direction) only, so every client gets the same order
        zones.Sort(static (a, b) => b.Count.CompareTo(a.Count));

        var c0 = Centroid(zones[0]);
        var c1 = Centroid(zones[1]);
        // target spots: points of each zone furthest from the other zone, so partners end up as far apart as possible
        _targets[0] = Furthest(zones[0], c1);
        _targets[1] = Furthest(zones[1], c0);
        axis = (c0 - c1).Normalized();
        mid = c0 + 0.5f * (c1 - c0);
        return true;

        WPos CellCenter(int x, int z) => center + new WDir(-half + (x + 0.5f) * GridStep, -half + (z + 0.5f) * GridStep);
    }

    private bool IsSafeStart(WPos p, WDir push, WDir upwind, ReadOnlySpan<WPos> puddles)
    {
        var limit = Arena.Bounds.Radius - Margin;
        if (!p.InSquare(Arena.Center, limit) || !(p + push).InSquare(Arena.Center, limit))
        {
            return false;
        }
        var len = puddles.Length;
        for (var i = 0; i < len; ++i)
        {
            var puddle = puddles[i];
            if (p.InSquare(puddle, PuddleHalfSize + Margin) || p.InRect(puddle, upwind, LaneLength, PuddleHalfSize + Margin, PuddleHalfSize + Margin))
            {
                return false;
            }
        }
        return true;
    }

    private static WPos Centroid(List<WPos> cells)
    {
        var sum = new WDir();
        var count = cells.Count;
        for (var i = 0; i < count; ++i)
        {
            sum += cells[i] - default(WPos);
        }
        return default(WPos) + sum / count;
    }

    private static WPos Furthest(List<WPos> cells, WPos from)
    {
        var best = cells[0];
        var bestDist = float.MinValue;
        var count = cells.Count;
        for (var i = 0; i < count; ++i)
        {
            var d = (cells[i] - from).LengthSq();
            if (d > bestDist)
            {
                bestDist = d;
                best = cells[i];
            }
        }
        return best;
    }
}

// after the Sea Shackles sequence (2nd Tidal Wave resolved and all chains gone), the player the boss is targeting brings the boss back to the arena center
// when automated only; ends when the boss starts its next cast
sealed class BossRecenter(BossModule module) : BossComponent(module)
{
    private bool _inSequence;
    private bool _active;
    private int _tidalWaves;
    private DateTime _lastTidalWave;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (caster != Module.PrimaryActor)
        {
            return;
        }
        _active = false; // any new boss cast ends the recentering
        if (spell.Action.ID == (uint)AID._Ability_SeaShackles)
        {
            _inSequence = true;
            _tidalWaves = 0;
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.TidalWave && _inSequence)
        {
            var now = WorldState.CurrentTime;
            if (now > _lastTidalWave.AddSeconds(1d))
            {
                ++_tidalWaves;
            }
            _lastTidalWave = now;
        }
    }

    public override void Update()
    {
        if (_inSequence && _tidalWaves >= 2 && (Module.FindComponent<SeaShackles>()?.CurrentBaits.Count ?? 0) == 0)
        {
            _inSequence = false;
            _active = true;
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (AutoMode.Enabled && _active && Module.PrimaryActor.TargetID == actor.InstanceID)
        {
            // stand in the center, the boss follows; danger zones still take priority
            hints.GoalZones.Add(AIHints.GoalProximity(Arena.Center, 60f, 100f));
            hints.GoalZones.Add(AIHints.GoalProximity(Arena.Center, 3f, 1000f));
        }
    }
}

// Aqua Spear: when the boss starts casting it, everyone walks towards the center tile of the 5x5 grid (8m tiles) so it is in time for the following
// chains + Tidal Wave; each player stops as soon as it is inside the center tile, and everyone stops as soon as a chain attaches
// when automated only; danger zones still take priority
sealed class AquaSpearGather(BossModule module) : BossComponent(module)
{
    private const float TileHalf = 4f; // center tile of the 5x5 grid of 8m tiles

    private bool _active;
    private readonly HashSet<ulong> _arrived = [];

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (caster == Module.PrimaryActor && spell.Action.ID == (uint)AID._Ability_AquaSpear)
        {
            _active = true;
            _arrived.Clear();
        }
    }

    public override void OnTethered(Actor source, in ActorTetherInfo tether)
    {
        if (tether.ID is (uint)TetherID.TetherBad or (uint)TetherID.TetherGood)
        {
            _active = false; // chains appeared: stop wherever we are
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!AutoMode.Enabled || !_active || _arrived.Contains(actor.InstanceID))
        {
            return;
        }
        var offset = actor.Position - Arena.Center;
        if (Math.Abs(offset.X) <= TileHalf && Math.Abs(offset.Z) <= TileHalf)
        {
            _arrived.Add(actor.InstanceID); // inside the center tile: stop walking
            return;
        }
        hints.GoalZones.Add(AIHints.GoalProximity(Arena.Center, 60f, 100f));
    }
}

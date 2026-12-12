namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale;

// movement/attack restrictions (goal zones, forced movement, forbidden directions, auto actions such as sprint) are only applied when the AI or the
// autorotation movement module drives the character, so that manual play is never affected; forbidden zones (danger areas) are still always provided
static class AutoMode
{
    public static bool Enabled => AI.AIManager.Instance?.Beh != null || Autorotation.MiscAI.NormalMovement.Instance != null;

    private const float SpotTolerance = 1f;

    // move to a drop spot and keep standing on it: the wide goal pulls from far away, the sharp one makes the exact spot outweigh
    // the AI's own goals (e.g. getting into melee range of the boss), and dashes/gap closers are forbidden so attacks can't move us off the spot;
    // no cast-time actions are started (navigation ignores goals while casting, so a cast would delay the move to the next spot),
    // and a cast already in progress is cancelled while we are still away from the spot
    // forbidden zones (danger areas) still take priority
    public static void HoldAt(AIHints hints, Actor actor, WPos spot)
    {
        hints.GoalZones.Add(AIHints.GoalProximity(spot, 60f, 100f));
        hints.GoalZones.Add(AIHints.GoalProximity(spot, 3f, 1000f));
        hints.ForbidDashes = true;
        hints.MaxCastTime = 0f;
        if (actor.CastInfo != null && (actor.Position - spot).LengthSq() > SpotTolerance * SpotTolerance)
        {
            hints.ForceCancelCastMechanic = true;
        }
    }
}

namespace BossMod.Dawntrail.Advanced.Ad01TheMerchantsTale;

// movement/attack restrictions (goal zones, forced movement, forbidden directions, auto actions such as sprint) are only applied when the AI or the
// autorotation movement module drives the character, so that manual play is never affected; forbidden zones (danger areas) are still always provided
static class AutoMode
{
    public static bool Enabled => AI.AIManager.Instance?.Beh != null || Autorotation.MiscAI.NormalMovement.Instance != null;
}

using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The source is a creature with power 2 and counts. Met: powers 0, 1 and 2. Not met: four creatures with the
/// powers 1 and 2 only.</summary>
internal sealed class DifferentPowersConditionGame : TriggerConditionGame
{
    private const string Member = "Fixture Coven";

    internal override string Id => "different-powers";

    internal override IReadOnlyList<string> Texts => ["you control three or more creatures with different powers"];

    internal override void Set(TestGame game, Player you, string text, bool met)
    {
        Remove(game, you, card => card.Name.StartsWith(Member, StringComparison.Ordinal));
        int[] powers = met ? [0, 1] : [2, 1, 1];
        for (var i = 0; i < powers.Length; i++) Put(game, you, Creature(powers[i], $"{Member} {i}"));
    }
}

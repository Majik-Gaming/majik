using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"create a tapped [creature token]" after a permanent becomes a target (CR 111.2, 111.4, 110.5b): "you" alone
/// gets it, and it enters tapped.</summary>
internal sealed class TappedTokenAfterTargetInstructionGame : TriggerInstructionGame
{
    internal override string Id => "tapped-token-after-target";

    internal override IReadOnlyList<string> Words => ["create a tapped 1/1 red Officer creature token"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at is SelfBecomesTargetEventGame
        ? null : "CR 603.2: these words are read after a permanent becomes a target.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = Permanents(game).ToHashSet();
        return times =>
        {
            var tokens = Permanents(game).Where(permanent => !before.Contains(permanent)).ToArray();
            Assert.Equal(times * TokenAndCounterMultiplier(you), tokens.Length);
            Assert.All(tokens, token =>
            {
                Assert.True(token.IsToken && token.IsTapped);
                Assert.Same(you, token.Controller);
                Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
                Assert.Contains(CardSubtype.Officer, token.Subtypes);
                Assert.Contains(ManaColor.Red, ((Creature)token).GetEffectiveColors());
            });
        };
    }

    private static IEnumerable<Permanent> Permanents(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>();
}

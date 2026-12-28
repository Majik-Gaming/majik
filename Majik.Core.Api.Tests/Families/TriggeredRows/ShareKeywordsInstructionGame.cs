using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ShareKeywordsInstructionGame : TriggerInstructionGame
{
    private const string Group = "creatures you control gain flying until end of turn if a creature you control has flying. The same is true for vigilance";
    private const string Self = "this creature gains flying until end of turn if you control a creature with flying. The same is true for vigilance";
    private const string It = "it gains flying until end of turn if you control a creature with flying. The same is true for vigilance";

    internal override string Id => "share-keywords";
    internal override IReadOnlyList<string> Words => [Group, Self, It];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        (words == Group && at is EachStepEventGame or EachPlayerStepEventGame
            || words == Self && (head == EachStepEventGame.Combat || at is EachPlayerStepEventGame)
            || words == It && at is SelfAttackEventGame) ? null : "Only the printed combinations of sharing and timing are proved.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var other = TriggerEventGame.Creature(game, you);
        var donor = TriggerEventGame.Creature(game, you);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(donor, "Flying"));
        Assert.False(source.HasEffectiveKeyword("Flying"));
        return _ =>
        {
            Assert.True(source.HasEffectiveKeyword("Flying"));
            Assert.Equal(words == Group, other.HasEffectiveKeyword("Flying"));
            Assert.False(source.HasEffectiveKeyword("Vigilance"));
        };
    }
}

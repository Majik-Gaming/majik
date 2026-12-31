using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LoseKeywordInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lose-keyword";
    internal override IReadOnlyList<string> Words => ["it loses flying until end of turn"];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        at is ObjectAttackEventGame ? [ObjectAttackEventGame.AtYou] : [];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var attacker = ObjectAttackEventGame.MatchingAttacker(game, you, ObjectAttackEventGame.AtYou);
        var other = TriggerEventGame.Creature(game, attacker.Controller!);
        foreach (var creature in new[] { attacker, other })
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(creature, "Flying"));
        Assert.True(attacker.HasEffectiveKeyword("Flying"));
        return times =>
        {
            Assert.Equal(times == 0, attacker.HasEffectiveKeyword("Flying"));
            Assert.True(other.HasEffectiveKeyword("Flying"));
        };
    }
}

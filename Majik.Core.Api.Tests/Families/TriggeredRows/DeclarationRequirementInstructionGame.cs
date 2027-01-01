using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class DeclarationRequirementInstructionGame : TriggerInstructionGame
{
    internal override string Id => DeclarationRequirementRow.Partition;

    internal override IReadOnlyList<string> Words => ["target creature attacks this turn if able"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (!words.StartsWith("target creature ", StringComparison.OrdinalIgnoreCase)) return;
        var target = DeclarationWitness.Place(game, Opponents(game, you)[^1]);
        for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var foe = Opponents(game, you)[^1];
        var candidates = foe.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(p => p.IsEffectivelyCreature()).ToArray();
        if (words.Contains(" blocks ", StringComparison.Ordinal))
            return times => Assert.Equal(source.IsPresentOnBattlefield ? times : 0,
                candidates.Sum(blocker => DeclarationWitness.Blocks(game, blocker, source)));
        if (words.EndsWith(" do so", StringComparison.Ordinal))
            return times =>
            {
                if (!source.IsPresentOnBattlefield) return;
                var present = foe.Zones.Battlefield.CardsView.OfType<Permanent>().Where(p => p.IsEffectivelyCreature());
                Assert.All(present, blocker => Assert.Equal(times, DeclarationWitness.Blocks(game, blocker, source)));
            };
        return times => Assert.Equal(times, candidates.Sum(attacker => DeclarationWitness.Attacks(game, attacker, you)));
    }

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words.EndsWith(" do so", StringComparison.Ordinal)) DeclarationWitness.Place(game, Opponents(game, you)[^1]);
        Arrange(game, you, source, head, words);
    }
}

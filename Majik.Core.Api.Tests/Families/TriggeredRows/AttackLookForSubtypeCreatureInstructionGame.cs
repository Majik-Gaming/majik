using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class AttackLookForSubtypeCreatureInstructionGame : TriggerInstructionGame
{
    internal const string Example = "look at the top five cards of your library. You may put a Klingon or Warrior "
        + "creature card from among them onto the battlefield. Put the rest on the bottom of your library in a random order";
    internal const string Witness = "Universal Automaton";

    internal override string Id => AttackLookForSubtypeCreatureRow.Name;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfAttackEventGame or ObjectAttackEventGame or AttachedAttackEventGame ? null : "CR 508.3a, 603.3a: this product proves the look on the source creature's own attack.";
    internal override IReadOnlyList<string> Words => [Example];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAndTakeEffectGame.Stock(game, you, [Witness]);
        for (var i = 0; i < 6; i++)
            game.Script(you).QueueLibraryPick(eligible =>
            {
                Assert.Equal(you.Zones.Library.CardsView.Take(5).Where(card => card.Name == Witness), eligible);
                return eligible.First();
            });
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = you.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        return times =>
        {
            Assert.Empty(reveals);
            var entered = you.Zones.Battlefield.CardsView.Where(card => card.Name == Witness).ToArray();
            Assert.Equal(times, entered.Length);
            Assert.All(entered, card => Assert.False(((Permanent)card).IsAttacking()));
            if (times != 1) return;
            var taken = Assert.Single(entered);
            Assert.Contains(taken, before.Take(5));
            var after = you.Zones.Library.CardsView;
            Assert.Equal(before.Skip(5), after.Take(before.Length - 5));
            Assert.Equal(before.Take(5).Where(card => card != taken).Select(card => card.InstanceId).Order(),
                after.Skip(before.Length - 5).Select(card => card.InstanceId).Order());
        };
    }
}

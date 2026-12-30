using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"return this creature to its owner's hand" (CR 400.3, 400.7): the card is in its owner's hand, whoever controlled
/// it, and every other permanent stays.</summary>
internal sealed class ReturnSelfInstructionGame : TriggerInstructionGame
{
    internal override string Id => "return-self";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words =>
        ["return this creature to its owner's hand", "you may return this creature to its owner's hand"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var bystander = TriggerEventGame.Creature(game, you);
        var stays = source.Zone;
        return times =>
        {
            // CR 400.7: a pending firing cannot return its departed source from exile.
            var returns = times > 0 && stays == ZoneType.Battlefield;
            Assert.Equal(returns ? ZoneType.Hand : stays, source.Zone);
            if (returns)
            {
                var hand = source.Owner!.Zones.Hand.GetCards();
                // CR 704.5d. A token that moved to hand ceases to exist there.
                if (source.IsToken) Assert.DoesNotContain(source, hand);
                else Assert.Contains(source, hand);
            }
            Assert.Equal(ZoneType.Battlefield, bystander.Zone);
        };
    }
}

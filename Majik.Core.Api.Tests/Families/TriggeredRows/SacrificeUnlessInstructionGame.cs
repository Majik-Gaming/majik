using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeUnlessInstructionGame : TriggerInstructionGame
{
    private const string Price = "sacrifice it unless you sacrifice a Forest";
    private const string Return = "sacrifice it unless you return an untapped Plains you control to its owner's hand";
    private const string AnotherCreature = "sacrifice it unless you return another creature you control to its owner's hand";

    internal override string Id => "sacrifice-unless";

    internal override IReadOnlyList<string> Words =>
        ["sacrifice it unless you pay {1}", "sacrifice this creature unless you pay {G}", Price, Return];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        (at is SelfEntryEventGame || head == "At the beginning of your upkeep" || words == Price && at is SelfAttackEventGame)
        && (at.ItNamesSource || !words.StartsWith("sacrifice it ", StringComparison.Ordinal))
            ? null : "CR 201.5, 503.1a, 508.3a, 603.6a: these prices are proved on entry, attack or upkeep.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == Price) game.Place(you, "Forest");
        else if (words == AnotherCreature) return;
        else if (words.Contains(" unless you return ", StringComparison.Ordinal))
        {
            foreach (var card in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Forest",
                         "Grizzly Bears", "Mind Stone", "Glorious Anthem" })
                game.Place(you, card);
        }
        else return;
        game.Script(you).QueueYesNo(false);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == AnotherCreature)
        {
            var price = game.Place(you, "Grizzly Bears");
            // The price can still be paid when the source has left with the trigger waiting (CR 113.7a).
            var stays = source.Zone;
            var offeredSource = false;
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueChoice(candidates =>
            {
                offeredSource |= candidates.Contains(source);
                return [.. candidates.Where(card => ReferenceEquals(card, price))];
            });
            return times =>
            {
                Assert.Equal(1, times);
                Assert.False(offeredSource, "CR 109.2: the source is excluded by 'another'");
                Assert.Equal(stays, source.Zone);
                Assert.Equal(ZoneType.Hand, price.Zone);
            };
        }

        var expected = source.Zone == ZoneType.Exile ? ZoneType.Exile : ZoneType.Graveyard;
        return times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(expected, source.Zone);
        };
    }
}

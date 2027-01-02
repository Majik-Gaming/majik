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

    internal override string Id => "sacrifice-unless";

    internal override IReadOnlyList<string> Words =>
        ["sacrifice it unless you pay {1}", "sacrifice this creature unless you pay {G}", Price, Return];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        (at is SelfEntryEventGame || head == "At the beginning of your upkeep" || words == Price && at is SelfAttackEventGame)
        && (at.ItNamesSource || !words.StartsWith("sacrifice it ", StringComparison.Ordinal))
            ? null : "CR 201.5, 503.1a, 508.3a, 603.6a: these prices are proved on entry, attack or upkeep.";

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words != Price && words != Return) return;
        game.Place(you, words == Return ? "Plains" : "Forest");
        game.Script(you).QueueYesNo(false);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(ZoneType.Graveyard, source.Zone);
            Assert.Contains(source, source.Owner!.Zones.Graveyard.CardsView);
        };
}

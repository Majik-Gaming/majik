using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SacrificeUnlessInstructionGame : TriggerInstructionGame
{
    internal override string Id => "sacrifice-unless";

    internal override IReadOnlyList<string> Words =>
        ["sacrifice it unless you pay {1}", "sacrifice this creature unless you pay {G}"];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        (at is SelfEntryEventGame || head == "At the beginning of your upkeep")
        && (at.ItNamesSource || !words.StartsWith("sacrifice it ", StringComparison.Ordinal))
            ? null : "CR 201.5, 503.1a, 603.6a: this offer is proved for the source's entry and upkeep.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        times =>
        {
            Assert.Equal(1, times);
            Assert.Equal(ZoneType.Graveyard, source.Zone);
            Assert.Contains(source, source.Owner!.Zones.Graveyard.CardsView);
        };
}

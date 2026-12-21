using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DragonstormEntryInAGameTests
{
    public static TheoryData<LineReading> SearchReadings() => TriggeredPartitionGame.Readings(Search);

    [Theory]
    [MemberData(nameof(SearchReadings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Search)]
    public Task EveryReadingSearchesForUpToTwoTappedBasics(LineReading reading) =>
        ProofRunner.For(new TriggeredLineProof()).Baseline(reading);

    private sealed class EntryBasicLandSearchGame : TriggeredPartitionGame
    {
        internal override string Id => Search;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Enchantment("Land search fixture", "");
            if (frame is not null) definition.WithAbility(frame);
            var source = (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice);
            return VerifySearch(game, game.Alice, 2, () => game.EnterAsync(game.Alice, source));
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            VerifySearch(game, table.You, 2, () => Task.FromResult(TriggeredLineProofTests.Entry(game, table, card)));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("up to two basic land cards", "a basic land card", StringComparison.Ordinal);
            yield return line.Replace("up to two", "two", StringComparison.Ordinal);
            yield return line.Replace("basic land cards", "land cards", StringComparison.Ordinal);
            yield return line.Replace("battlefield tapped", "battlefield", StringComparison.Ordinal);
            yield return line.Replace("^ then shuffle", "", StringComparison.Ordinal);
            yield return line.Replace("enters^ search", "enters^ you may search", StringComparison.Ordinal);
        }
    }
}

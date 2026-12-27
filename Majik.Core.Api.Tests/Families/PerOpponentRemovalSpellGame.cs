using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class PerOpponentRemovalSpellGame : BoardSpellGame
{
    internal override string Row => PerOpponentRemovalInAGameTests.Partition;
    internal override string Words => PerOpponentRemovalInAGameTests.Words[..^1].ToLowerInvariant();

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("up to one", "up to two", StringComparison.Ordinal),
        Words.Replace("that player controls", "that player owns", StringComparison.Ordinal),
        Words.Replace("for each opponent", "for each player", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var stone = game.Place(foe, "Mind Stone");
        var own = game.Place(casters[0], "Mind Stone");
        return new Board(() => $"{stone.Zone}/{own.Zone}", $"{ZoneType.Graveyard}/{ZoneType.Battlefield}")
        {
            Chosen = [stone],
        };
    }
}

[Trait("Category", "Guard")]
public sealed class PerOpponentRemovalRowProofTests
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Row = PerOpponentRemovalInAGameTests.Partition;

    [Fact, ProvesFamily("line." + Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(Family, $"{Row};{((BoardSpellGame)SpellRowGame.For(Row)).Words}"));

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task AnOpponentPartitionCannotActAsAnOrdinaryTargetYouControl()
    {
        var proof = new TargetPhraseProof();
        var original = proof.Cases.Single(target => target.Description == "target untapped creature you control");
        var mutant = proof.Mutations(original).Single(target => target.EachOpponent);

        Assert.True(await ProofRunner.For(proof).Kills(original, mutant));
    }

    [Fact]
    public void ThePrintedClauseRoundTripsAndEmitsThePartition()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Dismantling Wave")!;
        var words = PerOpponentRemovalInAGameTests.Words;
        var family = new InstructionSpellFamily();
        var line = family.Read(card, words)!;
        family.TryRender(line).Should().Be(words);
        var definition = family.DefineSpell(line)!;
        TargetSpecSource.TryWrite(definition.Targets[0]).Should().EndWith(".ForEachOpponent()");
        new TargetedRemovalSpellFamily().Read(card, words).Should().BeNull();
        card.IsImplemented.Should().BeFalse("the cycling trigger still needs its own implementation");
    }
}

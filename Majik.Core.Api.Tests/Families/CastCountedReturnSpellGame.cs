using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CastCountedReturnSpellGame : BoardSpellGame
{
    internal const string Partition = "cast-counted-return";
    internal const string Example = "return up to X target creatures to their owners' hands, where X is one plus the number of cards named Aether Burst in all graveyards as you cast this spell";

    internal override string Row => Partition;
    internal override string Words => Example;
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
    [
        Example.Replace(" as you cast this spell", "", StringComparison.Ordinal),
        Example.Replace("owners' hands", "owner's hand", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        const string head = " cards named ";
        const string tail = " in all graveyards as you cast this spell";
        var name = words[(words.IndexOf(head, StringComparison.Ordinal) + head.Length)
            ..words.LastIndexOf(tail, StringComparison.Ordinal)];
        game.Place(casters[0], DefinitionBuild.Build(CardDefinition.Instant(name, "").Build(), casters[0]), ZoneType.Graveyard);
        game.Place(foe, DefinitionBuild.Build(CardDefinition.Instant(name, "").Build(), foe), ZoneType.Graveyard);
        game.Place(foe, DefinitionBuild.Build(CardDefinition.Instant(name + " Witness", "").Build(), foe), ZoneType.Graveyard);
        var choices = new[] { Put(game, foe, "Hill Giant"), Put(game, casters[0], "Grizzly Bears"), Put(game, foe, "Ornithopter") };
        var stays = Put(game, foe, "Memnite");
        Put(game, casters[0], "Island");
        return new Board(() => $"{choices.Count(card => card.Owner!.Zones.Hand.GetCards().Contains(card))} {stays.Zone}",
            $"3 {ZoneType.Battlefield}") { Chosen = choices, Named = [.. choices, stays] };
    }
}

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class CastCountedReturnSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = CastCountedReturnSpellGame.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public Task Baseline()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Aether Burst")!;
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 1);
        var reading = Assert.IsType<LineReading>(new InstructionSpellFamily().Read(card, line));
        Assert.Equal(Partition, InstructionSpellFamily.PartitionOf(reading));
        return ProofRunner.For(new InstructionSpellProof()).Baseline(reading);
    }

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task AtFourSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task AnotherController() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task CopyKeepsTheTargets() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task TargetsAndCeilingAreKeptAfterGraveyardChanges() =>
        new CardsByNameInAGameTests().AetherBurstKeepsTheAnnouncedCeilingAndResolvesWithPartlyLegalTargets(4);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public Task WithGraveyardReplacement() => new InstructionSpellProof().Sweep(Partition, Variant.Plain,
        (name, scenario) => new CastCountedReturnSpellGame().Play(name, scenario, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Partition, variant,
        (name, scenario) => new CastCountedReturnSpellGame().PlayCard(name, scenario), output);
}

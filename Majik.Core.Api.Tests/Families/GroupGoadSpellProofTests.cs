using System.Collections.Immutable;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class GroupGoadSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = "group-goad";
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task TheGroupIsGoaded() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task TheCasterGoadsWithAnotherPlayersCard() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task TheGroupSpansBothOtherSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task EachCopyGoadsForItsController() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellCanBeCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task TheSpellStillGoadsWhenRestInPeaceExilesIt() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain,
            (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, form) => Game.PlayCard(name, form), output);

    // CR 102.2–3, 109.5: each opponent's creature is goaded; a teammate is not an opponent.
    // Play the second paragraph in isolation, since the cost of the whole card still has no reader.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FastForwardsSecondParagraphExcludesTeammates(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        var teams = seats == 4 ? ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2) : null;
        using var game = new TestGame(seatTeams: teams);
        var creatures = game.Players.Select(p => (Permanent)game.Place(p, "Grizzly Bears", ZoneType.Battlefield)).ToArray();
        var row = EmbeddedCardRepository.Shared.GetByName("Fast Forward")!;
        var line = PrintedLines.Of(row).Single(l => l.Number == 2);
        var family = new InstructionSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        Assert.Equal(Row, InstructionSpellFamily.PartitionOf(reading));
        Assert.Equal(line.RecordText, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading)));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.Empty(spell.Targets);

        var fixture = CardDefinition.Sorcery("Group goad paragraph", "{R}").Spell(static _ => { }, spell.Effect);
        var card = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();
        var firstOpponent = seats == 4 ? 2 : 1;
        Assert.All(creatures.Take(firstOpponent), p => Assert.Null(game.Game.GoaderIdsInTurnOrder(p)));
        Assert.All(creatures.Skip(firstOpponent), p => Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(p)));
        Assert.False(row.IsImplemented);

        if (seats == 4)
        {
            await ScenarioKit.Cast(game, game.Alice, "Disrupt Decorum", "2RR");
            await game.ResolveAsync();
            Assert.Null(game.Game.GoaderIdsInTurnOrder(creatures[0]));
            Assert.All(creatures.Skip(1), p => Assert.Equal([game.Alice.Id], game.Game.GoaderIdsInTurnOrder(p)));
        }
    }
}

using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class FixedSelfCreatureTokensInAGameTests
{
    [Theory]
    [InlineData("Goblin Instigator", false, 1, ManaColor.Red, CardSubtype.Goblin, false, 2)]
    [InlineData("Goblin Gang Leader", false, 2, ManaColor.Red, CardSubtype.Goblin, false, 4)]
    [InlineData("Doomed Traveler", true, 1, ManaColor.White, CardSubtype.Spirit, true, 4)]
    [InlineData("Mausoleum Guard", true, 2, ManaColor.White, CardSubtype.Spirit, true, 2)]
    public async Task TheOldFiringCreatesItsOwnCohortAfterTheSourceMoves(string name, bool dies, int count,
        ManaColor color, CardSubtype subtype, bool flying, int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var laterController = game.Players[^1];
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var source = (Permanent)game.Place(game.Alice, name, dies ? ZoneType.Battlefield : ZoneType.Hand);
        var stranger = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        Move(game, stranger, ZoneType.Battlefield, game.Bob);
        Move(game, stranger, ZoneType.Graveyard);
        game.Services.Triggers.PendingCount.Should().Be(0);

        Move(game, source, dies ? ZoneType.Graveyard : ZoneType.Battlefield, game.Alice);
        var firstIncarnation = source.Ref;
        game.Services.Triggers.PendingCount.Should().Be(1);
        if (!dies) Move(game, source, ZoneType.Exile);
        Move(game, source, ZoneType.Battlefield, laterController);
        source.Ref.Should().NotBe(firstIncarnation);
        if (dies) Move(game, source, ZoneType.Exile);
        game.Services.Triggers.PendingCount.Should().Be(dies ? 1 : 2);
        Tokens(game).Should().BeEmpty("each cohort waits for its own trigger to resolve");

        await game.ResolveAsync();

        var expected = new TriggeredCreatureToken(1, 1, color, subtype, flying);
        var tokens = Tokens(game);
        expected.Compare(game.Alice, tokens.Where(card => card.Controller == game.Alice), count * 2);
        expected.Compare(laterController, tokens.Where(card => card.Controller == laterController), dies ? 0 : count);
        tokens.Should().OnlyContain(card => card.Controller == game.Alice || card.Controller == laterController);
        game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void CompletePrintedExamplesAreAdmitted(int seats) =>
        CardPlayability.RefusedIn(["Goblin Instigator", "Goblin Gang Leader", "Doomed Traveler", "Mausoleum Guard"],
            EmbeddedCardRepository.Shared, seats).Should().BeEmpty();

    [Fact]
    public async Task TheCreatedMutantStillTriggersTheCardsSiblingAbility()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, "Mighty Mutanimals");
        game.Script(game.Alice).QueueTargets([source]);

        await game.ResolveAsync();

        new TriggeredCreatureToken(2, 2, ManaColor.Red, CardSubtype.Mutant, false).Compare(game.Alice, Tokens(game), 1);
        source.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }

    [Fact]
    public async Task TheProofRejectsEachChangedTokenCharacteristicAndCount()
    {
        var family = FamilyRegistry.Reader<TriggeredLineFamily>();
        var original = family.LinesOf("Doomed Traveler").Single().Reading;
        var runner = ProofRunner.For(new TriggeredLineProof());
        var mutations = runner.Mutations(original).Cast<LineReading>().ToArray();
        foreach (var effect in new[]
                 {
                     "create two 1/1 white Spirit creature tokens with flying.",
                     "create a 2/1 white Spirit creature token with flying.",
                     "create a 1/2 white Spirit creature token with flying.",
                     "create a 1/1 red Spirit creature token with flying.",
                     "create a 1/1 white Dragon creature token with flying.",
                     "create a 1/1 white Spirit creature token.",
                 })
        {
            var mutant = Assert.Single(mutations, reading => TriggeredLineProof.Line(reading) == "When ~ dies, " + effect);
            await runner.Baseline(mutant);
            (await runner.Kills(original, mutant)).Should().BeTrue(effect);
        }
    }

    private static Permanent[] Tokens(TestGame game) => game.Players.SelectMany(player => player.Zones.Battlefield.GetCards())
        .OfType<Permanent>().Where(card => card.IsToken).ToArray();

    private static void Move(TestGame game, ICard card, ZoneType to, Player? controller = null)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCard(card, card.Zone, to, controller);
    }
}

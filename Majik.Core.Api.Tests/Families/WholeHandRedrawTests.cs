using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays named cards and fixed whole-hand redraw scenarios.")]
public sealed class WholeHandRedrawTests
{
    private const string Enterprise = "U.S.S. Enterprise-C, Time-Tossed";
    private const string Wager = "Dangerous Wager";
    private const string SpellProof = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = WholeHandRedrawSpellGame.Partition;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePrintedEntryDiscardsAndDraws(bool fourSeats)
    {
        using var game = Seats(fourSeats);
        var source = BuildEnterprise(game);
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var next = game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(true);

        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, held.Zone);
        Assert.Equal(ZoneType.Hand, next.Zone);
    }

    [Theory]
    [InlineData(false, ZoneType.Graveyard)]
    [InlineData(true, ZoneType.Graveyard)]
    [InlineData(true, ZoneType.Exile)]
    [InlineData(true, ZoneType.Hand)]
    public async Task DepartureOnlyTriggersForGraveyardAndUsesItsLastController(bool fourSeats, ZoneType destination)
    {
        using var game = Seats(fourSeats);
        var source = game.Place(game.Alice, BuildEnterprise(game));
        source.ChangeController(game.Bob);
        var held = game.Place(game.Bob, "Mountain", ZoneType.Hand);
        var next = game.Place(game.Bob, "Forest", ZoneType.Library);
        game.Script(game.Bob).QueueYesNo(true);
        Assert.False(source.IsEffectivelyCreature());

        game.Leave(source, destination);
        await game.ResolveAsync();

        var died = destination == ZoneType.Graveyard;
        Assert.Equal(died ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
        Assert.Equal(died ? ZoneType.Hand : ZoneType.Library, next.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StationTurnsTheSameShipIntoAFlyingSixSixAtThree(bool fourSeats)
    {
        using var game = Seats(fourSeats);
        var source = game.Place(game.Alice, BuildEnterprise(game));
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var elf = game.Place(game.Alice, "Llanowar Elves");
        var station = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueueChoice(_ => [bear]);
        game.Script(game.Alice).QueueChoice(_ => [elf]);

        Assert.True(await game.ActivateAsync(game.Alice, station));
        await game.ResolveAsync();
        Assert.Equal(2, source.Counters.Count(CounterType.Charge));
        Assert.False(source.IsEffectivelyCreature());

        Assert.True(await game.ActivateAsync(game.Alice, station));
        await game.ResolveAsync();
        Assert.Equal(3, source.Counters.Count(CounterType.Charge));
        Assert.True(source.IsEffectivelyCreature());
        Assert.True(Combat.CombatAbilities.HasKeyword(source, "Flying"));
        Assert.Equal(6, source.GetEffectivePower());
        Assert.Equal(6, source.GetEffectiveToughness());
    }

    [Theory]
    [InlineData(false, 3, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 1)]
    [InlineData(true, 100, 100)]
    public async Task AcceptedDiscardsMakeOneBatchAndReplacementDestinationsStillCount(
        bool accept, int hand, int expected)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.Place(game.Bob, "Rest in Peace");
        var source = BuildEnterprise(game);
        for (var i = 0; i < hand; i++)
        {
            game.Place(game.Alice, "Mountain", ZoneType.Hand);
            game.Place(game.Alice, "Forest", ZoneType.Library);
        }
        var discarded = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => Assert.Equal(expected, discarded.Count));
        var accepted = 0;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => { accepted++; return accept; };

        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Assert.Equal(1, accepted);
        Assert.Equal(expected, discarded.Count);
        Assert.Equal(expected, drawn.Count);
        Assert.All(discarded, e =>
        {
            Assert.Equal(ZoneType.Exile, e.Card.Zone);
            Assert.Equal(expected, e.Together.Discards.Count);
            Assert.Same(discarded[0].Together, e.Together);
        });
        Assert.Equal(hand, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(0, true, 2)]
    [InlineData(2, false, 0)]
    [InlineData(3, true, 2)]
    public async Task OptionalFixedRedrawAsksOnceForTheWholeHand(int hand, bool accept, int expected)
    {
        using var game = new TestGame();
        var row = new CardEntity
        {
            Name = "Witness",
            TypeLine = "Creature",
            OracleText = "When this creature enters, you may discard your hand. If you do, draw two cards.",
        };
        var frame = Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(row.OracleText, row, out _));
        var source = CardDefinition.Creature(row.Name, "", 1, 1).WithAbility(frame).Build();
        for (var i = 0; i < hand; i++) game.Place(game.Alice, "Mountain", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var offers = 0;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => { offers++; return accept; };

        game.Enter(game.Alice, DefinitionBuild.Build(source, game.Alice));
        await game.ResolveAsync();

        Assert.Equal(1, offers);
        Assert.Equal(accept ? expected : hand, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData("discard your hand and draw two cards")]
    [InlineData("discard your hand. Draw three cards")]
    [InlineData("discard your hand. Then draw four cards")]
    [InlineData("you may discard your hand and draw five cards")]
    [InlineData("you may discard your hand, then draw six cards")]
    [InlineData("discard your hand, then draw eight cards")]
    public void TheJoinAndChoiceRenderAsPrinted(string words)
    {
        var grammar = Grammar.Engine.Start();
        var effect = Assert.IsType<EffectDef.DiscardThenDrawThatMany>(WholeHandRedrawPhrase.Read(new Phrase(words), grammar));
        Assert.Equal(words, WholeHandRedrawPhrase.Render(effect, grammar));
    }

    [Theory]
    [InlineData("you may discard your hand. If you do, draw two cards", true)]
    [InlineData("you may discard your hand, then draw two cards", false)]
    public async Task AProhibitedDrawStopsTheCombinedChoice(string words, bool offers)
    {
        using var game = new TestGame();
        var row = new CardEntity
        {
            Name = "Witness", TypeLine = "Creature", OracleText = $"When this creature enters, {words}.",
        };
        var frame = Assert.IsType<TriggeredAbilityDef>(
            Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(row.OracleText, row, out _));
        var source = DefinitionBuild.Build(CardDefinition.Creature(row.Name, "", 1, 1).WithAbility(frame).Build(), game.Alice);
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Bob, "Spirit of the Labyrinth");
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Library);
        using (game.Game.EnterScope()) Assert.Single(Fx.DrawCardsForTests(game.Alice, 1));
        var next = Assert.Single(game.Alice.Zones.Library.CardsView);
        var questions = 0;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => { questions++; return true; };

        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Assert.Equal(offers ? 1 : 0, questions);
        Assert.Equal(offers ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
        Assert.Equal(ZoneType.Library, next.Zone);
    }

    [Fact]
    public void TheTargetedSpellingIsSharedBySpellsAndModes()
    {
        const string words = "discard your hand, then draw cards equal to the number of cards in target opponent's hand";
        var session = Grammar.Engine.Start();
        var effect = Assert.IsType<EffectDef.DiscardThenDrawThatMany>(WholeHandRedrawPhrase.Read(new Phrase(words), session));
        Assert.Single(session.Targets);
        Assert.Equal(words, WholeHandRedrawPhrase.Render(effect, session));
        var row = EmbeddedCardRepository.Shared.GetByName("Borrowed Knowledge")!;
        var alone = new CardEntity { Name = "Witness", TypeLine = "Sorcery", ManaCost = "{2}{R}", OracleText = SliceInfo.Sentence(words) + "." };
        var family = new InstructionSpellFamily();
        var reading = Assert.IsType<LineReading>(family.Read(alone, alone.OracleText));
        Assert.NotNull(family.DefineSpell(reading));
        var generation = DefinitionGenerator.Generate(row);
        Assert.True(generation.Card is not null, string.Join("; ", generation.Refusals));
    }

    [Fact, ProvesFamily(SpellProof, Scenario.Baseline, Partition = Row)]
    public Task TheSpellRowResolves() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{new WholeHandRedrawSpellGame().Words}"));

    [Fact, ProvesFamily(SpellProof, Scenario.ControlChange, Partition = Row)]
    public Task TheCasterRedrawsEvenIfAnotherPlayerOwnsTheSpell() =>
        new WholeHandRedrawSpellGame().PlayCard(Wager, Variant.ControlChange);

    [Fact, ProvesFamily(SpellProof, Scenario.Copy, Partition = Row)]
    public Task BothSpellControllersRedraw() => new WholeHandRedrawSpellGame().PlayCard(Wager, Variant.Copy);

    [Fact, ProvesFamily(SpellProof, Scenario.ThreeSeats, Partition = Row)]
    public Task OnlyTheCasterRedrawsAtThreeSeats() => new WholeHandRedrawSpellGame().PlayCard(Wager, Variant.ThreeSeats);

    [Fact, ProvesFamily(SpellProof, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellDiscardsNothing() => new WholeHandRedrawSpellGame().CounteredThenCastAgain(Wager, Variant.Plain);

    [Fact, ProvesFamily(SpellProof, Scenario.Replacement, Partition = Row)]
    public Task ADiscardReplacementDoesNotChangeAFixedDraw() =>
        new WholeHandRedrawSpellGame().Play(Wager, Variant.Plain, 2, restInPeace: true);

    private static TestGame Seats(bool fourSeats) =>
        fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();

    private static Permanent BuildEnterprise(TestGame game)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Enterprise)!;
        var generation = DefinitionGenerator.Generate(row);
        Assert.True(generation.Card is not null, string.Join("; ", generation.Refusals));
        return Assert.IsAssignableFrom<Permanent>(DefinitionBuild.Build(generation.Card!.Definition, game.Alice));
    }
}

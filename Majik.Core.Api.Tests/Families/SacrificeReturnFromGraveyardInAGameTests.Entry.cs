using Majik.Bot.Probes;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SacrificeReturnFromGraveyardInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntriesSeeEachOtherAndTheirChoicesPrecedeTheLegendRule(int seats)
    {
        using var game = New(seats);
        Warrior(game, game.Alice, ZoneType.Battlefield);
        var legend = CardDefinition.Creature("Fixture Returning Legend", "{3}{B}", 3, 3)
            .WithSupertype(CardSupertype.Legendary).WithSubtype(CardSubtype.Klingon)
            .WithAbility(TriggerProductGame.Frame("Whenever another creature you control enters", "each opponent loses 1 life"))
            .Build();
        var first = game.Place(game.Alice, DefinitionBuild.Build(legend, game.Alice), ZoneType.Graveyard);
        var second = game.Place(game.Alice, DefinitionBuild.Build(legend, game.Alice), ZoneType.Graveyard);
        var chooser = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Choosing Warrior", "{2}{B}", 2, 2).WithSubtype(CardSubtype.Warrior)
                .WithAbility(new AsEntersChoiceDef(Seq.Of(CardType.Artifact, CardType.Creature), "Choose a card type."))
                .Build(), game.Alice), ZoneType.Graveyard);
        var replacements = 0;
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == first && move.ToZone == ZoneType.Battlefield,
            (move, _) => { replacements++; return move with { EntersTapped = true }; }));
        var life = game.Bob.LifeTotal;
        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.QueueChoice(candidates =>
        {
            Assert.Equal(new object[] { CardType.Artifact, CardType.Creature }, candidates);
            Assert.Equal(ZoneType.Graveyard, first.Zone);
            Assert.Equal(ZoneType.Graveyard, second.Zone);
            return [CardType.Artifact];
        });
        script.QueueChoice(candidates =>
        {
            Assert.Contains(first, candidates);
            Assert.Contains(second, candidates);
            Assert.Equal(ZoneType.Battlefield, chooser.Zone);
            return [first];
        });
        await CastPromise(game);
        await game.ResolveAsync();

        Assert.Equal(1, replacements);
        Assert.True(((Permanent)first).IsTapped);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(CardType.Artifact, chooser.ChoicesMade?.CardType);
        Assert.Equal(life - 4, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderStaysOutWhileItWaitsForItsCommandZoneChoice(int seats)
    {
        const string name = "Barktooth Warbeard";
        var list = new CommanderGateDeck("Fixture return deck", [new(name, 1, true), new(Promise, 1), new("Swamp", 98)]);
        Assert.Empty(CommanderAdmission.Problems(list, EmbeddedCardRepository.Shared, seats));
        var deck = new TestSeat(Deck: ScenarioKit.Library, Commanders: [name]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, format: GameFormat.Commander,
            dave: seats == 4 ? deck : null);
        var commander = game.CommandersOf(game.Alice)[0];
        game.Place(game.Alice, commander);
        var twin = game.Place(game.Alice, name, ZoneType.Graveyard);
        var zoneWhenTwinEnters = new List<ZoneType>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.Card == twin && e.ToZone == ZoneType.Battlefield) zoneWhenTwinEnters.Add(commander.Zone);
        });
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        await CastPromise(game);
        await game.ResolveAsync();
        Assert.Equal(new[] { ZoneType.Graveyard }, zoneWhenTwinEnters);
        Assert.Equal(ZoneType.Command, commander.Zone);
        Assert.Equal(ZoneType.Battlefield, twin.Zone);
    }

    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachCopyExcludesOnlyItsOwnPayment(int seats)
    {
        using var game = New(seats);
        var first = game.Place(game.Alice, Piker);
        var second = game.Place(game.Alice, Changeling);
        var twin = Warrior(game, game.Alice, ZoneType.Graveyard);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await CastPromise(game);
        await ScenarioKit.Cast(game, game.Alice, ScenarioKit.SpellCopier, "RR", game.Services.Stack.Top!);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(_ => [first]);
        game.Script(game.Alice).QueueChoice(_ => [second]);
        await game.ResolveAsync();

        Assert.Equal(2, Offers(log).Count());
        Assert.Equal(new ICard[] { first, second }, sacrifices.Select(e => e.SacrificedCard));
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Graveyard, second.Zone);
        Assert.Equal(ZoneType.Battlefield, twin.Zone);
    }

    [Theory]
    [InlineData("other Klingon and Warrior ")]
    [InlineData("other Warrior ")]
    [InlineData("Warrior ")]
    [InlineData("")]
    public void TheGroupWordingRoundTrips(string group)
    {
        var text = $"You may sacrifice a Klingon or Warrior. If you do, return all {group}creature cards from your graveyard to the battlefield.";
        var family = new InstructionSpellFamily();
        var row = new CardEntity { Name = "Fixture Return Spell", TypeLine = "Sorcery", ManaCost = "{4}{B}", OracleText = text };
        var reading = Assert.IsType<Majik.Core.CardText.LineReading>(family.Read(row, text));
        Assert.Equal(text, family.TryRender(reading));
        Assert.Equal(SacrificeReturnFromGraveyardSpellGame.Partition, InstructionSpellFamily.PartitionOf(reading));
        Assert.NotNull(family.DefineSpell(reading));
    }
}

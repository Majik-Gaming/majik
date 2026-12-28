using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(ActivatedWholeHandRedrawFamily.FamilyName)]
[Trait("NotAGuard", "Plays focused redraw scenarios and supplies the activation family its line game.")]
public sealed class WholeHandRedrawRulesTests
{
    private const string Enterprise = "U.S.S. Enterprise-C, Time-Tossed";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(PlayPrintedActivation);

    private static async Task PlayPrintedActivation(string name)
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, name);
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>(), a =>
            a.Definition is ActivatedAbilityDef { Effect: EffectDef.DiscardThenDrawThatMany });
        var frame = Assert.IsType<ActivatedAbilityDef>(ability.Definition);
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Hand);
        Stock(game, 24);
        game.AddMana(game.Alice, "WWUUBBRRGGCCCCCCCCCCCCCCCC");
        ((Permanent)source).ClearSummoningSickness();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => true;
        var drawn = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        object[] targets = frame.Targets.Count == 0 ? [] : [game.Bob];

        Assert.True(await game.ActivateAsync(game.Alice, ability, targets));
        await game.ResolveAsync();

        Assert.Same(held, Assert.Single(discards).Card);
        Assert.All(drawn, draw => Assert.Same(game.Alice, draw.Player));
        var amount = Assert.IsType<EffectDef.DiscardThenDrawThatMany>(frame.Effect).DrawCount;
        if (amount is QuantityDef.Fixed count) Assert.Equal(count.Value, drawn.Count);
        if (amount is null or QuantityDef.TargetHandSize) Assert.Single(drawn);
    }


    [Theory]
    [InlineData("self-entry", "When this creature enters", "discard your hand, then draw three cards")]
    [InlineData("self-entry-or-death", "When this creature enters or dies",
        "you may discard your hand. If you do, draw a card for each card discarded this way")]
    [InlineData("your-step", "At the beginning of your end step", "discard your hand, then draw three cards")]
    [InlineData("self-attack", "Whenever this creature attacks",
        "you may discard your hand. If you do, draw a card for each card discarded this way")]
    public async Task TheInstructionPlaysAfterEachEventAndUsesItsController(string on, string head, string words)
    {
        const string row = "whole-hand-redraw";
        var product = new TriggerProductInAGameTests();
        product.ThePairIsInTheProductAndClaimed(on, head, row, words);
        await product.EachEventMakesTheInstructionHappenOnce(on, head, row, words);
        await product.TheControllerOfAStolenSourceGetsTheInstruction(on, head, row, words);
        if (words.StartsWith("you may ", StringComparison.Ordinal))
            await product.ADeclineDoesWhatTheInstructionSays(on, head, row, words);
    }

    [Fact]
    public Task AnActivationReadsTheSharedRedraw()
    {
        var proof = new WholeHandRedrawActivationProof();
        return ProofRunner.For(proof).Baseline(proof.Example);
    }

    [Fact]
    public async Task ASpellSequenceUsesTheSharedRedraw()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var spellRow = new CardEntity
        {
            Name = "Witness", TypeLine = "Instant", Layout = "normal", ManaCost = "{R}",
            OracleText = "Discard your hand, then draw two cards. You gain 3 life.",
        };
        var spell = DefinitionGenerator.Generate(spellRow);
        Assert.True(spell.Card is not null, string.Join("; ", spell.Refusals));
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Stock(game, 12);
        game.AddMana(game.Alice, "R");
        var drew = game.Record<CardDrawnEvent>();
        var life = game.Alice.LifeTotal;
        var card = game.Place(game.Alice, DefinitionBuild.Build(spell.Card!.Definition, game.Alice), ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, card));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, held.Zone);
        Assert.Equal(2, drew.Count);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
        Assert.Equal(life + 3, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AJoinedTriggerKeepsTheDiscardChoiceOnItsOwnStep(bool accept)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var row = new CardEntity
        {
            Name = "Witness", TypeLine = "Creature",
            OracleText = "When this creature enters, you gain 3 life. You may discard your hand. If you do, draw two cards.",
        };
        var frame = Assert.IsType<TriggeredAbilityDef>(
            Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(row.OracleText, row, out _));
        var joined = Assert.IsType<EffectDef.Instructions>(frame.Effect);
        Assert.Collection(joined.Steps, step => Assert.IsType<EffectDef.GainLife>(step),
            step => Assert.IsType<EffectDef.DiscardThenDrawThatMany>(step));
        Assert.False(frame.Optional);
        var source = DefinitionBuild.Build(CardDefinition.Creature(row.Name, "", 1, 1).WithAbility(frame).Build(), game.Alice);
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Stock(game, 4);
        var life = game.Alice.LifeTotal;
        var draws = game.Record<CardDrawnEvent>();
        var offers = 0;
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ => { offers++; return accept; };

        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        Assert.Equal(1, offers);
        Assert.Equal(life + 3, game.Alice.LifeTotal);
        Assert.Equal(accept ? ZoneType.Graveyard : ZoneType.Hand, held.Zone);
        Assert.Equal(accept ? 2 : 0, draws.Count);
    }

    [Fact]
    public async Task APreventedDiscardDoesNotCountAndMadnessStillTriggers()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var saved = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var land = game.Place(game.Alice, "Island", ZoneType.Hand);
        var madness = game.Place(game.Alice, "Fiery Temper", ZoneType.Hand);
        game.Place(game.Alice, "Marauding Mako");
        game.Place(game.Alice, "Glint-Horn Buccaneer");
        var events = game.Record<TriggeredAbilityTriggeredEvent>();
        var discards = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        Stock(game, 8);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == saved && move.ToZone == ZoneType.Graveyard, (_, _) => null));
        game.Script(game.Alice).QueueYesNo(true);

        game.Enter(game.Alice, Enterprise);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, saved.Zone);
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Graveyard, madness.Zone);
        Assert.Equal(2, discards.Count);
        Assert.Equal(2, drawn.Count);
        Assert.Single(events, e => e.Ability.Source is ICard { Name: "Marauding Mako" });
        Assert.Equal(2, events.Count(e => e.Ability.Source is ICard { Name: "Glint-Horn Buccaneer" }));
    }

    [Fact]
    public async Task ACardDiscardedFromTheHandCanReplaceTheNextDraw()
    {
        using var game = new TestGame();
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Stock(game, 8);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        var drawn = game.Record<CardDrawnEvent>();

        game.Enter(game.Alice, Enterprise);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Hand, imp.Zone);
        Assert.Single(drawn);
        Assert.Equal(2, game.Alice.Zones.Library.Count);
    }

    [Fact]
    public async Task ATriggerForkAfterItsSourceLeavesCanAnswerDifferently()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Stock(game, 5);
        var ship = game.Place(game.Alice, Enterprise);
        game.Leave(ship, ZoneType.Graveyard);

        var accept = new ScriptedAgent { PlainAnswers = true };
        accept.QueueYesNo(true);
        var fork = SandboxGame.From(game.Game.Players, new GameRandom(1), _ => accept, game.Services.Stack,
            game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);

        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Contains(fork.Game.Players[0].Zones.Hand.CardsView, card => card.Name == "Forest");
        Assert.Equal(ZoneType.Hand, held.Zone);

        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, held.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PhasingKeepsThePendingTriggerAndBlinkCreatesAnother(bool blink)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Players[3];
        var held = game.Place(you, "Mountain", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(you, "Forest", ZoneType.Library);
        var source = Assert.IsAssignableFrom<Permanent>(game.Enter(you, Enterprise));
        var before = source.Ref;
        var asked = new List<ObjectRef>();
        game.Script(you).OtherDeclarativeYesNoAnswer = _ =>
        {
            asked.Add(Assert.IsType<TriggeredAbility>(game.Services.Stack.CurrentlyResolving).SourceObject!.Value);
            return true;
        };
        var draws = game.Record<CardDrawnEvent>();

        if (blink)
        {
            game.Leave(source, ZoneType.Exile);
            using (game.Game.EnterScope()) game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, you);
            Assert.NotEqual(before, source.Ref);
        }
        else
        {
            source.SetPhasedStatus(new(you.Id));
            Assert.False(source.IsPresentOnBattlefield);
            Assert.Equal(before, source.Ref);
        }
        await game.ResolveAsync();
        if (!blink)
        {
            source.SetPhasedStatus(null);
            Assert.True(source.IsPresentOnBattlefield);
            await game.ResolveAsync();
        }

        var expected = blink ? new[] { before, source.Ref } : [before];
        Assert.Equal(expected.OrderBy(reference => reference.Incarnation), asked.OrderBy(reference => reference.Incarnation));
        Assert.Equal(expected.Length, draws.Count);
        Assert.Equal(ZoneType.Graveyard, held.Zone);
    }

    // CR 603.3b, 700.4: a ship below its station number dies as well as one that is a creature. The second question is about
    // the hand the first one drew.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoDestroyedTogetherAskOneAfterTheOther(bool fourSeats)
    {
        using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
        var vessel = (Permanent)game.Place(game.Alice, Enterprise);
        // The legend rule leaves no two ships of one name, so the other is a creature with the same line.
        var creature = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Witness", "", 1, 1)
            .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersOrDiesSelf("this creature"),
                new EffectDef.DiscardThenDrawThatMany(EffectDef.RedrawDiscard.OptionalWholeHand))).Build(), game.Alice));
        Assert.False(vessel.IsEffectivelyCreature());
        var held = new[] { game.Place(game.Alice, "Mountain", ZoneType.Hand), game.Place(game.Alice, "Mountain", ZoneType.Hand) };
        Stock(game, 8);
        var hands = new List<ICard[]>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = _ =>
        {
            hands.Add([.. game.Alice.Zones.Hand.CardsView]);
            return true;
        };
        var discards = game.Record<DiscardedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var sweep = game.Place(game.Alice, "Akroma's Vengeance", ZoneType.Hand);
        game.AddMana(game.Alice, "CCCCWW");

        Assert.True(await game.CastAsync(game.Alice, sweep));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, vessel.Zone);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.Equal(2, hands.Count);
        Assert.Equal(held, hands[0]);
        Assert.Equal(drawn.Take(2).Select(draw => draw.Card), hands[1]);
        Assert.Equal(4, discards.Count);
        Assert.Equal(4, drawn.Count);
    }

    // CR 608.2b, 800.4a: without its one target the spell does nothing at all, so the hand stays too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheHandStaysWhenThePlayerCountedIsNoLegalTarget(bool leaves)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var held = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Hand);
        Stock(game, 4);
        var spell = game.Place(game.Alice, "Borrowed Knowledge", ZoneType.Hand);
        game.AddMana(game.Alice, "CCRW");
        game.Script(game.Alice).QueueMode(0);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        var drawn = game.Record<CardDrawnEvent>();
        Assert.True(await game.CastAsync(game.Alice, spell));

        var left = leaves ? game.Game.ConcedeWhenNextChecked(game.Bob) : Task.CompletedTask;
        if (!leaves) game.Enter(game.Bob, "Leyline of Sanctity");
        await game.ResolveAsync();
        await left;

        Assert.Equal(leaves, game.Bob.HasLost);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.Equal(ZoneType.Hand, held.Zone);
        Assert.Empty(drawn);
    }

    // CR 608.2c, 608.2h: the discard comes first and the number is counted then, so the question promises none.
    [Fact]
    public async Task ACountTheDiscardChangesIsNotPromisedInTheQuestion()
    {
        using var game = new TestGame();
        var row = new CardEntity
        {
            Name = "Witness", TypeLine = "Creature",
            OracleText = "When this creature enters, you may discard your hand. If you do, draw a card for each card in your graveyard.",
        };
        var frame = Assert.IsType<TriggeredAbilityDef>(
            Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(row.OracleText, row, out _));
        game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        Stock(game, 8);
        var questions = new List<string>();
        game.Script(game.Alice).OtherDeclarativeYesNoAnswer = question => { questions.Add(question); return true; };
        var drawn = game.Record<CardDrawnEvent>();

        game.Enter(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature(row.Name, "", 1, 1).WithAbility(frame).Build(), game.Alice));
        await game.ResolveAsync();

        Assert.Equal(3, drawn.Count);
        var asked = Assert.Single(questions);
        Assert.Contains("counted after you discard (1 now)", asked);
        Assert.DoesNotContain("draw 1", asked);
    }

    [Fact]
    public async Task ConcedingBeforeTheTriggerResolvesSkipsTheQuestion()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Players[3];
        game.Place(you, "Mountain", ZoneType.Hand);
        game.Place(you, "Forest", ZoneType.Library);
        game.Enter(you, Enterprise);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        var questions = 0;
        game.Script(you).OtherDeclarativeYesNoAnswer = _ => { questions++; return true; };
        var draws = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();

        var left = game.Game.ConcedeWhenNextChecked(you);
        await game.ResolveAsync();
        await left;

        Assert.Empty(draws);
        Assert.Empty(discarded);
        Assert.Equal(0, questions);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BothBotsRedrawAnEmptyOrWeakHandAndKeepAUsefulOne(bool searchBot, bool fourSeats)
    {
        await Decide(Array.Empty<string>(), fixedCount: true, yes: true);
        await Decide(["Craw Wurm", "Craw Wurm"], fixedCount: false, yes: true);
        await Decide(["Grizzly Bears", "Grizzly Bears"], fixedCount: false, yes: false);

        async Task Decide(string[] cards, bool fixedCount, bool yes)
        {
            using var game = fourSeats ? new TestGame(carol: new(), dave: new()) : new TestGame();
            foreach (var card in cards) game.Place(game.Alice, card, ZoneType.Hand);
            game.Place(game.Alice, "Forest");
            game.Place(game.Alice, "Forest");
            Stock(game, 8);
            game.SetAgent(game.Alice, searchBot
                ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
            var drawn = game.Record<CardDrawnEvent>();
            var witness = CardDefinition.Artifact("Witness", "").WithAbility(new TriggeredAbilityDef(
                new TriggerDef.EntersSelf(), new EffectDef.DiscardThenDrawThatMany(
                    EffectDef.RedrawDiscard.OptionalWholeHand, fixedCount ? new QuantityDef.Fixed(2) : null))).Build();
            game.SetTurn(game.Bob);
            game.Enter(game.Alice, DefinitionBuild.Build(witness, game.Alice));
            await game.ResolveAsync();

            Assert.Equal(yes ? 2 : 0, drawn.Count);
        }
    }

    private static void Stock(TestGame game, int cards)
    {
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
    }
}

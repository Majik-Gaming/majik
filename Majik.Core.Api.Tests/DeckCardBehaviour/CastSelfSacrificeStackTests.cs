using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[OwnCardRows("the spells vary the cost and stack characteristics seen by Sanctum's trigger")]
public sealed class CastSelfSacrificeStackTests
{
    private const string Land = "Sanctum of Ugin";

    // CR 105.2c, 202.3, 601.2f, 702.114a: match the spell's characteristics, including devoid, before payment modifiers.
    [Theory]
    [InlineData("Meteor Golem", "6", true)]
    [InlineData("Birthing Hulk", "6G", false)]
    public async Task SanctumSeesThePrintedValueOfADiscountedOrDevoidSpell(string name, string mana, bool discounted)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = game.Place(you, Land);
        if (discounted)
        {
            game.Place(you, "Foundry Inspector");
            var target = game.Place(game.Bob, "Hill Giant");
            game.Script(you).QueueTargets([target]);
        }
        var spell = game.Place(you, name, ZoneType.Hand);
        var witness = game.Place(you, "Ornithopter", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(cards => cards.Single());
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, spell));
        Assert.Equal(7, SpellManaValue.Of(Assert.IsType<Spell>(game.Services.Stack.Top)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Hand, witness.Zone);
    }

    // CR 903.8: commander tax changes the total cost without changing the mana value on the stack.
    [Theory]
    [InlineData("Zhulodok, Void Gorger", "8", 6, false)]
    [InlineData("Kozilek, the Great Distortion", "10CC", 10, true)]
    public async Task SanctumReadsACastFromTheCommandZoneWithoutCountingTax(string name, string mana, int value, bool matches)
    {
        using var game = new TestGame(alice: new(Commanders: [name]),
            bob: new(Commanders: ["Isamaru, Hound of Konda"]), format: GameFormat.Commander);
        var you = game.Alice;
        var commander = Assert.Single(you.Zones.Command.GetCards());
        // Kozilek's own cast trigger asks whether fewer than seven cards are in hand.
        for (var i = 0; i < 7; i++) game.Place(you, "Wastes", ZoneType.Hand);
        game.Game.Commanders.NoteCastFromCommandZone(commander, you);
        var land = game.Place(you, Land);
        game.Place(you, "Ornithopter", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(cards => cards.Single());
        game.AddMana(you, mana);
        Assert.True(await game.CastAsync(you, commander));
        Assert.Equal(value, SpellManaValue.Of(Assert.IsType<Spell>(game.Services.Stack.Top)));
        await game.ResolveAsync();
        Assert.Equal(matches ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        Assert.Equal(matches ? 1 : 0, game.Script(you).LibraryPicksSeen.Count);
    }

    // CR 603.3b: the nonactive seat's Chalice triggers above both lands. CR 113.7a: countering the spell leaves the triggers.
    [Fact]
    public async Task TwoLandsOrderTheirTriggers_AndOnlyTheRemainingLandPaysAfterTheSpellIsCountered()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var removed = game.Place(you, Land);
        var kept = game.Place(you, Land);
        var chalice = (Permanent)game.Place(game.Bob, "Chalice of the Void");
        chalice.Counters.Add(CounterType.Charge, 7);
        var cast = game.Place(you, "Meteor Golem", ZoneType.Hand);
        var answer = game.Place(you, "Beast Within", ZoneType.Hand);
        var witness = game.Place(you, "Ornithopter", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        var castWasCountered = false;
        game.Script(you).QueueLibraryPick(cards =>
        {
            castWasCountered = cast.Zone == ZoneType.Graveyard;
            return cards.Single();
        });
        game.Script(you).QueueTriggerOrder(triggers =>
        {
            Assert.Equal(2, triggers.Count);
            return [triggers.Single(entry => entry.Source == removed), triggers.Single(entry => entry.Source == kept)];
        });
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.Same(chalice, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            game.Script(you).QueueTargets([removed]);
            return new PriorityAction.CastSpell(answer, []);
        });
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        game.AddMana(you, "9G");
        Assert.True(await game.CastAsync(you, cast));
        await game.ResolveAsync();

        Assert.True(castWasCountered);
        Assert.Equal(ZoneType.Graveyard, removed.Zone);
        Assert.Equal(ZoneType.Graveyard, kept.Zone);
        Assert.Same(kept, Assert.Single(sacrifices).SacrificedCard);
        Assert.Equal(ZoneType.Hand, witness.Zone);
    }

    // CR 707.10: copying a qualifying instant onto the stack gives the copier no cast trigger.
    [Fact]
    public async Task ACopyOfTheOpponentsColorlessSpellDoesNotTriggerSanctum()
    {
        using var game = new TestGame();
        var log = new DecisionLog();
        log.Attach(game.Game);
        var you = game.Alice;
        game.SetTurn(game.Bob);
        var land = game.Place(you, Land);
        var definition = CardDefinition.Instant("Fixture Colorless Instant", "{7}")
            .WithSpell(new SpellDef(default, new EffectDef.GainLife(QuantityDef.Of(1)))).Build();
        var cast = game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob), ZoneType.Hand);
        game.AddMana(game.Bob, "7");
        Assert.True(await game.CastAsync(game.Bob, cast));
        var original = Assert.IsType<Spell>(game.Services.Stack.Top);
        game.AddMana(you, "RR");
        Assert.True(await game.CastAsync(you, game.Place(you, "Reverberate", ZoneType.Hand), original));
        game.Script(you).QueueTargets([]);
        await game.ResolveAsync();
        Assert.Equal(21, you.LifeTotal);
        Assert.Equal(21, game.Bob.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.DoesNotContain(log.Entries, entry => entry.Decision is YesNo);
    }

    // CR 708.2, 708.4: a face-down spell has mana value 0 and no subtypes, whatever its card says.
    [Theory]
    [InlineData(Land, "Darksteel Colossus")]
    [InlineData("Dreamcatcher", "Dreamcatcher")]
    public async Task AFaceDownSpellHasNeitherTheValueNorTheSubtype(string sourceName, string name)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var source = game.Place(you, sourceName);
        var cast = (Permanent)game.Place(you, name, ZoneType.Hand);
        cast.AddAbility(new FaceDownCastDef(FaceDownKind.Morph, new CostDef.Mana("{0}")).CreateAbility(cast, you));
        game.AddMana(you, "3");
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(cast, [], AlternativeCost: FaceDownCastCost.Of(cast))));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.True(cast.IsFaceDown);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    // CR 107.3b, 118.9c: a spell cast without paying keeps its mana value, and its X is 0.
    [Theory]
    [InlineData("Eldrazi Devastator", true)]
    [InlineData("Endless One", false)]
    public async Task ASpellCastForNothingCountsItsPrintedValue(string name, bool matches)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var land = game.Place(you, Land);
        game.Place(you, "Ornithopter", ZoneType.Library);
        var cast = game.Place(you, name, ZoneType.Exile);
        cast.GrantRuntimeExileCast(you, PermittedCastPrice.WithoutPayingItsManaCost);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(cards => cards.Single());
        var way = PlayPermissions.Casts(you, game.Players, you, game.Context().TurnNumber).Single(permitted => permitted.Card == cast).Cost;
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(cast, [], AlternativeCost: way)));
        await game.ResolveAsync();
        Assert.Equal(matches ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
    }

    // CR 701.23b: a colorless land creature is a creature card, while a colorless noncreature land is ineligible.
    [Fact]
    public async Task SanctumOffersAColorlessLandCreatureFromTheLibrary()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, Land);
        var creature = CardDefinition.Creature("Fixture Land Creature", "", 1, 1).WithType(CardType.Land).Build();
        var witness = game.Place(you, DefinitionBuild.Build(creature, you), ZoneType.Library);
        game.Place(you, "Wastes", ZoneType.Library);
        game.Script(you).QueueYesNo(true);
        game.Script(you).QueueLibraryPick(cards => cards.Single());
        game.AddMana(you, "8");
        Assert.True(await game.CastAsync(you, game.Place(you, "Eldrazi Devastator", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, witness.Zone);
    }

    [Fact]
    public async Task ForksWithTheTriggerStacked_CanPayOrDeclineIndependently()
    {
        using var live = new TestGame(carol: new(), dave: new());
        var you = live.Alice;
        var land = live.Place(you, Land);
        var witness = live.Place(you, "Ornithopter", ZoneType.Library);
        live.AddMana(you, "8");
        var cast = live.Place(you, "Eldrazi Devastator", ZoneType.Hand);
        Assert.True(await live.CastAsync(you, cast));
        Assert.True(await live.Services.Triggers.PutPendingTriggersOnStackAsync(you,
            live.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)live.Script(seat)), live.Context()));

        var script = new ScriptedAgent { PlainAnswers = true };
        script.QueueYesNo(true);
        script.QueueLibraryPick(cards => cards.Single());
        var copy = SandboxGame.From(live.Players, new GameRandom(41),
            seat => seat.Id == you.Id ? script : new ScriptedAgent { PlainAnswers = true }, live.Services.Stack, live.Services.TurnState,
            live.Services.Cards);
        using (copy.Driver.Open())
        {
            var ownLand = copy.State.CardMap[land.InstanceId];
            var ownWitness = copy.State.CardMap[witness.InstanceId];
            var copied = Assert.IsType<TriggeredAbility>(copy.Game.Services.Stack.Top);
            Assert.Equal(Assert.IsType<TriggeredAbility>(live.Services.Stack.Top).Id, copied.Id);
            Assert.Same(ownLand, copied.Source);
            await copy.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Graveyard, ownLand.Zone);
            Assert.Equal(ZoneType.Hand, ownWitness.Zone);
        }
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Library, witness.Zone);
        live.Script(you).QueueYesNo(false);
        await live.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.Equal(ZoneType.Library, witness.Zone);
    }
}

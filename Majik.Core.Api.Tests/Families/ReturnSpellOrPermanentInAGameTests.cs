using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays both alternatives in the same stack position at two and four seats.")]
public sealed class ReturnSpellOrPermanentInAGameTests
{
    [Theory]
    [InlineData("Unsubstantiate", 2, false)]
    [InlineData("Unsubstantiate", 2, true)]
    [InlineData("Unsubstantiate", 4, false)]
    [InlineData("Unsubstantiate", 4, true)]
    [InlineData("Venser, Shaper Savant", 2, false)]
    [InlineData("Venser, Shaper Savant", 2, true)]
    [InlineData("Venser, Shaper Savant", 4, false)]
    [InlineData("Venser, Shaper Savant", 4, true)]
    public async Task OneSlotReturnsEitherTheNamedSpellOrTheNamedPermanent(string name, int seats, bool choosePermanent)
    {
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Bob);
        var venser = name == "Venser, Shaper Savant";
        game.Place(game.Alice, venser ? "Soul Warden" : "Murmuring Mystic");
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var island = game.Place(game.Bob, "Island");
        var first = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Shock", ZoneType.Hand), "R", game.Alice);
        var other = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, "Dark Ritual", ZoneType.Hand), "B");
        var target = choosePermanent ? (object)(venser ? island : bears) : first;
        var countered = game.Record<SpellCounteredEvent>();
        if (venser)
        {
            game.Script(game.Alice).QueueTargets([target]);
            await ScenarioKit.Cast(game, game.Alice, name, "2UU");
        }
        else await ScenarioKit.Cast(game, game.Alice, name, "1U", target);

        await game.ResolveAsync();

        var offered = game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates;
        offered.Should().Contain(first).And.Contain(other).And.Contain(bears);
        if (venser) offered.Should().Contain(island);
        else offered.Should().NotContain(island);
        first.Card.Zone.Should().Be(choosePermanent ? ZoneType.Graveyard : ZoneType.Hand);
        (venser ? island : bears).Zone.Should().Be(choosePermanent ? ZoneType.Hand : ZoneType.Battlefield);
        other.Card.Zone.Should().Be(ZoneType.Graveyard);
        countered.Should().BeEmpty();
        if (venser)
        {
            game.Alice.Zones.Battlefield.GetCards().Should().Contain(card => card.Name == name);
            game.Alice.LifeTotal.Should().Be(choosePermanent ? 19 : 21);
        }
        else game.Alice.Zones.Battlefield.GetCards().Should().Contain(card => card.Name == "Bird Illusion Token");
    }

    [Theory]
    [InlineData("Unsubstantiate", 2)]
    [InlineData("Unsubstantiate", 4)]
    [InlineData("Venser, Shaper Savant", 2)]
    [InlineData("Venser, Shaper Savant", 4)]
    public async Task AnUncounterableSpellIsStillAValidTarget(string name, int seats)
    {
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Bob);
        var definition = CardDefinition.Instant("Protected Fixture", "{U}").WithKeyword(KeywordMarkers.Uncounterable)
            .WithSpell(new SpellDef(default, new EffectDef.Draw(new QuantityDef.Fixed(1)))).Build();
        var original = await CannotBeCounteredGames.Cast(game, game.Bob,
            game.Place(game.Bob, DefinitionBuild.Build(definition, game.Bob), ZoneType.Hand), "U");
        original.CannotBeCountered.Should().BeTrue();
        if (name == "Venser, Shaper Savant")
        {
            game.Script(game.Alice).QueueTargets([original]);
            await ScenarioKit.Cast(game, game.Alice, name, "2UU");
        }
        else await ScenarioKit.Cast(game, game.Alice, name, "1U", original);

        await game.ResolveAsync();

        original.Card.Zone.Should().Be(ZoneType.Hand);
        game.Bob.Zones.Hand.GetCards().Should().Equal(original.Card);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreatureThatLeavesBeforeUnsubstantiateResolvesStaysWhereItWent(int seats)
    {
        const string name = "Unsubstantiate";
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, name, "1U", bears);
        await ScenarioKit.Cast(game, game.Bob, "Shock", "R", bears);

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact, ExpectsRefusedAnswer(typeof(Decisions.ChooseTargets))]
    public async Task ACreatureAlreadyInTheGraveyardCannotBeAnnouncedAsATarget()
    {
        const string name = "Unsubstantiate";
        using var game = ReturnTargetSpellInAGameTests.WithCard(2, name);
        var bears = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);
        var bounce = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "1U");

        (await game.CastAsync(game.Alice, bounce, bears)).Should().BeFalse();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        bounce.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.GetAll().Should().BeEmpty();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VenserDoesNotReturnAPermanentThatDisappearsAfterTheTriggerChoosesIt(int seats)
    {
        const string name = "Venser, Shaper Savant";
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Bob);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        game.Script(game.Alice).QueueTargets([bears]);
        await ScenarioKit.Cast(game, game.Alice, name, "2UU");
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PassAction());
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
            game.Script(game.Bob).QueueTargets([bears]);
            return new PriorityAction.CastSpell(shock, []);
        });

        await game.ResolveAsync();

        bears.Zone.Should().Be(ZoneType.Graveyard);
        game.Bob.Zones.Hand.GetCards().Should().NotContain(bears);
    }

    // CR 903.9b: the owner of a commander spell may put it into the command zone instead of their hand.
    [Theory]
    [InlineData("Unsubstantiate", 2, true)]
    [InlineData("Unsubstantiate", 4, false)]
    [InlineData("Venser, Shaper Savant", 2, false)]
    [InlineData("Venser, Shaper Savant", 4, true)]
    public async Task TheOwnerOfACommanderSpellIsAskedWhereItGoes(string name, int seats, bool commandZone)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 5).ToArray(), Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null, format: GameFormat.Commander);
        game.SetTurn(game.Bob);
        var commander = game.CommandersOf(game.Bob)[0];
        game.AddMana(game.Bob, "W");
        (await game.CastAsync(game.Bob, commander)).Should().BeTrue();
        await CastNaming(game, name, game.Services.Stack.Top!);
        game.Script(game.Bob).QueueYesNo(commandZone);

        await game.ResolveAsync();

        game.Script(game.Bob).YesNoAsked.Should().ContainSingle();
        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        commander.Zone.Should().Be(commandZone ? ZoneType.Command : ZoneType.Hand);
    }

    // CR 702.11b, 702.21a, 113.6: hexproof and ward guard the permanent and not its spell.
    [Theory]
    [InlineData("Unsubstantiate", 2)]
    [InlineData("Unsubstantiate", 4)]
    [InlineData("Venser, Shaper Savant", 2)]
    [InlineData("Venser, Shaper Savant", 4)]
    public async Task HexproofAndWardGuardOnlyThePermanent(string name, int seats)
    {
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Bob);
        var hexproof = game.Place(game.Bob, "Slippery Bogle");
        var own = game.Place(game.Alice, "Slippery Bogle");
        var ward = game.Place(game.Bob, "Hulking Raptor");
        var spell = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Slippery Bogle", ZoneType.Hand), "G");
        await CastNaming(game, name, ward);
        await game.ResolveAsync();
        ward.Zone.Should().Be(ZoneType.Battlefield, "nobody paid for ward");
        game.Script(game.Alice).TargetRequestsSeen.Should().ContainSingle().Which.LegalCandidates
            .Should().NotContain(hexproof).And.Contain(own).And.Contain(ward).And.Contain(spell);

        var again = await CannotBeCounteredGames.Cast(game, game.Bob, game.Place(game.Bob, "Slippery Bogle", ZoneType.Hand), "G");
        if (name == "Unsubstantiate")
        {
            await CastNaming(game, name, again);
            await game.ResolveAsync();
            again.Card.Zone.Should().Be(ZoneType.Hand);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandThatStoppedBeingACreatureIsNoLongerATarget(int seats)
    {
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, "Unsubstantiate");
        var land = game.Place(game.Bob, "Mutavault");
        game.AddMana(game.Bob, "1");
        (await game.ActivateAsync(game.Bob, land.Abilities.OfType<IActivatedAbility>().Single(ability => ability is not IManaAbility))).Should().BeTrue();
        await game.ResolveAsync();
        await CastNaming(game, "Unsubstantiate", land);
        using (game.Game.EnterScope()) game.Services.Effects.ExpireEndOfTurn();

        await game.ResolveAsync();

        land.Zone.Should().Be(ZoneType.Battlefield, "it is no creature as the spell resolves (CR 608.2b)");
    }

    // CR 113.7a, 603.3a: the trigger waits on the stack without its source.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task VensersTriggerStillReturnsItsTargetAfterVenserLeft(int seats)
    {
        const string name = "Venser, Shaper Savant";
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Bob);
        var bears = game.Place(game.Bob, "Grizzly Bears");
        var unsummon = game.Place(game.Bob, "Unsummon", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        game.Script(game.Alice).QueueTargets([bears]);
        var venser = await ScenarioKit.Cast(game, game.Alice, name, "2UU");
        SandboxGame? pending = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PassAction());
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>();
            pending = SandboxGame.From(game.Players, new GameRandom(1),
                _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
            game.Script(game.Bob).QueueTargets([venser]);
            return new PriorityAction.CastSpell(unsummon, []);
        });

        await game.ResolveAsync();

        venser.Zone.Should().Be(ZoneType.Hand);
        bears.Zone.Should().Be(ZoneType.Hand);

        // A copy of the game made while the trigger waited names the same target.
        using var run = pending!.Driver.Open();
        await pending.Driver.PriorityRoundAsync();
        pending.Game.Players[0].Zones.Battlefield.GetCards().Should().Contain(card => card.Name == name);
        pending.Game.Players[1].Zones.Hand.GetCards().Should().Contain(card => card.Name == "Grizzly Bears");
    }

    // CR 603.3d: the trigger must name something. The bot takes the best of the others' and else the least of its own.
    [Theory]
    [InlineData("heuristic", 2, false)]
    [InlineData("mcts", 4, false)]
    [InlineData("engine", 4, false)]
    [InlineData("heuristic", 4, true)]
    [InlineData("mcts", 2, true)]
    [InlineData("engine", 2, true)]
    public async Task TheBotsTriggerTakesTheBestOpposingObjectOrTheLeastOfItsOwn(string engine, int seats, bool onlyItsOwn)
    {
        const string name = "Venser, Shaper Savant";
        using var game = ReturnTargetSpellInAGameTests.WithCard(seats, name);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Craw Wurm");
        var land = game.Place(game.Alice, "Forest");
        Card? giant = null;
        if (!onlyItsOwn)
        {
            game.Place(game.Bob, "Forest");
            giant = game.Place(game.Bob, "Hill Giant");
        }
        var spell = await CannotBeCounteredGames.Cast(game, game.Alice, game.Place(game.Alice, "Hill Giant", ZoneType.Hand), "3R");
        await ScenarioKit.Cast(game, game.Alice, name, "2UU");
        game.SetAgent(game.Alice, engine == "engine"
            ? new HeuristicBotAgent(cardRepository: EmbeddedCardRepository.Shared)
            : BotSeat.Create(game.Alice, "Default", 1, engine));

        var returned = new List<ICard>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Hand) returned.Add(move.Card);
        });

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        spell.Card.Zone.Should().Be(ZoneType.Battlefield, "the bot does not give up the spell it paid for");
        returned.Should().Equal(onlyItsOwn ? land : giant!);
    }

    private static async Task CastNaming(TestGame game, string name, object target)
    {
        if (name != "Venser, Shaper Savant")
        {
            await ScenarioKit.Cast(game, game.Alice, name, "1U", target);
            return;
        }
        game.Script(game.Alice).QueueTargets([target]);
        await ScenarioKit.Cast(game, game.Alice, name, "2UU");
    }
}

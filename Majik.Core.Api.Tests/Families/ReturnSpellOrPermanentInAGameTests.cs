using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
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
}

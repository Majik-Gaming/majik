using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A bot does not pay a counted cost with what it would rather keep.</summary>
[OwnCardRows("which activations a bot proposes, never what a line does")]
public sealed class CostRowActivationBotTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        return game;
    }

    private static Permanent Put(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static bool Proposes(TestGame game, Permanent source) => ObjectCostActivationPolicy.WorthActivating(
        source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility), game.Alice, game.Context(game.Alice));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TappingAttackersForACard_WaitsForTheEndOfTheTurnBeforeItsOwn(int seats)
    {
        using var game = Seats(seats);
        var dragon = Put(game, "Shimmer Dragon");
        var robots = new[] { Put(game, "Ornithopter"), Put(game, "Ornithopter") };
        foreach (var robot in robots) robot.ClearSummoningSickness();

        Proposes(game, dragon).Should().BeFalse("both could attack");
        var last = game.Players[^1];
        game.SetTurn(last, StepStateType.End);
        Proposes(game, dragon).Should().BeTrue("they untap before they are needed (CR 502.3)");
        if (seats > 2)
        {
            game.SetTurn(game.Players[1], StepStateType.End);
            Proposes(game, dragon).Should().BeFalse("another player's turn comes first");
        }

        game.SetTurn(game.Alice);
        Put(game, "Darksteel Relic");
        Put(game, "Darksteel Relic");
        Proposes(game, dragon).Should().BeTrue("two artifacts that can do nothing else pay");
    }

    // CR 704.5a, 704.5f, 704.5g. The last counter is the creature itself, so it is weighed as a sacrifice is.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCounterThatKeepsItAliveIsSpent_OnlyForAsMuchOrWhenItIsLeaving(int seats)
    {
        using var game = Seats(seats);
        var ballista = LastCounter(game);
        Pings(game, ballista).Should().BeFalse("one damage is not worth the creature");
        game.Place(game.Bob, "Hill Giant");
        Pings(game, ballista).Should().BeFalse("nor does it fell a 3/3");

        var lions = game.Place(game.Bob, "Savannah Lions");
        Pings(game, ballista).Should().BeTrue("one damage fells a better creature");
        Aim(game, ballista).Should().BeSameAs(lions);
        game.Leave(lions, ZoneType.Graveyard);

        var shock = game.Place(game.Bob, "Shock", ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, shock, ballista)).Should().BeTrue();
        Pings(game, ballista).Should().BeTrue("Shock takes it anyway");
        await game.ResolveAsync();

        var second = LastCounter(game);
        game.Bob.LoseLife(game.Bob.LifeTotal - 1);
        Pings(game, second).Should().BeTrue("one damage takes Bob out");
        Aim(game, second).Should().BeSameAs(game.Bob);
        game.Place(game.Bob, "Leyline of Sanctity");
        Pings(game, second).Should().BeFalse("Bob can't be its target, and nobody else is at 1 life");
    }

    private static Permanent LastCounter(TestGame game)
    {
        var ballista = Put(game, "Walking Ballista");
        ballista.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
        return ballista;
    }

    private static ActivatedAbility Ping(Permanent ballista) => ballista.Abilities.OfType<ActivatedAbility>()
        .Single(a => a.Costs.All(cost => cost is not Majik.Core.Costs.ManaCostCost));

    private static bool Pings(TestGame game, Permanent ballista) =>
        ObjectCostActivationPolicy.WorthActivating(Ping(ballista), game.Alice, game.Context(game.Alice))
        && TargetedDamageActivationPolicy.WorthActivating(Ping(ballista), game.Context(game.Alice));

    private static object? Aim(TestGame game, Permanent ballista) => TargetedDamageActivationPolicy.AimOf(
        new PriorityAction.ActivateAbility(Ping(ballista), []), game.Context(game.Alice));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ALandIsReturnedForACard_OnlyOnceItIsUsed(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        const string line = "{4}, Return a land you control to its owner's hand: Draw a card.";
        var family = new Majik.Core.CardText.Families.SimpleActivationFamily();
        var card = new Majik.Core.CardData.CardEntity { Name = "Cost Fixture", Layout = "normal", TypeLine = "Artifact", OracleText = line };
        var fixture = Majik.Core.Definitions.CardDefinition.Artifact("Cost Fixture", "{2}")
            .WithAbility(family.Define(family.Read(card, line)!)!.Value.Single());
        var soramaro = game.Place(game.Alice,
            (Permanent)Majik.Core.Definitions.DefinitionBuild.Build(fixture.Build(), game.Alice));
        var land = Put(game, "Forest");

        Proposes(game, soramaro).Should().BeFalse("an untapped land is still to be used");
        land.Tap();
        Proposes(game, soramaro).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACardIsDiscardedForLife_OnlyWhenTheLifeMatters(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var peace = Put(game, "Peace of Mind");

        Proposes(game, peace).Should().BeFalse();
        game.Alice.LoseLife(game.Alice.LifeTotal - 3);
        Proposes(game, peace).Should().BeTrue();
    }

    [Theory]
    [InlineData("Floodbringer", 2)]
    [InlineData("Floodbringer", 4)]
    [InlineData("Oboro Breezecaller", 2)]
    [InlineData("Oboro Breezecaller", 4)]
    public void ALandIsNeverReturnedToTapOrUntapAnother(string name, int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, name);
        for (var i = 0; i < 8; i++) Put(game, "Island");
        Put(game, "Forest").Tap();
        game.Place(game.Bob, "Forest");

        Proposes(game, source).Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ThreeLandsAreReturned_OnlyWhenUsed_AndEnoughStay(int seats)
    {
        using var game = Seats(seats);
        var mage = Put(game, "Soratami Mirror-Mage");
        game.Place(game.Bob, "Grizzly Bears");
        var lands = Enumerable.Range(0, 7).Select(_ => Put(game, "Island")).ToArray();

        Proposes(game, mage).Should().BeFalse("no land is used yet");
        foreach (var land in lands.Take(3)) land.Tap();
        Proposes(game, mage).Should().BeTrue("four lands stay");
        game.Leave(lands[^1], ZoneType.Exile);
        Proposes(game, mage).Should().BeFalse("three lands would stay");
    }

    [Theory]
    [InlineData("Opposition", 2)]
    [InlineData("Opposition", 4)]
    [InlineData("Diversionary Tactics", 2)]
    [InlineData("Diversionary Tactics", 4)]
    public void CreaturesThatCanFight_AreTappedToTapAnother_OnlyBeforeTheyUntap(string name, int seats)
    {
        using var game = Seats(seats);
        var source = Put(game, name);
        game.Place(game.Bob, "Hill Giant");
        for (var i = 0; i < 2; i++) Put(game, "Grizzly Bears").ClearSummoningSickness();

        Proposes(game, source).Should().BeFalse("they would neither attack nor block");
        game.SetTurn(game.Players[^1], StepStateType.End);
        Proposes(game, source).Should().BeTrue("they untap first (CR 502.3)");
        game.SetTurn(game.Alice);
        for (var i = 0; i < 2; i++) game.Enter(game.Alice, "Grizzly Bears");
        Proposes(game, source).Should().BeTrue("two that just arrived cannot attack");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void FiveMerfolkAreTappedForCounters_BeforeTheyUntap(int seats)
    {
        using var game = Seats(seats);
        var kumena = Put(game, "Kumena, Tyrant of Orazca");
        for (var i = 0; i < 4; i++) Put(game, "Merfolk of the Pearl Trident").ClearSummoningSickness();
        kumena.ClearSummoningSickness();
        bool Counters() => ObjectCostActivationPolicy.WorthActivating(kumena.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Definition is Majik.Core.Definitions.ActivatedAbilityDef { Effect: Majik.Core.Definitions.EffectDef.PutCounters }),
            game.Alice, game.Context(game.Alice));

        Counters().Should().BeFalse("nobody would be left to block");
        game.SetTurn(game.Players[^1], StepStateType.End);
        Counters().Should().BeTrue();
    }
}

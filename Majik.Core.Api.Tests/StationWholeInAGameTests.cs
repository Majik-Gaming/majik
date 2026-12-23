using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.184 and 721 played together: the station ability puts on the charge counters that turn on what stands under
/// the station symbols. The ship is a test definition: station, 2+ "Other creatures you control get +1/+1", 5+ flying
/// and a 4/4 creature.
/// </summary>
public sealed class StationWholeInAGameTests
{
    private static CardDefinition Ship() => CardDefinition.Artifact("Station Whole Fixture", "{2}")
        .WithSubtypes(CardSubtype.Spacecraft)
        .WithStation()
        .WithStationSymbol(2, null, new AbilityDef.Static(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other),
            new LayerPart.PtModify(PtFormula.Of(1, 1)))))
        .WithStationSymbol(5, new StationCreature(4, 4), new AbilityDef.Keyword("Flying"))
        .Build();

    // The first Hill Giant puts 3 counters on; the 2+ symbol then makes the second a 4/4, which puts on 4 more.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Rule702_184a_AShipStationedTwiceAttacksAsACreature(int seats)
    {
        var alice = new Seat(Battlefield: ["Hill Giant", "Hill Giant"]);
        var table = seats == 2
            ? LiveTable.Create(alice, new Seat())
            : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        using var live = table.Facade;
        var ship = (Permanent)DefinitionBuild.Build(Ship(), table.Alice);
        table.PlaceBuilt(table.Alice, ship);
        table.Attack.Add(ship.InstanceId);
        table.ChoiceAnswer = prompt => new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.Candidates!.First().InstanceId]);
        var counts = new List<int>();

        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn || live.CurrentPhase != StateMachine.StepStateType.PreCombatMain
                || table.StackCount > 0 || live.LiveStack.BeingCast.Count > 0) return null;
            var now = ship.Counters.Count(CounterType.Charge);
            if (counts.LastOrDefault(-1) != now) counts.Add(now);
            var station = prompt.LegalActions?.ActivatableAbilities.FirstOrDefault(a => a.PermanentInstanceId == ship.InstanceId);
            return station is null ? null : new ActivateAbilityCommand(ship.InstanceId, station.AbilityId);
        });

        table.Problems.Should().BeEmpty();
        counts.Should().Equal(0, 3, 7);
        live.Seats.Sum(seat => seat.LifeTotal).Should().Be(20 * seats - 4, "the 4/4 ship hit one opponent");
    }

    [Fact]
    public void Rule707_2_ACopyHasStationAndAShipThatLostItsAbilitiesDoesNot()
    {
        using var game = new TestGame();
        var ship = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(Ship(), game.Alice));
        ship.Counters.Add(CounterType.Charge, 5);
        var copy = (Permanent)game.Place(game.Bob, "Mox Sapphire");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, ship);

        copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        copy.IsEffectivelyCreature().Should().BeFalse("counters are not copied");

        var silencer = (Permanent)game.Place(game.Bob, "Mox Ruby");
        game.Services.Effects.Register(AbilityEffects.PermanentsLoseAll(silencer, ObjectFilter.Is(CardType.Creature)));

        ship.Abilities.OfType<ActivatedAbility>().Should().BeEmpty();
        ship.IsEffectivelyCreature().Should().BeTrue("the creature part starts in layer 4 (CR 613.6)");
        copy.Abilities.OfType<ActivatedAbility>().Should().ContainSingle();
        LayerShadow.Compare(game.Game).Should().BeEmpty();
    }
}

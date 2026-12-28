using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FarragutInAGameTests
{
    private const string Farragut = "U.S.S. Farragut, Bold Explorer";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Farragut, 1)]
    [Validates(Farragut, 2)]
    [Validates(Farragut, 3)]
    public async Task TheWholeShipStationsWithAnEntrantAndLandfallWorksBelowAndAboveSeven(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var ship = (Permanent)game.Place(you, Farragut, ZoneType.Hand);
        game.AddMana(you, "6");
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();

        var giant = (Permanent)game.Place(you, "Hill Giant");
        await StationWith(giant);
        giant.Untap();
        await StationWith(giant);
        Assert.Equal(6, ship.Counters.Count(CounterType.Charge));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.False(ship.HasEffectiveKeyword("Flying"));

        var elf = (Permanent)game.Place(you, "Llanowar Elves", ZoneType.Hand);
        var land = game.Place(you, "Forest", ZoneType.Hand);
        game.Script(you).QueueFromHand(elf);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        Assert.True(elf.IsPresentOnBattlefield);
        Assert.True(elf.HasEffectiveKeyword("Haste"));

        await StationWith(elf);
        Assert.True(elf.IsTapped);
        Assert.Equal(7, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((4, 4), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));
        var firstDraw = you.Zones.Library.CardsView[0];
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(elf, you.Zones.Library.CardsView[^1]);
        Assert.Equal(ZoneType.Hand, firstDraw.Zone);

        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        var bear = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var secondDraw = you.Zones.Library.CardsView[0];
        game.Script(you).QueueFromHand(bear);
        await game.EnterAsync(you, "Plains");
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Same(bear, you.Zones.Library.CardsView[^1]);
        Assert.Equal(ZoneType.Hand, secondDraw.Zone);
        Assert.Equal(7, ship.Counters.Count(CounterType.Charge));

        async Task StationWith(Permanent pilot)
        {
            var ability = Assert.Single(ship.Abilities.OfType<ActivatedAbility>(),
                candidate => candidate.Definition is Definitions.ActivatedAbilityDef frame && Station.Is(frame));
            Assert.True(await game.ActivateAsync(you, ability));
            await game.ResolveAsync();
            Assert.True(pilot.IsTapped);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheEntrantCanAttackInTheTurnWhenFarragutPutsItIn(int seats)
    {
        Assert.Null(CardImplementation.RefusalOf(Farragut));
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, Farragut);
        var land = game.Place(you, "Forest", ZoneType.Hand);
        var bear = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(land));
        game.Script(you).QueueFromHand(bear);
        game.Script(you).QueueAttackers(new CombatPlan([new(bear, game.Bob)]));

        await game.RunTurnAsync(you);

        Assert.Same(bear, Assert.Single(attacks).Attacker);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Same(bear, you.Zones.Library.CardsView[^1]);
    }
}

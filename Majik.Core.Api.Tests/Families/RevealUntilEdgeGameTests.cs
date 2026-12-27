using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What "land" and "nonland" mean in a library (CR 712.6a), and what may happen to the land that is found
/// (CR 101.2, 603.3, 614.1c) while the other revealed cards still go to the bottom once.</summary>
public sealed class RevealUntilEdgeGameTests
{
    private static TestGame Table(int seats, params string[] deck) =>
        new(new(Deck: deck), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null, playersGame: true);

    // The turn draws the top card, then The Regalia attacks the last player.
    private static async Task Attack(TestGame game, Player you, Permanent? regalia = null)
    {
        var source = regalia ?? (Permanent)game.Place(you, "The Regalia");
        var pilot = (Permanent)game.Place(you, "Llanowar Elves");
        var script = game.Script(you);
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            var crew = source.Abilities.OfType<ActivatedAbility>().Single(a => a.Label == "Crew 1");
            script.QueueChoice(_ => [pilot]);
            return new PriorityAction.ActivateAbility(crew, []);
        });
        script.QueueAttackers(new CombatPlan([new(source, game.Players.Last(p => p != you))]));
        await game.RunTurnAsync(you);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    public async Task HarvestReadsTheFrontFaceAndALandCreatureIsALand(int seats, int mode)
    {
        using var game = Table(seats, "Shatterskull Smashing", "Dryad Arbor", "Hill Giant", "Island");
        var you = game.Alice;
        var lib = you.Zones.Library.CardsView.ToArray();
        game.Script(you).QueueMode(mode);
        var reveals = game.Record<CardRevealedEvent>();
        await ScenarioKit.Cast(game, you, "Abundant Harvest", "G");
        await game.ResolveAsync();
        Assert.Same(lib[mode == 0 ? 1 : 0], Assert.Single(you.Zones.Hand.CardsView));
        Assert.Equal(mode == 0 ? 2 : 1, reveals.Count);
        Assert.Equal(3, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HuntGoesPastALandCreatureAndStopsAtAModalFront(int seats)
    {
        using var game = Table(seats, "Dryad Arbor", "Island", "Shatterskull Smashing", "Hill Giant");
        var you = game.Alice;
        var lib = you.Zones.Library.CardsView.ToArray();
        await ScenarioKit.Cast(game, you, "Treasure Hunt", "1U");
        await game.ResolveAsync();
        Assert.Equal(lib[..3], you.Zones.Hand.CardsView);
        Assert.Same(lib[3], Assert.Single(you.Zones.Library.CardsView));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandfallDrawAfterTheRevealTakesTheNextCardAndTheRestIsBottomedOnce(int seats)
    {
        using var game = Table(seats, "Swamp", "Hill Giant", "Grizzly Bears", "Forest", "Lightning Bolt", "Shock");
        var you = game.Alice;
        game.Place(you, "Tatyova, Benthic Druid");
        var lib = you.Zones.Library.CardsView.ToArray();   // [0] is the turn's draw
        await Attack(game, you);
        Assert.Equal(ZoneType.Battlefield, lib[3].Zone);
        Assert.Equal(ZoneType.Hand, lib[4].Zone);
        Assert.Same(lib[5], you.Zones.Library.CardsView[0]);
        Assert.Equal(new[] { lib[1], lib[2] }.Select(c => c.InstanceId).Order(), you.Zones.Library.CardsView.Skip(1).Select(c => c.InstanceId).Order());
        Assert.Equal(21, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandThatMayBePaidForStillEntersTapped(int seats)
    {
        using var game = Table(seats, "Swamp", "Hill Giant", "Steam Vents", "Shock");
        var you = game.Alice;
        var lib = you.Zones.Library.CardsView.ToArray();
        game.Script(you).QueueYesNo(true);
        await Attack(game, you);
        Assert.Equal(18, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, lib[2].Zone);
        Assert.True(((Permanent)lib[2]).IsTapped);
        Assert.Equal<ICard>([lib[3], lib[1]], you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ALandThatCannotEnterStaysWhereItIsAndIsNotReplacedByAnother(int seats)
    {
        using var game = Table(seats, "Swamp", "Hill Giant", "Dryad Arbor", "Shock", "Forest");
        var you = game.Alice;
        game.Place(game.Bob, "Grafdigger's Cage");
        var lib = you.Zones.Library.CardsView.ToArray();
        await Attack(game, you);
        Assert.Equal<ICard>([lib[2], lib[3], lib[4], lib[1]], you.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenRegaliaRevealsItsControllersLibrary(int seats)
    {
        using var game = Table(seats, "Swamp", "Hill Giant", "Forest", "Shock", "Island", "Grizzly Bears");
        var you = game.Alice;
        var stolen = ScenarioKit.Steal(game, game.Bob, you, "The Regalia");
        var lib = you.Zones.Library.CardsView.ToArray();
        await Attack(game, you, stolen);
        Assert.Same(you, lib[2].Controller);
        Assert.True(((Permanent)lib[2]).IsTapped);
        Assert.Equal<ICard>([lib[3], lib[4], lib[5], lib[1]], you.Zones.Library.CardsView);
    }
}

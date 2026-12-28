using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DevotionGodsInAGameTests
{
    private const string Heliod = "Heliod, Sun-Crowned";
    private const string Klothys = "Klothys, God of Destiny";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeliodWorksAsAnEnchantmentAndTracksTheLastPip(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var heliod = (Permanent)game.Place(you, Heliod);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        var enchantment = (Permanent)game.Place(you, "Glorious Anthem");
        game.Place(you, "Elite Vanguard");

        Assert.True(CurrentCharacteristics.HasType(heliod, CardType.Enchantment));
        Assert.False(heliod.IsEffectivelyCreature());
        Assert.DoesNotContain(CardSubtype.God, heliod.GetEffectiveSubtypes());
        Assert.True(heliod.HasEffectiveKeyword("Indestructible"));

        var activation = Assert.Single(heliod.Abilities.OfType<ActivatedAbility>());
        game.AddMana(you, "{1}{W}");
        Assert.True(await game.ActivateAsync(you, activation, target));
        await game.ResolveAsync();
        Assert.True(target.HasEffectiveKeyword("Lifelink"));

        game.Script(you).QueueTargets([heliod]);
        game.Script(you).QueueTargets([enchantment]);
        LifeGainEventGame.Gain(game, you, 1);
        LifeGainEventGame.Gain(game, you, 2);
        await game.ResolveAsync();
        Assert.Equal(1, heliod.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, enchantment.Counters.Count(CounterType.PlusOnePlusOne));

        var pip = (Permanent)game.Enter(you, "Elite Vanguard");
        Assert.True(heliod.IsEffectivelyCreature());
        Assert.Contains(CardSubtype.God, heliod.GetEffectiveSubtypes());
        pip.ChangeController(game.Bob);
        Assert.False(heliod.IsEffectivelyCreature());
        pip.ChangeController(you);
        Assert.True(heliod.IsEffectivelyCreature());
        pip.SetPhasedStatus(new(you.Id));
        Assert.False(heliod.IsEffectivelyCreature());
        pip.SetPhasedStatus(null);
        Assert.True(heliod.IsEffectivelyCreature());
        game.Leave(pip, ZoneType.Exile);
        Assert.False(heliod.IsEffectivelyCreature());
        Assert.Equal(1, heliod.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [SecondEffectCase]
    public async Task KlothysReadsTheOriginalCard(int seats, bool land)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var klothys = (Permanent)game.Place(you, Klothys);
        var victim = game.Place(game.Bob, land ? "Great Furnace" : "Grizzly Bears", ZoneType.Graveyard);
        Assert.False(klothys.IsEffectivelyCreature());
        game.SetTurn(you);
        game.Script(you).QueueTargets([victim]);
        game.Script(you).QueueChoice(options => [Assert.Single(options, option => Equals(option, ManaColor.Green))]);

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(ZoneType.Exile, victim.Zone);
        Assert.Equal(land ? 20 : 22, you.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(land ? 20 : 18, opponent.LifeTotal));
        Assert.Equal(0, you.ManaPool.Red);
        Assert.Equal(land ? 1 : 0, you.ManaPool.Green);

        var afterCombat = game.Place(game.Bob, "Forest", ZoneType.Graveyard);
        game.Script(you).QueueTargets([afterCombat]);
        await game.BeginStepAsync(StepStateType.PostCombatMain);
        Assert.Equal(ZoneType.Graveyard, afterCombat.Zone);
    }

    [Fact]
    public async Task KlothysDealsDamageOnlyToOpponentsStillInTheGame()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        var carol = game.Carol;
        var dave = game.Players[3];
        game.SetTurn(you);
        game.Place(you, Klothys);
        var victim = game.Place(game.Bob, "Sol Ring", ZoneType.Graveyard);
        game.Script(you).QueueTargets([victim]);
        game.Game.Leave(carol, LeaveReason.Conceded);

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(ZoneType.Exile, victim.Zone);
        Assert.Equal(22, you.LifeTotal);
        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal(20, carol.LifeTotal);
        Assert.Equal(18, dave.LifeTotal);
    }

    [Theory]
    [InlineData(2, "Great Furnace")]
    [InlineData(4, "Sol Ring")]
    public async Task KlothysDoesNothingWhenHisOnlyTargetLeaves(int seats, string targetName)
    {
        var alice = new Seat(Battlefield: [Klothys], Library: ["Forest", "Forest", "Forest"]);
        var bob = new Seat(Hand: ["Cling to Dust"], Battlefield: ["Swamp"], Graveyard: [targetName]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new(), new());
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var victim = table.In(table.Bob, ZoneType.Graveyard, targetName);
        table.PreferTargets.Add(victim.InstanceId);
        var removal = table.In(table.Bob, ZoneType.Hand, "Cling to Dust");
        var responded = false;

        await table.RunAsync(_ => null, prompt =>
        {
            if (responded || facade.LiveStack.Top is not TriggeredAbility { Source: ICard { Name: Klothys } }) return null;
            if (prompt.LegalActions?.CastableCardIds.Contains(removal.InstanceId) != true) return null;
            responded = true;
            return LiveTable.Cast(removal);
        });

        Assert.Empty(table.Problems);
        Assert.True(responded);
        Assert.Equal(ZoneType.Exile, victim.Zone);
        Assert.Equal(ZoneType.Graveyard, removal.Zone);
        Assert.All(facade.Seats, seat => Assert.Equal(20, seat.LifeTotal));
        Assert.Equal(0, table.Alice.ManaPool.Total);
    }
}

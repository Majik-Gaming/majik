using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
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
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [SecondEffectCase]
    public async Task KlothysReadsTheOriginalCardAndChecksThatItsTargetIsLegal(int seats, bool land, bool removeTarget)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var klothys = (Permanent)game.Place(you, Klothys);
        var victim = game.Place(game.Bob, land ? "Great Furnace" : removeTarget ? "Sol Ring" : "Grizzly Bears", ZoneType.Graveyard);
        Assert.False(klothys.IsEffectivelyCreature());
        game.SetTurn(you);
        game.Script(you).QueueTargets([victim]);
        game.Script(you).QueueChoice(options => [Assert.Single(options, option => Equals(option, ManaColor.Green))]);
        if (removeTarget)
        {
            var removal = game.Place(game.Bob, "Cling to Dust", ZoneType.Hand);
            game.AddMana(game.Bob, "{B}");
            game.Script(game.Bob).QueueTargets([victim]);
            game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain,
                _ => new PriorityAction.CastSpell(removal, [victim]));
        }

        await game.BeginStepAsync(StepStateType.PreCombatMain);

        Assert.Equal(ZoneType.Exile, victim.Zone);
        Assert.Equal(land || removeTarget ? 20 : 22, you.LifeTotal);
        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(land || removeTarget ? 20 : 18, opponent.LifeTotal));
        Assert.Equal(0, you.ManaPool.Red);
        Assert.Equal(land && !removeTarget ? 1 : 0, you.ManaPool.Green);
    }
}

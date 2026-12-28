using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class HandEntryHasteInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNewPermanentCanAttackInTheSameTurn(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        PlaceWatcher(game, Haste);
        var land = game.Place(you, "Forest", ZoneType.Hand);
        var attacker = (Permanent)game.Place(you, "Grizzly Bears", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(land));
        game.Script(you).QueueFromHand(attacker);
        game.Script(you).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(you);

        Assert.Same(attacker, Assert.Single(attacks).Attacker);
        Assert.Equal(18, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEntryCanBeTappedAndCarryCountersBeforeItGainsHaste(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var put = Assert.IsType<EffectDef.MayPutFromHand>(HandEntryEffectFamily.Read(SliceInfo.Lower(Entry + " tapped" + Haste)))
            with { AdditionalCounters = Seq.Of(new EntryCounterDef(CounterType.PlusOnePlusOne, QuantityDef.Of(2))) };
        var ability = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}")), default, put, TimingDef.AnyTime);
        var definition = CardDefinition.Artifact("Counter and Haste Fixture", "{1}").WithAbility(ability).Build();
        var source = game.Place(you, DefinitionBuild.Build(definition, you));
        var chosen = (Permanent)game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        (int, bool, bool)? onArrival = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == chosen && move.ToZone == ZoneType.Battlefield)
                onArrival = (chosen.Counters.Count(CounterType.PlusOnePlusOne), chosen.IsTapped, chosen.HasEffectiveKeyword("Haste"));
        });
        game.Script(you).QueueFromHand(chosen);
        game.AddMana(you, "1");
        Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));

        await game.ResolveAsync();

        Assert.Equal((2, true, false), onArrival);
        Assert.True(chosen.IsPresentOnBattlefield);
        Assert.True(chosen.HasEffectiveKeyword("Haste"));
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class IndependentBaseSizeInAGameTests
{
    // CR 608.2d: both players know the target before the decision of which characteristic to set.
    [Theory]
    [InlineData(2, true)]
    [InlineData(4, false)]
    public async Task TheControllerChoosesOneBaseValueOnResolution(int seats, bool power)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var you = game.Alice;
        var foe = game.Players.Last();
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, "Vhati il-Dal");
        source.ClearSummoningSickness();
        var affected = (Permanent)game.Place(foe, "Air Elemental");
        game.Services.Effects.Register(PtEffects.BecomesPt(affected, 2, 4));
        affected.Counters.Add(CounterType.PlusOnePlusOne);
        Assert.True(await game.ActivateAsync(you, source.Abilities.OfType<ActivatedAbility>().Single(), affected));
        Assert.Equal((3, 5), (affected.GetEffectivePower(), affected.GetEffectiveToughness()));
        game.Script(you).QueueMode(power ? 0 : 1);
        await game.ResolveAsync();
        Assert.Equal(power ? (2, 5) : (3, 2), (affected.GetEffectivePower(), affected.GetEffectiveToughness()));
    }

    // CR 613.4b–d: a one-value setter leaves the other base value alone.
    [Fact]
    public async Task IslandOfWakWakSetsOnlyPowerBeforeCountersPumpsAndSwitches()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var flyer = (Permanent)game.Place(game.Bob, "Air Elemental");
        game.Services.Effects.Register(PtEffects.BecomesPt(flyer, 3, 3));
        flyer.Counters.Add(CounterType.PlusOnePlusOne);

        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()),
            Seq.Of(TargetSpec.CreaturePermanent), new EffectDef.BecomeForm
            {
                Subject = new Affected.Target(0),
                Power = QuantityDef.Of(0),
                UntilEndOfTurn = true,
                SaysBaseSize = true,
            }, TimingDef.AnyTime);
        var land = game.Place(you, (Permanent)DefinitionBuild.Build(
            CardDefinition.Land("Island of Wak-Wak").WithAbility(frame).Build(), you));

        Assert.True(await game.ActivateAsync(you, land.Abilities.OfType<ActivatedAbility>().Single(), flyer));
        await game.ResolveAsync();
        Assert.Equal((1, 4), (flyer.GetEffectivePower(), flyer.GetEffectiveToughness()));

        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(flyer, 2, 3));
        Assert.Equal((3, 7), (flyer.GetEffectivePower(), flyer.GetEffectiveToughness()));
        game.Services.Effects.Register(PtEffects.AnimatedSwitchPt(flyer));
        Assert.Equal((7, 3), (flyer.GetEffectivePower(), flyer.GetEffectiveToughness()));
        game.Services.Effects.Register(PtEffects.BecomesPtUntilEndOfTurn(flyer, 4, 5));
        Assert.Equal((9, 7), (flyer.GetEffectivePower(), flyer.GetEffectiveToughness()));
    }

    // CR 608.2h: the target's power is read once, between the two pumps.
    [Fact]
    public async Task AChangedPowerIsCopiedAtResolutionAndDoesNotTrackTheTarget()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, "Riptide Mangler");
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(you, "1U");
        Assert.True(await game.ActivateAsync(you, source.Abilities.OfType<ActivatedAbility>().Single(), target));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 2, 1));
        await game.ResolveAsync();
        Assert.Equal(4, source.GetEffectivePower());
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 3, 1));
        Assert.Equal(7, target.GetEffectivePower());
        Assert.Equal(4, source.GetEffectivePower());
    }

    // CR 611.2c, 107.1b, 704.5f: the next activation includes the late creature and can set zero.
    [Fact]
    public async Task AGroupIsFixedOnResolutionEvenWhenTheNextActivationSetsZero()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, "Mirror Entity");
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        game.AddMana(you, "5");
        game.Script(you).QueueX(5);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Equal(5, target.GetEffectivePower());
        Assert.Contains(CardSubtype.Lizard, target.GetEffectiveSubtypes());
        var late = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
        Assert.Equal(2, late.GetEffectivePower());
        Assert.DoesNotContain(CardSubtype.Lizard, late.GetEffectiveSubtypes());
        game.Script(you).QueueX(0);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, target.Zone);
        Assert.Equal(ZoneType.Graveyard, late.Zone);
    }
}

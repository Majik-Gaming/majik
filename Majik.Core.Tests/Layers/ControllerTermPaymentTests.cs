using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>"An opponent controls" and "you don't control" read the same characteristic of the object asked about, its
/// controller (CR 109.5), so a payment doubts neither for a permanent whose controller it knows.</summary>
public sealed class ControllerTermPaymentTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnePermanentsUncertainControllerLeavesTheOthersKnown(bool opponents)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Darksteel Ingot");
        var known = (Permanent)game.Place(game.Bob, "Hill Giant");
        var doubted = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var controller = opponents ? ObjectFilter.AnOpponentControls : ObjectFilter.OpponentControls;
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & controller),
                new LayerPart.PtModify(PtFormula.Of(-1, -1))), Layer.PT_Modify, source));
        var opaque = new ManaCharacteristics.Effect(Selector.Source, doubted.Ref, game.Bob.Ref, [doubted.Ref],
            Sublayer.Control, CharacteristicSet.Controller, CharacteristicSet.None, Opaque: true);

        var payment = new ManaCharacteristics(LegacyBoard.Capture(game.Game), Sublayer.PtSwitch, [opaque]);

        Assert.True(payment.IsKnown(known.Ref, CharacteristicSet.Power));
        Assert.False(payment.IsKnown(doubted.Ref, CharacteristicSet.Power));
    }

    /// <summary>CR 611.3a: who controls a permanent is no tap, counter or spell, so none of those makes a grant look again.</summary>
    [Fact]
    public void NoControllerTermMakesAGrantReadOtherChanges()
    {
        foreach (var controller in new[] { ObjectFilter.YouControl, ObjectFilter.OpponentControls, ObjectFilter.AnOpponentControls })
            Assert.Equal(GrantMutation.None,
                AbilityGrant.ReadsSelector(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & controller)));
    }
}

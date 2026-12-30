using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StaticBearerThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Black Scarab", 3, OpponentWordings.AnOpponent, ManaColor.Black)]
    [ThreeSeatCase("Blue Scarab", 3, OpponentWordings.AnOpponent, ManaColor.Blue)]
    [ThreeSeatCase("Green Scarab", 3, OpponentWordings.AnOpponent, ManaColor.Green)]
    [ThreeSeatCase("Red Scarab", 3, OpponentWordings.AnOpponent, ManaColor.Red)]
    [ThreeSeatCase("White Scarab", 3, OpponentWordings.AnOpponent, ManaColor.White)]
    public void AThirdSeatsPermanentCountsAsAnOpponentsUntilThatSeatTakesTheAura(string name, ManaColor color)
    {
        using var game = new TestGame(carol: new());
        var host = game.Place(game.Bob, new Creature("Bearer", "{1}", 3, 5));
        var witness = game.Place(game.Alice, new Creature("Witness", "{1}", 1, 1));
        var aura = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        using var scope = game.Game.EnterScope();
        var service = game.Services.Effects;
        service.Register(ColorEffects.SetColors(witness, Selector.Source, [color]));
        game.Services.Zones.MoveCard(aura, ZoneType.Hand, ZoneType.Battlefield, game.Alice, auraEntry: AuraEntry.AttachedTo(host));
        Assert.Equal(3, host.GetEffectivePower());

        service.Register(ControlEffects.Gain(witness, game.Carol));
        Assert.Equal(5, host.GetEffectivePower());
        service.Register(ControlEffects.Gain(aura, game.Carol));
        Assert.Same(host, aura.AttachedTo);
        Assert.Equal(3, host.GetEffectivePower());
    }
}

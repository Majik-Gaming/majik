using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ControlledSubtypePresenceReductionInAGameTests
{
    private const string Shell = "Saved by the Shell";

    [Fact]
    public async Task TheDiscountedRiderRequiresATurtleControlledByTheCaster()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var turtle = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.Services.Effects.Register(TypeEffects.AddSubtype(turtle, CardSubtype.Turtle));
        var spell = game.Place(game.Alice, Shell, ZoneType.Hand);
        string Price() => Assert.Single(CastOptions.Candidates(game.Alice, game.Context()),
            option => ReferenceEquals(option.Card, spell) && option.Kind == CastOptions.NormalKind).ManaCost.ToBraceString();

        Assert.Equal("{1}{G}", Price());
        game.AddMana(game.Alice, "G");
        Assert.False(await game.CastAsync(game.Alice, spell, target));
        game.Services.Effects.Register(ControlEffects.Gain(turtle, game.Alice));
        Assert.Equal("{G}", Price());
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }
}

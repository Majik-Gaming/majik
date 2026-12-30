using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class NamedLandEntryTriggersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FieldOfTheDead_SeesItsOwnEntryEvenIfItHasLostTheLandType(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes", "Darksteel Citadel" })
            game.Place(game.Alice, land);

        var field = (Permanent)game.Place(game.Alice, "Field of the Dead", ZoneType.Hand);
        var source = (Permanent)game.Place(game.Bob, "Sol Ring");
        game.Services.Effects.Register(new DefinedStaticEffect(
            ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Named("Field of the Dead")),
                new LayerPart.Type(TypeChange.Remove(types: [CardType.Land]))),
            Layer.Type, source));
        game.MoveOntoBattlefield(game.Alice, field);
        Assert.False(CurrentCharacteristics.HasType(field, CardType.Land));
        await game.ResolveAsync();

        Assert.Single(game.Alice.Zones.Battlefield.GetCards(), card => card is Permanent { IsToken: true, Name: "Zombie Token" });
    }
}

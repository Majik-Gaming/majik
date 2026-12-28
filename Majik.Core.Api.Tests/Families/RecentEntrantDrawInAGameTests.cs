using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(RecentEntrantDrawActivationFamily.FamilyName)]
public sealed class RecentEntrantDrawInAGameTests
{
    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Play(name, 2);
        await Play(name, 4);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task RecentNontokenPermanentsCountForTheirCurrentController(int seats) => Play("Spock, Voice of Reason", seats);

    private static async Task Play(string name, int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = game.Place(you, EnteredThisTurnInAGameTests.Build(game, name));
        var ability = Assert.Single(source.Abilities.OfType<IActivatedAbility>());
        game.Place(you, "Hill Giant");
        var stolen = (Permanent)await game.EnterAsync(foe, "Grizzly Bears");
        var land = await game.EnterAsync(you, "Forest");
        var departed = (Permanent)await game.EnterAsync(you, "Air Elemental");
        var gifted = (Permanent)await game.EnterAsync(you, "Mind Stone");
        TokenFactory.CreateCopies(stolen, you, 1, game.Services.Zones);
        for (var i = 0; i < 5; i++) game.Place(you, "Forest", ZoneType.Library);
        game.AddMana(you, "2");

        Assert.True(await game.ActivateAsync(you, ability));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, you));
        game.Services.Effects.Register(ControlEffects.Gain(gifted, foe));
        game.Leave(departed, ZoneType.Exile);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(2, you.Zones.Hand.Count);
        Assert.Empty(foe.Zones.Hand.CardsView);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }
}

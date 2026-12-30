using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class LandEntryConditionsInAGameTests
{
    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(2, 3, false)]
    [InlineData(4, 2, true)]
    [InlineData(4, 3, false)]
    public async Task GingerbreadCabin_CountsOnlyOtherForests(int seats, int forests, bool tapped)
    {
        const string name = "Gingerbread Cabin";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.GenerateReplacing(row).Card);
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, Majik.Core.Definitions.CardDefinition>
        {
            [name] = generated.Definition,
        });
        game.Place(game.Bob, "Forest");
        game.Place(game.Alice, "Wastes");
        for (var i = 0; i < forests; i++)
            game.Place(game.Alice, i == 0 ? "Temple Garden" : "Forest");

        var cabin = (Permanent)game.Enter(game.Alice, name);
        Assert.Equal(tapped, cabin.IsTapped);
        Assert.True(cabin.HasSubtype(CardSubtype.Forest));
        Assert.False(cabin.HasSupertype(CardSupertype.Basic));
        Assert.Equal(1, Assert.Single(cabin.Abilities.OfType<ManaAbility>()).ManaGenerated.Green);
        Assert.Empty(Assert.Single(cabin.Abilities.OfType<TriggeredAbility>()).TargetRequests);
        Assert.Equal(tapped ? 0 : 1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();
        Assert.Equal(tapped ? 0 : 1, game.Alice.Zones.Battlefield.GetCards().Count(card => card is Permanent { IsToken: true, Name: "Food Token" }));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task GingerbreadCabin_UsesTheCommittedTapState(int seats, bool entersTapped)
    {
        using var table = TestGame.AtLeastSeats(seats);
        const string name = "Gingerbread Cabin";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.GenerateReplacing(row).Card);
        using var game = new TestGame(definitions: new Dictionary<string, Majik.Core.Definitions.CardDefinition>
        {
            [name] = generated.Definition,
        });
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest");
        var cabin = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var context = ResolutionContext.For(game.Alice, null, null, chosenTargets: null);
        await ZoneService.PutOntoBattlefieldAsync(
            [new ZoneMove(cabin, ZoneType.Battlefield, game.Alice, EntersTapped: entersTapped)],
            context, game.Services.Zones);
        Assert.Equal(entersTapped, cabin.IsTapped);
        if (entersTapped) cabin.Untap();
        else cabin.Tap();
        await game.ResolveAsync();
        Assert.Equal(entersTapped ? 0 : 1, game.Alice.Zones.Battlefield.GetCards()
            .Count(card => card is Permanent { IsToken: true, Name: "Food Token" }));
    }
}

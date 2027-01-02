using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReturnTargetsAndGroupsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ScapegoatStillPaysItsSacrificeWithNoTargets(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var scapegoat = PlaceSpell(game, "Scapegoat");
        var sacrifice = ScenarioKit.SupplyPrintedCastCosts(game, you, EmbeddedCardRepository.Shared.GetByName("Scapegoat")!);
        Assert.NotNull(sacrifice);
        var spare = game.Place(you, "Grizzly Bears");
        game.AddMana(you, "W");
        game.Script(you).QueueTargets([]);

        Assert.True(await game.CastAsync(you, scapegoat));
        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(ZoneType.Graveyard, sacrifice.Zone);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, spare.Zone);
        Assert.Equal(ZoneType.Graveyard, scapegoat.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GeyserReturnsTheSurvivingTargetToItsOwner(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var owner = game.Players[^1];
        var spell = PlaceSpell(game, "Quicksilver Geyser");
        var stolen = (Permanent)game.Place(owner, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, you));
        var gone = game.Place(owner, "Darksteel Relic");
        var land = game.Place(owner, "Forest");
        game.AddMana(you, "UCCCC");
        game.Script(you).QueueTargets([stolen, gone]);

        Assert.True(await game.CastAsync(you, spell));
        var request = Assert.Single(game.Script(you).TargetRequestsSeen);
        Assert.Equal(0, request.MinTargets);
        Assert.Equal(2, request.MaxTargets);
        Assert.DoesNotContain(land, request.LegalCandidates);

        game.Leave(gone, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Contains(stolen, owner.Zones.Hand.GetCards());
        Assert.Equal(ZoneType.Exile, gone.Zone);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    private static TestGame Table(int seats)
    {
        var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Alice);
        return game;
    }

    private static ICard PlaceSpell(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var made = DefinitionGenerator.Generate(row);
        Assert.True(made.Card is not null, $"{name} must be read: {string.Join("; ", made.Refusals)}");
        return game.Place(game.Alice, DefinitionBuild.Build(made.Card!.Definition, game.Alice), ZoneType.Hand);
    }
}

using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapGroupResolutionInAGameTests
{
    [Theory]
    [InlineData("normal")]
    [InlineData("hexproof")]
    [InlineData("concedes")]
    public async Task OnlyTheChosenOpponentsGroupCanBeTapped(string change)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var target = game.Carol;
        var changed = (Permanent)game.Place(target, "Grizzly Bears");
        var untouched = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var entersLater = (Permanent)game.Place(game.Alice, "Gladecover Scout");
        var spell = Spell(game, "Tap all creatures target opponent controls.");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        if (change == "hexproof") game.Place(target, "Leyline of Sanctity");
        else if (change == "concedes") _ = game.Game.ConcedeWhenNextChecked(target);
        else using (game.Game.EnterScope()) entersLater.ChangeController(target);
        var events = game.Record<PermanentTappedEvent>();
        await game.ResolveAsync();

        Assert.False(untouched.IsTapped);
        Assert.Equal(change == "normal", changed.IsTapped);
        Assert.Equal(change == "normal", entersLater.IsTapped);
        Assert.Equal(change == "normal" ? 2 : 0, events.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task PublishesExactlyOneEventPerPermanentChanged(int size)
    {
        using var game = new TestGame();
        var board = Enumerable.Range(0, size).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var spell = Spell(game, "Tap all creatures your opponents control.");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell));
        var events = game.Record<PermanentTappedEvent>();
        await game.ResolveAsync();
        Assert.Equal(size, events.Count);
        Assert.All(board, permanent => Assert.True(permanent.IsTapped));
    }

    [Fact]
    public async Task APhasedCreatureKeepsItsIdentityAndIsNotInTheGroup()
    {
        using var game = new TestGame();
        var phased = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Bob, "Runeclaw Bear");
        var identity = phased.Ref;
        var spell = Spell(game, "Tap all creatures your opponents control.");
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell));
        using (game.Game.EnterScope()) PhaseGroups.Apply([phased], []);
        var taps = game.Record<PermanentTappedEvent>();
        await game.ResolveAsync();
        using (game.Game.EnterScope()) PhaseGroups.Apply([], [phased]);

        Assert.Equal(identity, phased.Ref);
        Assert.False(phased.IsTapped);
        Assert.Same(other, Assert.Single(taps).Permanent);
    }

    private static Card Spell(TestGame game, string text)
    {
        var row = new CardEntity { Name = "Tap Fixture", TypeLine = "Instant", ManaCost = "{U}", Layout = "normal", OracleText = text };
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        var definition = result.Card!.Definition;
        return (Card)game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Hand);
    }
}

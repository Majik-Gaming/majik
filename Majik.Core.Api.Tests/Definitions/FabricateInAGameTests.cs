using FluentAssertions;
using Majik.Core.Events;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.GeneratedDefinitions;

public sealed class FabricateInAGameTests
{
    [Theory]
    [InlineData(2, true, true)]
    [InlineData(2, true, false)]
    [InlineData(2, false, false)]
    [InlineData(4, true, true)]
    [InlineData(4, true, false)]
    [InlineData(4, false, false)]
    public async Task ArtifactSearchOnlyRevealsTheChosenCardAndAlwaysShuffles(int seats, bool hasArtifact, bool finds)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Fabricate", ZoneType.Hand);
        var artifact = game.Place(game.Alice, "Sphere of the Suns", hasArtifact ? ZoneType.Library : ZoneType.Graveyard);
        var other = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        await game.EnterAsync(game.Bob, "Thalia, Guardian of Thraben");
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        if (hasArtifact)
            game.Script(game.Alice).QueueLibraryPick(candidates =>
            {
                candidates.Should().Equal(artifact);
                return finds ? artifact : null;
            });
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3U");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("Thalia increases the noncreature spell's cost");
        await game.ResolveAsync();

        // CR 701.23b, 701.24a. A failed search still shuffles; only a chosen artifact is made public.
        game.Alice.Zones.Hand.GetCards().Should().Equal(finds ? [artifact] : []);
        other.Zone.Should().Be(ZoneType.Library);
        if (finds)
            reveals.Should().ContainSingle().Which.Should().Match<CardRevealedEvent>(e =>
                e.Card == artifact && e.From == ZoneType.Library && e.Viewers == null);
        else
            reveals.Should().BeEmpty();
        shuffles.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopySearchesItsControllersLibrary(int seats)
    {
        using var minimum = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Fabricate", ZoneType.Hand);
        var originalPick = game.Place(game.Alice, "Sphere of the Suns", ZoneType.Library);
        var copyPick = game.Place(game.Bob, "Mind Stone", ZoneType.Library);
        var reveals = game.Record<CardRevealedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2U");

        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();

        reveals.Select(e => (e.Player, e.Card)).Should().Equal((game.Bob, copyPick), (game.Alice, originalPick));
        shuffles.Select(e => e.Player).Should().Equal(game.Bob, game.Alice);
        game.Bob.Zones.Hand.GetCards().Should().Equal(copyPick);
        game.Alice.Zones.Hand.GetCards().Should().Equal(originalPick);
    }
}

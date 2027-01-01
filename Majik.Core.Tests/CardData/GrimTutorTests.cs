using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Grim Tutor searches for a card without revealing it, then its controller loses three life (CR 701.23, 119.3).</summary>
public class GrimTutorTests
{
    [Fact]
    public void Identity_NameTypeAndManaCost()
    {
        var owner = new Player("A", 20);
        var card = NamedCardFactory.Create("Grim Tutor", owner);

        card.Name.Should().Be("Grim Tutor");
        card.ManaCost.Should().Be("{1}{B}{B}");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.Owner.Should().Be(owner);
        card.Controller.Should().Be(owner);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_GrimTutor()
    {
        var owner = new Player("A", 20);
        var card = NamedCardFactory.Create("Grim Tutor", owner);

        card.Should().BeOfType<Sorcery>();
        card.Name.Should().Be("Grim Tutor");
        card.ManaCost.Should().Be("{1}{B}{B}");
    }

    [Fact]
    public async Task Resolve_PicksAnyCard_PutsInHand_AndLoses3Life()
    {
        using var game = new TestGame();
        var caster = game.Alice;
        var forest = game.Place(caster, "Forest", ZoneType.Library);
        var bear = game.Place(caster, "Grizzly Bears", ZoneType.Library);
        var wrath = game.Place(caster, "Wrath of God", ZoneType.Library);
        game.Script(caster).QueueLibraryPick(cards =>
        {
            cards.Should().BeEquivalentTo(new[] { forest, bear, wrath });
            return forest;
        });

        await CastAsync(game, caster);

        caster.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(forest);
        caster.Zones.Library.GetCards().Should().BeEquivalentTo(new[] { bear, wrath });
        caster.LifeTotal.Should().Be(17);
        caster.LifeLostThisTurn.Should().Be(3);
    }

    [Fact]
    public async Task Resolve_EmptyLibrary_NoTutor_StillLoses3Life()
    {
        using var game = new TestGame();
        var caster = game.Alice;

        await CastAsync(game, caster);

        caster.Zones.Library.GetCards().Should().BeEmpty();
        caster.Zones.Hand.GetCards().Should().BeEmpty();
        caster.LifeTotal.Should().Be(17);
        caster.LifeLostThisTurn.Should().Be(3);
    }

    [Fact]
    public async Task Resolve_AgentDeclines_StillTakesOneAndLoses3Life()
    {
        // An unrestricted search must find a card if possible (CR 701.23d).
        using var game = new TestGame();
        var caster = game.Alice;
        var brainstorm = game.Place(caster, "Brainstorm", ZoneType.Library);
        game.Script(caster).QueueLibraryPick(_ => null);

        await CastAsync(game, caster);

        caster.Zones.Hand.GetCards().Should().ContainSingle().Which.Should().BeSameAs(brainstorm);
        caster.Zones.Library.GetCards().Should().BeEmpty();
        caster.LifeTotal.Should().Be(17);
        caster.LifeLostThisTurn.Should().Be(3);
    }

    private static async Task CastAsync(TestGame game, Player caster)
    {
        game.AddMana(caster, "BBB");
        Assert.True(await game.CastAsync(caster, game.Place(caster, "Grim Tutor", ZoneType.Hand)));
        await game.ResolveAsync();
    }
}

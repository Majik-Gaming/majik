using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public sealed class SourceBoundExileCastingTests
{
    [Trait("ReleaseCohortFiltered", "check")]
    [ReleaseCardTheory]
    [InlineData("Banishing Light", "2W")]
    [InlineData("Cast Out", "3W")]
    [InlineData("Leyline Binding", "5W")]
    [InlineData("Sheltered by Ghosts", "1W")]
    [InlineData("Glass Casket", "1W")]
    public async Task TheCastOffersOnlyLegalVictimsAndDepartureReturnsTheChosenCard(string name, string mana)
    {
        using var game = new TestGame();
        var yours = game.Place(game.Alice, "Grizzly Bears");
        var land = game.Place(game.Bob, "Forest");
        var rock = game.Place(game.Bob, "Sol Ring");
        var big = game.Place(game.Bob, "Craw Wurm");
        var lo = game.Place(game.Bob, "Grizzly Bears");
        var cap = game.Place(game.Bob, "Hill Giant");
        var exactlyThree = game.Place(game.Bob, "Man-o'-War");
        var source = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var victim = name == "Glass Casket" ? exactlyThree : lo;
        game.AddMana(game.Alice, mana);
        Assert.True(name == "Sheltered by Ghosts"
            ? await game.CastAsync(game.Alice, source, yours)
            : await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();

        var offered = game.Script(game.Alice).TargetRequestsSeen.Last().LegalCandidates;
        Assert.Contains(victim, offered);
        Assert.DoesNotContain(yours, offered);
        Assert.DoesNotContain(land, offered);
        if (name == "Glass Casket")
        {
            Assert.DoesNotContain(rock, offered);
            Assert.DoesNotContain(big, offered);
            Assert.DoesNotContain(cap, offered);
            Assert.Contains(lo, offered);
        }
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
        Assert.Same(game.Bob, victim.Controller);

        game.Leave(victim, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Fact]
    public async Task ACardThatLeavesExileRemainsGoneWhenBanishingLightLeaves()
    {
        using var game = new TestGame();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var source = game.Place(game.Alice, "Banishing Light", ZoneType.Hand);
        game.AddMana(game.Alice, "2W");
        Assert.True(await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Services.Zones.MoveCard(victim, ZoneType.Exile, ZoneType.Graveyard);
        game.Leave(source, ZoneType.Hand);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Fact]
    public async Task LeylineBindingCanBeCastOnTheOpponentsTurnForItsWhitePipAtFullDomain()
    {
        using var game = new TestGame();
        foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
            game.Place(game.Alice, land);
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var source = (Permanent)game.Place(game.Alice, "Leyline Binding", ZoneType.Hand);
        Assert.Contains(ManaColor.White, source.GetEffectiveColors());
        Assert.True(source.HasType(CardType.Enchantment));
        foreach (var land in game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()) land.Tap();
        game.SetTurn(game.Bob, StepStateType.Upkeep);
        game.AddMana(game.Alice, "W");
        Assert.True(await game.CastAsync(game.Alice, source));
        game.Script(game.Alice).QueueTargets([victim]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, victim.Zone);
        game.Leave(source, ZoneType.Graveyard);
        Assert.Same(game.Bob, victim.Controller);
        Assert.Equal(ZoneType.Battlefield, victim.Zone);
    }
}

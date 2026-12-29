using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class PendelhavenTests
{
    [Fact]
    public async Task TheLegendaryLandTapsForOneGreen()
    {
        using var game = new TestGame();
        var land = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Pendelhaven"));
        Assert.True(land.HasSupertype(CardSupertype.Legendary));
        Assert.False(land.HasType(CardType.Creature));
        var mana = Assert.Single(land.Abilities.OfType<ManaAbility>());

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana)));
        Assert.True(land.IsTapped);
        Assert.Equal(1, game.Alice.ManaPool.Green);
        Assert.Equal(1, game.Alice.ManaPool.Total);
    }

    [Fact]
    public async Task OnlyAOneOneCanBePumpedUntilCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Forest"]));
        var land = (Permanent)game.Place(game.Alice, "Pendelhaven");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.SetTurn(game.Alice);
        var pump = Assert.Single(land.Abilities.OfType<ActivatedAbility>());

        Assert.True(await game.ActivateAsync(game.Alice, pump, elf));
        Assert.Equal([elf], game.Script(game.Alice).TargetRequestsSeen.Single().LegalCandidates);
        Assert.True(land.IsTapped);
        await game.ResolveAsync();
        Assert.Equal((2, 3), (elf.GetEffectivePower(), elf.GetEffectiveToughness()));
        Assert.Equal((2, 2), (bear.GetEffectivePower(), bear.GetEffectiveToughness()));

        await game.RunTurnAsync(game.Alice);
        Assert.Equal((1, 1), (elf.GetEffectivePower(), elf.GetEffectiveToughness()));
    }
}

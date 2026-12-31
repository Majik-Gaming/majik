using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using ManaColor = Majik.Core.ValueObjects.ManaColor;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

// What the family games of these released cards do not ask, each at two and four seats.
[Trait("Category", "DeckCardBehaviour")]
public sealed class ReleasedPermanentActivationsInAGameTests
{
    private static TestGame Seats(int seats) => Table.New(atLeast: seats);

    private static ActivatedAbility Printed(Permanent source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>());

    // CR 602.5d, 608.2b: only on its controller's turn; with its only target gone, neither creature changes.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Fleshformer_GrowsAndShrinks_OnlyInItsControllersTurn(int seats)
    {
        using var game = Seats(seats);
        var former = (Permanent)game.Place(game.Alice, "Fleshformer");
        var theirs = (Permanent)game.Place(game.Players[^1], "Hill Giant");
        var spared = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "WUBRG");
        Assert.False(await game.ActivateAsync(game.Alice, Printed(former), theirs));
        game.Script(game.Alice).DiscardQueuedAnswers();
        game.Alice.EmptyManaPool();

        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WUBRG");
        Assert.True(await game.ActivateAsync(game.Alice, Printed(former), theirs));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        await game.ResolveAsync();
        Assert.Equal(4, former.GetEffectivePower());
        Assert.True(former.HasEffectiveKeyword("Fear"));
        Assert.Equal(1, theirs.GetEffectivePower());
        Assert.Equal(2, spared.GetEffectivePower());

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);
        Assert.Equal(2, former.GetEffectivePower());
        Assert.False(former.HasEffectiveKeyword("Fear"));
        Assert.Equal(3, theirs.GetEffectivePower());

        game.SetTurn(game.Alice, turn: 3);
        game.AddMana(game.Alice, "WUBRG");
        Assert.True(await game.ActivateAsync(game.Alice, Printed(former), spared));
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(spared, ZoneType.Battlefield, ZoneType.Exile);
        await game.ResolveAsync();
        Assert.Equal(2, former.GetEffectivePower());
        Assert.False(former.HasEffectiveKeyword("Fear"));
    }

    // CR 106.12a, 605.4a: "its controller" is the player who tapped the enchanted land, whoever controls the Aura.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task WildGrowth_OnAnOpponentsForest_GivesThatOpponentTheExtraMana(int seats)
    {
        using var game = Seats(seats);
        var forest = (Permanent)game.Place(game.Bob, "Forest");
        var growth = game.Place(game.Alice, "Wild Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, growth, forest));
        await game.ResolveAsync();

        game.SetTurn(game.Bob);
        Assert.True(await game.ActAsync(game.Bob,
            new PriorityAction.ActivateManaAbility(forest, Majik.Core.Payments.Payment.AbilitiesOf(forest, game.Services.Effects).Single())));

        Assert.Equal(new[] { ManaColor.Green, ManaColor.Green }, game.Bob.ManaPool.Units.Select(unit => unit.Color));
        Assert.Equal(0, game.Alice.ManaPool.Total);
    }
}

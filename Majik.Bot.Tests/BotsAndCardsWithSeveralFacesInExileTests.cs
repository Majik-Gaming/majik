using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 709.3, 716.3 — a card in exile that is several spells is priced for the one cast.
/// Every bot casts it at a price the engine takes, and its games go on.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndCardsWithSeveralFacesInExileTests
{
    [Theory]
    [InlineData("heuristic")]
    [InlineData("frozen-fb1")]
    public async Task ABot_CastsAHalfOfASplitCardFromExile(string strategy)
    {
        string[] lands = ["Mountain", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"];
        using var game = new TestGame(alice: new(Deck: lands), bob: new(Deck: lands));
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Mountain");
        var stone = game.Place(game.Bob, "Mind Stone");
        var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Exile);
        ExilePlayPermission.Grant(split, game.Alice, PermittedCastPrice.ItsManaCost);
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Default", 1, strategy));

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 3);

        split.Zone.Should().Be(ZoneType.Graveyard);
        stone.Zone.Should().Be(ZoneType.Graveyard);
    }

    // The search bot weighs each half as its own cast.
    [Fact]
    public async Task TheSearchBot_IsGivenEachHalf_AndTheEngineTakesIt()
    {
        foreach (var half in new[] { "Wear", "Tear" })
        {
            using var game = new TestGame();
            var stone = game.Place(game.Bob, "Mind Stone");
            var anthem = game.Place(game.Bob, "Glorious Anthem");
            var split = game.Place(game.Alice, "Wear // Tear", ZoneType.Exile);
            ExilePlayPermission.Grant(split, game.Alice, PermittedCastPrice.ItsManaCost);
            game.SetTurn(game.Alice);
            game.AddMana(game.Alice, "RRW");

            var casts = LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
                .OfType<PriorityAction.CastSpell>().Where(c => ReferenceEquals(c.Card, split)).ToList();
            casts.Should().HaveCount(2);
            var cast = casts.Single(c => (c.AlternativeCost is SplitCardCastCost) == (half == "Tear"));
            var target = half == "Wear" ? stone : anthem;
            game.Script(game.Alice).QueueTargets([target]);
            (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
            await game.ResolveAsync();

            target.Zone.Should().Be(ZoneType.Graveyard);
        }
    }

    [Theory]
    [InlineData("heuristic", 1)]
    [InlineData("heuristic", 2)]
    [InlineData("frozen-fb1", 1)]
    [InlineData("frozen-fb1", 2)]
    [InlineData("frozen-fb1", 3)]
    public async Task BotGamesWithSuchCards_ReachTheirLastTurn(string strategy, int seed)
    {
        string[] block = ["Mountain", "Reckless Impulse", "Fire // Ice", "Island", "Bonecrusher Giant", "Mountain", "Mind Stone"];
        var deck = Enumerable.Range(0, 5).SelectMany(i => block.Skip((seed + i) % block.Length).Concat(block.Take((seed + i) % block.Length))).ToArray();
        using var game = new TestGame(alice: new(Life: 60, Deck: deck), bob: new(Life: 60, Deck: deck), seed: seed);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", seed, strategy));

        var result = await game.PlayFromStartAsync(game.Alice, turns: 12);

        result.Should().NotBeNull();
        game.Players.Sum(p => p.Zones.Graveyard.GetCards().Count(c => c.Name == "Reckless Impulse")).Should().BePositive();
    }
}

using FluentAssertions;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public class OffspringCastChoiceTests
{
    [Fact]
    public async Task SearchCanChooseAPaidPitchedEvokeAndRebindBothCosts()
    {
        using var game = new TestGame();
        var mouse = game.Place(game.Alice, "Manifold Mouse", ZoneType.Hand);
        var pitch = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        mouse.SetPrintedCastCosts(null, new(ManaCost.Zero, ManaColor.Red));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RR");
        var context = game.Context(game.Alice);

        var options = LegalActionEnumerator.ForPriority(context, game.Alice)
            .OfType<PriorityAction.CastSpell>().Where(c => c.Card == mouse && c.AlternativeCost is EvokeAlternativeCost);
        var paid = options.Should().ContainSingle(c => c.AdditionalCosts != null
            && c.AdditionalCosts.OfType<OffspringAdditionalCost>().Any()).Which;
        options.Should().ContainSingle(c => c.AdditionalCosts == null);

        var copy = GameStateCloner.Clone(context.AllPlayers, context.Stack);
        var seat = copy.PlayerMap[game.Alice];
        var cloned = CastCostRemap.Rebind(paid, copy.CardMap[mouse.InstanceId], seat, [], copy.Players);
        cloned.Should().NotBeNull();
        cloned!.AdditionalCosts!.OfType<OffspringAdditionalCost>().Should().ContainSingle()
            .Which.Card.Should().BeSameAs(copy.CardMap[mouse.InstanceId]);
        ((EvokeAlternativeCost)cloned.AlternativeCost!).ExiledCard.Should().BeSameAs(copy.CardMap[pitch.InstanceId]);
        var rebound = CastCostRemap.Rebind(cloned, mouse, game.Alice, [], game.Players);
        rebound.Should().NotBeNull();
        (await game.ActAsync(game.Alice, rebound!)).Should().BeTrue();
        await game.ResolveAsync();

        pitch.Zone.Should().Be(ZoneType.Exile);
        mouse.WasOffspringPaid.Should().BeTrue();
        game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Should().ContainSingle(card => card.IsToken && card.Name == mouse.Name);
    }
}

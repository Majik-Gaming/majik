using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public sealed class GoldveinPickTests
{
    private const string Name = "Goldvein Pick";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ThePrintedEquipCostBoostsTheCreatureAndOnlyItsHitMakesTreasure(int seats, bool blocked)
    {
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.SetTurn(game.Alice);
        var pick = (Permanent)game.Place(game.Alice, Name);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var other = (Permanent)game.Place(game.Alice, "Hill Giant");
        pick.ManaCost.Should().Be("{2}");
        pick.HasSubtype(CardSubtype.Equipment).Should().BeTrue();
        var equip = Assert.Single(pick.Abilities.OfType<ActivatedAbility>());
        Assert.Single(equip.Costs.OfType<ManaCostCost>()).Cost.Generic.Should().Be(1);

        bear.GetEffectivePower().Should().Be(2);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, equip, bear));
        await game.ResolveAsync();
        Assert.Same(bear, pick.AttachedTo);
        bear.GetEffectivePower().Should().Be(3);
        bear.GetEffectiveToughness().Should().Be(3);

        if (blocked)
        {
            var blocker = (Permanent)game.Place(game.Bob, "Craw Wurm");
            game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, bear)]));
        }
        game.Script(game.Alice).QueueAttackers(new CombatPlan(
            [new AttackerDeclaration(bear, game.Bob), new AttackerDeclaration(other, game.Bob)]));
        await game.RunTurnAsync(game.Alice);

        var treasures = game.Alice.Zones.Battlefield.CardsView.Where(card => card.HasSubtype(CardSubtype.Treasure));
        if (blocked) Assert.Empty(treasures);
        else Assert.Same(game.Alice, Assert.Single(treasures).Owner);
    }
}

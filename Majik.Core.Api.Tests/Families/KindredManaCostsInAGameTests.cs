using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class KindredManaCostsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HeritageDruidCanTapAKindredElfThatIsNotACreature(int seats)
    {
        using var game = Table(seats);
        var druid = (Permanent)game.Place(game.Alice, "Heritage Druid");
        var elf = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        var enchantment = (Permanent)game.Place(game.Alice, "Morcant's Eyes");
        Assert.True(CurrentCharacteristics.HasSubtype(enchantment, CardSubtype.Elf));
        Assert.False(enchantment.IsEffectivelyCreature());

        var ability = Assert.Single(druid.Abilities.OfType<ManaAbility>());
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(druid, ability)));

        Assert.Equal(3, game.Alice.ManaPool.Total);
        Assert.True(druid.IsTapped);
        Assert.True(elf.IsTapped);
        Assert.True(enchantment.IsTapped);
        Assert.True(game.Services.Stack.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SkirkProspectorCanSacrificeAKindredGoblinThatIsNotACreature(int seats)
    {
        using var game = Table(seats);
        var prospector = (Permanent)game.Place(game.Alice, "Skirk Prospector");
        var enchantment = (Permanent)game.Place(game.Alice, "Boggart Shenanigans");
        Assert.True(CurrentCharacteristics.HasSubtype(enchantment, CardSubtype.Goblin));
        Assert.False(enchantment.IsEffectivelyCreature());
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", "{R}"), ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, "{R}", spell);
        var use = ManaAbilityUse.Of(prospector, 0) with { CostObjects = [enchantment] };
        Assert.Null(request.Check(PaymentAnswer.Of(request.PlanWith([use]))));
        game.Script(game.Alice).QueueMana(payment => PaymentAnswer.Of(payment.PlanWith([use])));
        game.Script(game.Alice).QueueChoice(cards => [Assert.Single(cards, card => ReferenceEquals(card, enchantment))]);

        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.Equal(ZoneType.Graveyard, enchantment.Zone);
        Assert.Equal(ZoneType.Battlefield, prospector.Zone);
        Assert.False(prospector.IsTapped);
    }

    private static TestGame Table(int seats)
    {
        var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice, turn: 2);
        return game;
    }
}

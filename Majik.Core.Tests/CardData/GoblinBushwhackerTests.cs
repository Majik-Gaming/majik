using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class GoblinBushwhackerTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OnlyThePaidKickerPumpsAndHastensTheCastersCreatures(int seats, bool kicked)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var source = Assert.IsType<Creature>(game.Place(game.Alice, "Goblin Bushwhacker", ZoneType.Hand));
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var foe = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        Assert.Equal("{R}", source.ManaCost);
        Assert.True(source.HasSubtype(CardSubtype.Goblin));
        Assert.True(source.HasSubtype(CardSubtype.Warrior));
        Assert.Equal(1, source.BasePower);
        Assert.Equal(1, source.BaseToughness);
        Assert.Same(game.Alice, source.Owner);
        Assert.Same(game.Alice, source.Controller);
        Assert.Contains(ZoneType.Battlefield, Assert.Single(source.Abilities.OfType<TriggeredAbility>()).ActiveZones);

        var price = ManaCost.Parse("{R}");
        var cost = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(source));
        Assert.Equal(price, cost.KickerCost);
        Assert.Equal(price, new KickerAltCostProbe().KickerCostFor(source, game.Alice));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, kicked ? "{R}{R}" : "{R}");
        Assert.True(await game.ActAsync(game.Alice,
            new PriorityAction.CastSpell(source, [], AdditionalCosts: kicked ? [cost] : [])));
        await game.ResolveAsync();

        Assert.Equal(kicked ? 2 : 1, source.GetEffectivePower());
        Assert.Equal(1, source.GetEffectiveToughness());
        Assert.Equal(kicked, source.HasEffectiveKeyword("Haste"));
        Assert.Equal(kicked ? 3 : 2, ally.GetEffectivePower());
        Assert.Equal(2, ally.GetEffectiveToughness());
        Assert.Equal(kicked, ally.HasEffectiveKeyword("Haste"));
        Assert.Equal(2, foe.GetEffectivePower());
        Assert.False(foe.HasEffectiveKeyword("Haste"));
    }
}

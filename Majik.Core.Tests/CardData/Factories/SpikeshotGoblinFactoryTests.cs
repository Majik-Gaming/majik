using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class SpikeshotGoblinTests
{
    [Theory]
    [InlineData("player")]
    [InlineData("creature")]
    [InlineData("planeswalker")]
    public async Task TheGeneratedAbilityPaysManaAndTapAndUsesCurrentPower(string recipient)
    {
        using var game = new TestGame();
        var goblin = (Permanent)game.Place(game.Alice, "Spikeshot Goblin");
        Assert.Equal("{2}{R}", goblin.ManaCost);
        Assert.True(goblin.HasSubtype(CardSubtype.Goblin) && goblin.HasSubtype(CardSubtype.Shaman));
        Assert.Equal((1, 2), (goblin.GetEffectivePower(), goblin.GetEffectiveToughness()));
        Assert.Same(game.Alice, goblin.Owner);
        Assert.Same(game.Alice, goblin.Controller);
        goblin.ClearSummoningSickness();
        var target = recipient switch
        {
            "creature" => game.Place(game.Bob, "Wall of Stone"),
            "planeswalker" => await game.EnterAsync(game.Bob, "Liliana of the Veil"),
            _ => (object)game.Bob,
        };
        var ability = Assert.Single(goblin.Abilities.OfType<ActivatedAbility>());
        Assert.Equal("any target", Assert.Single(ability.TargetRequests).Description);
        game.AddMana(game.Alice, "R");
        Assert.True(await game.ActivateAsync(game.Alice, ability, target));
        Assert.True(goblin.IsTapped);
        Assert.Equal(0, game.Alice.ManaPool.Total);
        game.Services.Effects.Register(PtEffects.BecomesPt(goblin, 2, 2));
        await game.ResolveAsync();
        if (recipient == "player") Assert.Equal(18, game.Bob.LifeTotal);
        else if (recipient == "creature") Assert.Equal(2, ((Permanent)target).MarkedDamage);
        else Assert.Equal(1, ((Permanent)target).Counters.Count(CounterType.Loyalty));
    }
}

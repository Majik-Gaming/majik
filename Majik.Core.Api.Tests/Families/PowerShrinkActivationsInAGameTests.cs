using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[Cost]: Target creature gets -2/-0 until end of turn." on its printed cards (CR 115.1, 602.2, 602.5a, 514.2,
/// 107.1b).</summary>
public sealed class PowerShrinkActivationsInAGameTests
{
    [Theory]
    [InlineData("Saltfield Recluse", "", 2, true)]
    [InlineData("Saltfield Recluse", "", 2, false)]
    [InlineData("Saltfield Recluse", "", 4, false)]
    [InlineData("Aquus Steed", "2U", 2, true)]
    [InlineData("Aquus Steed", "2U", 2, false)]
    [InlineData("Aquus Steed", "2U", 4, false)]
    [InlineData("Wilderness Hypnotist", "", 2, true)]
    [InlineData("Wilderness Hypnotist", "", 2, false)]
    [InlineData("Wilderness Hypnotist", "", 4, false)]
    public async Task It_shrinks_any_players_creature_until_end_of_turn(string card, string mana, int seats, bool own)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seats > 2 ? seat : null, dave: seats > 3 ? seat : null);
        var source = (Permanent)game.Place(game.Alice, card);
        source.ClearSummoningSickness();
        var elf = (Creature)game.Place(own ? game.Alice : game.Players[^1], "Llanowar Elves");
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        if (mana.Length > 0)
        {
            Assert.False(await game.ActivateAsync(game.Alice, ability, elf));
            game.AddMana(game.Alice, mana);
        }

        Assert.True(await game.ActivateAsync(game.Alice, ability, elf));
        Assert.True(source.IsTapped);
        await game.ResolveAsync();
        Assert.Equal((-1, 1), (elf.GetEffectivePower(), elf.GetEffectiveToughness()));
        Assert.Equal(ZoneType.Battlefield, elf.Zone);

        await game.RunTurnAsync(game.Alice);
        Assert.Equal(1, elf.GetEffectivePower());
    }

    [Theory]
    [InlineData("Saltfield Recluse", "")]
    [InlineData("Aquus Steed", "2U")]
    [InlineData("Wilderness Hypnotist", "")]
    public async Task A_new_creature_cannot_tap_for_it(string card, string mana)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Enter(game.Alice, card);
        var elf = game.Place(game.Bob, "Llanowar Elves");
        if (mana.Length > 0) game.AddMana(game.Alice, mana);
        Assert.False(await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), elf));
        Assert.False(source.IsTapped);
    }

    // CR 115.1, 105.2, 608.2b: red, green, or both; not another colour, not a colourless one, not a red noncreature.
    [Theory]
    [InlineData("Goblin Guide", true)]
    [InlineData("Llanowar Elves", true)]
    [InlineData("Bloodbraid Elf", true)]
    [InlineData("Savannah Lions", false)]
    [InlineData("Ornithopter", false)]
    [InlineData("Blood Moon", false)]
    public async Task Wilderness_Hypnotist_targets_red_or_green_creatures(string name, bool legal)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Wilderness Hypnotist");
        source.ClearSummoningSickness();
        var other = (Permanent)game.Place(game.Bob, name);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();
        Assert.Equal(legal, legal ? await game.ActivateAsync(game.Alice, ability, other) : await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(legal, source.IsTapped);
    }
}

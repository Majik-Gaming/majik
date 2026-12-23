using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 701.9a, 608.2c, 601.2h: several cards discarded by one instruction or cost are all chosen, then discarded
/// together: the first is not in the graveyard while the second is chosen, nor when its discard is announced.
/// </summary>
public sealed class DiscardTogetherInAGameTests
{
    [Theory]
    [InlineData("Faithless Looting", "R")]
    [InlineData("Faithful Mending", "WU")]
    public async Task ASpellThatDiscardsTwo_AsksForBothBeforeEitherLeaves(string name, string mana)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var first = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var second = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var whileChoosingTheSecond = ZoneType.Exile;
        game.Script(game.Alice).QueueFromHand(_ => first);
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            whileChoosingTheSecond = first.Zone;
            return second;
        });
        var whenAnnounced = Announced(game, first, second);

        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();

        whileChoosingTheSecond.Should().Be(ZoneType.Hand);
        whenAnnounced.Should().HaveCount(2).And.OnlyContain(gone => gone, "both left together");
    }

    [Fact]
    public async Task ACostOfTwoDiscards_DiscardsBothTogether()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Cathartic Reunion", ZoneType.Hand);
        var first = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var second = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Script(game.Alice).QueueChoice(_ => new object[] { first, second });
        var whenAnnounced = Announced(game, first, second);

        game.AddMana(game.Alice, "1R");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();

        whenAnnounced.Should().HaveCount(2).And.OnlyContain(gone => gone, "both left together (CR 601.2h)");
    }

    [Theory]
    [InlineData("Mind Rot", "2B")]
    public async Task OtherCardsThatDiscardTwo_AskForBothBeforeEitherLeaves(string name, string mana)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        var victim = name == "Mind Rot" ? game.Bob : game.Alice;
        var first = game.Place(victim, "Memnite", ZoneType.Hand);
        var second = game.Place(victim, "Ornithopter", ZoneType.Hand);
        game.Place(victim, "Shock", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        var whileChoosingTheSecond = ZoneType.Exile;
        game.Script(victim).QueueFromHand(_ => first);
        game.Script(victim).QueueFromHand(_ =>
        {
            whileChoosingTheSecond = first.Zone;
            return second;
        });
        var whenAnnounced = Announced(game, first, second);

        game.AddMana(game.Alice, mana);
        (await game.CastAsync(game.Alice, spell, name == "Mind Rot" ? [game.Bob] : [])).Should().BeTrue();
        await game.ResolveAsync();

        whileChoosingTheSecond.Should().Be(ZoneType.Hand);
        whenAnnounced.Should().HaveCount(2).And.OnlyContain(gone => gone, "both left together");
    }

    [Fact]
    public async Task AnAbilityThatDiscardsThree_AsksForAllBeforeAnyLeaves()
    {
        using var game = new TestGame();
        var good = game.Place(game.Alice, "Greater Good", ZoneType.Battlefield);
        var sacrificed = game.Place(game.Alice, "Grizzly Bears", ZoneType.Battlefield);
        var held = new[] { "Memnite", "Ornithopter", "Shock", "Opt" }
            .Select(name => game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var whileChoosingTheThird = ZoneType.Exile;
        game.Script(game.Alice).QueueFromHand(_ => held[0]);
        game.Script(game.Alice).QueueFromHand(_ => held[1]);
        game.Script(game.Alice).QueueFromHand(_ =>
        {
            whileChoosingTheThird = held[0].Zone;
            return held[2];
        });

        (await game.ActivateAsync(game.Alice, good.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        sacrificed.Zone.Should().Be(ZoneType.Graveyard);
        whileChoosingTheThird.Should().Be(ZoneType.Hand);
    }

    [Theory]
    [InlineData("Stitchwing Skaab", "1U")]
    [InlineData("Advanced Stitchwing", "2U")]
    [InlineData("Ghoulsteed", "2B")]
    public async Task AnAbilityWhoseCostDiscardsTwo_DiscardsBothTogether(string name, string mana)
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Graveyard);
        var first = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var second = game.Place(game.Alice, "Ornithopter", ZoneType.Hand);
        game.Script(game.Alice).QueueChoice(_ => new object[] { first, second });
        var whenAnnounced = Announced(game, first, second);

        game.AddMana(game.Alice, mana);
        (await game.ActivateAsync(game.Alice, card.Abilities.OfType<IActivatedAbility>().Single())).Should().BeTrue();

        whenAnnounced.Should().HaveCount(2).And.OnlyContain(gone => gone, "both left together (CR 601.2h)");
    }

    /// <summary>For each discard announced: whether every one of <paramref name="cards"/> had left the hand by then.</summary>
    private static List<bool> Announced(TestGame game, params ICard[] cards)
    {
        var seen = new List<bool>();
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => seen.Add(cards.All(card => card.Zone != ZoneType.Hand)));
        return seen;
    }
}

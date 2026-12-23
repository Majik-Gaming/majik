using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 109.5, 113.7a, 113.8 - "you" in an activated, loyalty or triggered ability is the player who controls the
/// ability, whatever became of its source. Bob uses a permanent Alice owns, and it is gone, or in Alice's graveyard
/// as the cost, when the ability resolves: Bob, not Alice, gets the effect. Four seats, so "each opponent" is told
/// apart from "the other player".
/// </summary>
public sealed class AbilityOfAStolenPermanentInAGameTests
{
    private static readonly string[] Deck = ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    private static TestGame Four() => new(new(Deck: Deck), new(Deck: Deck), new(Deck: Deck), dave: new(Deck: Deck));

    private static Card Stolen(TestGame t, string name)
    {
        var card = t.Place(t.Alice, name);
        card.ChangeController(t.Bob);
        ((Permanent)card).ClearSummoningSickness();
        t.SetTurn(t.Bob);
        return card;
    }

    private static IActivatedAbility Ability(Card card) => card.Abilities.OfType<IActivatedAbility>().First(a => a is not IManaAbility);
    private static int Hand(Player player) => player.Zones.Hand.GetCards().Count();
    private static int On(Player player, string name) => player.Zones.Battlefield.GetCards().Count(c => c.Name == name);

    [Fact]
    public async Task RecklessLackey_SacrificedAsTheCost()
    {
        using var t = Four();
        var lackey = Stolen(t, "Reckless Lackey");
        t.AddMana(t.Bob, "2R");
        (await t.ActivateAsync(t.Bob, Ability(lackey))).Should().BeTrue();
        await t.ResolveAsync();
        (Hand(t.Bob), On(t.Bob, "Treasure"), Hand(t.Alice), On(t.Alice, "Treasure")).Should().Be((1, 1, 0, 0));
    }

    [Fact]
    public async Task GildedGoose_LeavesInResponse()
    {
        using var t = Four();
        var goose = Stolen(t, "Gilded Goose");
        t.AddMana(t.Bob, "1G");
        (await t.ActivateAsync(t.Bob, Ability(goose))).Should().BeTrue();
        t.Leave(goose, ZoneType.Graveyard);
        await t.ResolveAsync();
        (On(t.Bob, "Food"), On(t.Alice, "Food")).Should().Be((1, 0));
    }

    /// <summary>The last loyalty counter is the cost, so Grist is in Alice's graveyard as the ability resolves.</summary>
    [Fact]
    public async Task Grist_UsesTheLastLoyalty()
    {
        using var t = Four();
        var grist = (Permanent)Stolen(t, "Grist, the Hunger Tide");
        grist.Counters.Add(CounterType.Loyalty, 5 - grist.Counters.Count(CounterType.Loyalty));
        t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        (await t.ActAsync(t.Bob, new PriorityAction.ActivateLoyaltyAbility(grist.Abilities.OfType<LoyaltyAbility>().Last(), []))).Should().BeTrue();
        await t.ResolveAsync();
        t.Players.Select(p => p.LifeTotal).Should().Equal(18, 20, 18, 18);
    }

    [Fact]
    public async Task Tasigur_LeavesInResponse()
    {
        using var t = Four();
        var tasigur = Stolen(t, "Tasigur, the Golden Fang");
        t.AddMana(t.Bob, "2GG");
        var memnite = t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        (await t.ActivateAsync(t.Bob, Ability(tasigur))).Should().BeTrue();
        t.Leave(tasigur, ZoneType.Exile);
        await t.ResolveAsync();
        memnite.Zone.Should().Be(ZoneType.Hand);
        t.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    [Fact]
    public async Task SpymastersVault_LeavesInResponse()
    {
        using var t = Four();
        var vault = Stolen(t, "Spymaster's Vault");
        t.AddMana(t.Bob, "B");
        var memnite = (Creature)t.Place(t.Bob, "Memnite");
        t.Leave(t.Place(t.Carol, "Memnite"), ZoneType.Graveyard);
        t.Place(t.Bob, "Ornithopter", ZoneType.Hand);
        t.Script(t.Bob).QueueFromHand(hand => hand.First(c => c.Name == "Ornithopter"));
        (await t.ActivateAsync(t.Bob, Ability(vault), memnite)).Should().BeTrue();
        t.Leave(vault, ZoneType.Graveyard);
        await t.ResolveAsync();
        memnite.Power.Should().Be(2);
    }

    [Fact]
    public async Task SentinelOfTheNamelessCity_LeavesBeforeItsTriggerResolves()
    {
        using var t = Four();
        var sentinel = t.Place(t.Alice, "Sentinel of the Nameless City", ZoneType.Graveyard);
        t.MoveOntoBattlefield(t.Bob, sentinel);
        t.Leave(sentinel, ZoneType.Graveyard);
        await t.ResolveAsync();
        (On(t.Bob, "Map"), On(t.Alice, "Map")).Should().Be((1, 0));
    }
}

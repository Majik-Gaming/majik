using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 109.5, 113.7a, 113.8 - "you" in an activated, loyalty or triggered ability is the player who controls the
/// ability, whatever became of its source. Bob uses a permanent Alice owns, and it is gone, or in Alice's graveyard
/// as the cost, when the ability resolves: Bob, not Alice, gets the effect. One game for each shape of ability,
/// at two seats and at four, where "each opponent" is told apart from "the other player".
/// </summary>
public sealed class AbilityOfAStolenPermanentInAGameTests
{
    private static readonly string[] Deck = ["Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"];

    private static TestGame Seats(int seats) => seats == 2
        ? new(new(Deck: Deck), new(Deck: Deck))
        : new(new(Deck: Deck), new(Deck: Deck), new(Deck: Deck), dave: new(Deck: Deck));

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

    [Theory, InlineData(2), InlineData(4)]
    public async Task RecklessLackey_SacrificedAsTheCost(int seats)
    {
        using var t = Seats(seats);
        var lackey = Stolen(t, "Reckless Lackey");
        t.AddMana(t.Bob, "2R");
        (await t.ActivateAsync(t.Bob, Ability(lackey))).Should().BeTrue();
        await t.ResolveAsync();
        (Hand(t.Bob), On(t.Bob, "Treasure"), Hand(t.Alice), On(t.Alice, "Treasure")).Should().Be((1, 1, 0, 0));
    }

    [Theory]
    [InlineData(2, ZoneType.Graveyard), InlineData(2, ZoneType.Hand), InlineData(4, ZoneType.Exile), InlineData(4, ZoneType.Hand)]
    public async Task GildedGoose_LeavesInResponse(int seats, ZoneType to)
    {
        using var t = Seats(seats);
        var goose = Stolen(t, "Gilded Goose");
        t.AddMana(t.Bob, "1G");
        (await t.ActivateAsync(t.Bob, Ability(goose))).Should().BeTrue();
        t.Leave(goose, to);
        await t.ResolveAsync();
        (On(t.Bob, "Food"), On(t.Alice, "Food")).Should().Be((1, 0));
    }

    /// <summary>The last loyalty counter is the cost, so Grist is in Alice's graveyard as the ability resolves.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task Grist_UsesTheLastLoyalty(int seats)
    {
        using var t = Seats(seats);
        var grist = (Permanent)Stolen(t, "Grist, the Hunger Tide");
        grist.Counters.Add(CounterType.Loyalty, 5 - grist.Counters.Count(CounterType.Loyalty));
        t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        (await t.ActAsync(t.Bob, new PriorityAction.ActivateLoyaltyAbility(grist.Abilities.OfType<LoyaltyAbility>().Last(), []))).Should().BeTrue();
        await t.ResolveAsync();
        t.Players.Select(p => p.LifeTotal).Should().Equal(t.Players.Select(p => p == t.Bob ? 20 : 18));
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task Tasigur_LeavesInResponse(int seats)
    {
        using var t = Seats(seats);
        var tasigur = Stolen(t, "Tasigur, the Golden Fang");
        t.AddMana(t.Bob, "2GG");
        var memnite = t.Place(t.Bob, "Memnite", ZoneType.Graveyard);
        (await t.ActivateAsync(t.Bob, Ability(tasigur))).Should().BeTrue();
        t.Leave(tasigur, ZoneType.Exile);
        await t.ResolveAsync();
        memnite.Zone.Should().Be(ZoneType.Hand);
        t.Alice.Zones.Graveyard.GetCards().Should().BeEmpty();
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task SpymastersVault_LeavesInResponse(int seats)
    {
        using var t = Seats(seats);
        var vault = Stolen(t, "Spymaster's Vault");
        t.AddMana(t.Bob, "B");
        var memnite = (Creature)t.Place(t.Bob, "Memnite");
        t.Leave(t.Place(t.Alice, "Memnite"), ZoneType.Graveyard);
        t.Place(t.Bob, "Ornithopter", ZoneType.Hand);
        t.Script(t.Bob).QueueFromHand(hand => hand.First(c => c.Name == "Ornithopter"));
        (await t.ActivateAsync(t.Bob, Ability(vault), memnite)).Should().BeTrue();
        t.Leave(vault, ZoneType.Graveyard);
        await t.ResolveAsync();
        memnite.Power.Should().Be(2);
    }

    [Theory, InlineData(2), InlineData(4)]
    public async Task SentinelOfTheNamelessCity_LeavesBeforeItsTriggerResolves(int seats)
    {
        using var t = Seats(seats);
        var sentinel = t.Place(t.Alice, "Sentinel of the Nameless City", ZoneType.Graveyard);
        t.MoveOntoBattlefield(t.Bob, sentinel);
        t.Leave(sentinel, ZoneType.Graveyard);
        await t.ResolveAsync();
        (On(t.Bob, "Map"), On(t.Alice, "Map")).Should().Be((1, 0));
    }

    /// <summary>A dies trigger of a creature Bob took: "your library" is Bob's.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task YavimayaElder_TriggersAsItLeaves(int seats)
    {
        using var t = Seats(seats);
        var elder = Stolen(t, "Yavimaya Elder");
        var forest = t.Place(t.Bob, "Forest", ZoneType.Library);
        t.Script(t.Bob).QueueYesNo(true);
        t.Script(t.Bob).QueueLibraryPick(lands => lands.Single(c => c.Name == "Forest"));
        t.Script(t.Bob).QueueLibraryPick(lands => null);
        t.Leave(elder, ZoneType.Graveyard);
        await t.ResolveAsync();
        forest.Zone.Should().Be(ZoneType.Hand);
        Hand(t.Alice).Should().Be(0);
    }

    /// <summary>CR 603.3a - the trigger is Bob's, whoever takes the permanent afterwards.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task SentinelOfTheNamelessCity_IsTakenBackBeforeItsTriggerResolves(int seats)
    {
        using var t = Seats(seats);
        var sentinel = t.Place(t.Alice, "Sentinel of the Nameless City", ZoneType.Graveyard);
        t.MoveOntoBattlefield(t.Bob, sentinel);
        sentinel.ChangeController(t.Alice);
        await t.ResolveAsync();
        (On(t.Bob, "Map"), On(t.Alice, "Map")).Should().Be((1, 0));
    }

    /// <summary>CR 603.4 - "if you control another colorless creature" asks Bob, at both checks.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task DominatorDrone_InterveningIfAsksTheController(int seats)
    {
        using var t = Seats(seats);
        t.Place(t.Bob, "Memnite");
        var drone = t.Place(t.Alice, "Dominator Drone", ZoneType.Graveyard);
        t.MoveOntoBattlefield(t.Bob, drone);
        t.Leave(drone, ZoneType.Exile);
        await t.ResolveAsync();
        t.Players.Select(p => p.LifeTotal).Should().Equal(t.Players.Select(p => p == t.Bob ? 20 : 18));
    }

    /// <summary>CR 707.10 - a copy of the ability is Bob's too.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task GildedGoose_CopiedAbility(int seats)
    {
        using var t = Seats(seats);
        var goose = Stolen(t, "Gilded Goose");
        t.AddMana(t.Bob, "GC");
        (await t.ActivateAsync(t.Bob, Ability(goose))).Should().BeTrue();
        // The copy Lithoform Engine or Rings of Brighthearth would make (CR 707.10).
        OntoTheStack.CopyActivation(t.Services.Stack, (StackActivation)t.Services.Stack.Top!, t.Bob, t.Services.EventBus);
        t.Leave(goose, ZoneType.Graveyard);
        await t.ResolveAsync();
        (On(t.Bob, "Food"), On(t.Alice, "Food")).Should().Be((2, 0));
    }

    /// <summary>A land the binder builds, its sacrificed Desert the source.</summary>
    [Theory, InlineData(2), InlineData(4)]
    public async Task RamunapRuins_SacrificedAsTheCost(int seats)
    {
        using var t = Seats(seats);
        var ruins = Stolen(t, "Ramunap Ruins");
        t.AddMana(t.Bob, "RRCC");
        (await t.ActivateAsync(t.Bob, Ability(ruins))).Should().BeTrue();
        await t.ResolveAsync();
        ruins.Zone.Should().Be(ZoneType.Graveyard);
        t.Players.Select(p => p.LifeTotal).Should().Equal(t.Players.Select(p => p == t.Bob ? 20 : 18));
    }
}

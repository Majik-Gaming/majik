using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The keyword a kicked creature enters with is given to that object (CR 611.2a), and an entry that has lost the
/// ability gives nothing (CR 614.12).</summary>
public sealed partial class KickedEntryCountersInAGameTests
{
    // CR 613.1a, 613.1f, 707.2: the copy effect replaces the printed abilities, not what the entry gave the object.
    [Fact]
    public async Task AKickedCreatureThatBecomesACopyKeepsItsCountersAndKeyword()
    {
        using var game = new TestGame();
        var titan = await Kicked(game, "Kavu Titan");
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, titan, bears);
        titan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        titan.HasEffectiveKeyword("Trample").Should().BeTrue();
        (titan.GetEffectivePower(), titan.GetEffectiveToughness()).Should().Be((5, 5));
    }

    // CR 607.2a, 707.2: another permanent that becomes a copy was not kicked by that card's kicker.
    [Fact]
    public async Task ACreatureThatBecomesACopyOfAKickedOneGetsNothing()
    {
        using var game = new TestGame();
        var titan = await Kicked(game, "Kavu Titan");
        var drake = await Kicked(game, "Academy Drake");
        CopyEffects.RegisterCopy(game.Services.Effects, drake, titan);
        drake.HasEffectiveKeyword("Trample").Should().BeFalse();
        drake.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        (drake.GetEffectivePower(), drake.GetEffectiveToughness()).Should().Be((4, 4));
    }

    // CR 614.12: under Dress Down the creature would enter without the ability.
    [Fact]
    public async Task ACreatureThatEntersWithoutItsAbilitiesGetsNeither()
    {
        using var game = new TestGame();
        var dress = (Permanent)game.Place(game.Bob, "Dress Down");
        var titan = await Kicked(game, "Kavu Titan");
        titan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        titan.HasEffectiveKeyword("Trample").Should().BeFalse();
        game.Leave(dress, ZoneType.Graveyard);
        titan.HasEffectiveKeyword("Trample").Should().BeFalse("it entered without the ability that would give it");
    }

    [Fact]
    public async Task TheKeywordIsGivenWhenCountersAreProhibited()
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Solemnity");
        var titan = await Kicked(game, "Kavu Titan");
        titan.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        titan.HasEffectiveKeyword("Trample").Should().BeTrue();
    }

    [Fact]
    public async Task AnUnpaidKickLeavesNoTrace()
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, "Kavu Titan", ZoneType.Hand);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.AddMana(game.Alice, "GGGG");
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        card.WasKicked.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(4);
        card.Zone.Should().Be(ZoneType.Hand);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [])));
        await game.ResolveAsync();
        IsPrinted(Assert.IsAssignableFrom<Creature>(card));
    }

    // CR 702.51a, 601.2f: convoke pays the total, the kicker in it.
    [Fact]
    public async Task ConvokePaysForTheKicker()
    {
        using var game = new TestGame();
        var card = (Card)game.Place(game.Alice, "Kavu Primarch", ZoneType.Hand);
        Card[] payers = [.. Enumerable.Range(0, 4).Select(_ => game.Place(game.Alice, "Grizzly Bears"))];
        game.AddMana(game.Alice, "GGG");
        Offered(game, card).Should().BeFalse("seven of eight");
        game.AddMana(game.Alice, "G");
        Offered(game, card).Should().BeTrue("four mana and four creatures");
        var body = Assert.IsAssignableFrom<Creature>(card);
        var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(card));
        game.Script(game.Alice).QueueChoice(_ => [.. payers]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AdditionalCosts: [kicker])));
        payers.Should().OnlyContain(payer => ((Permanent)payer).IsTapped);
        await game.ResolveAsync();
        body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(4);
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
    }
}

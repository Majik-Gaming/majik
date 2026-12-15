using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.ActivatedLootProofTests;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class ActivatedLootAdversarialTests
{
    [Fact]
    public async Task TheCopyPaysNothingAndLootsForItsControllerAfterTheSourceLeaves()
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, TwoDraws);
        var oldBob = game.Place(game.Bob, "Memnite", ZoneType.Hand);
        var oldCarol = game.Place(game.Carol, "Shock", ZoneType.Hand);
        game.Script(game.Bob).QueueFromHand(oldBob);
        game.Script(game.Carol).QueueFromHand(oldCarol);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        Pay(game, game.Bob, "{5}");
        (await game.ActivateAsync(game.Bob, Ability(source))).Should().BeTrue();
        OntoTheStack.CopyActivation(game.Services.Stack, Assert.IsType<StackActivation>(game.Services.Stack.Top), game.Carol,
            game.Services.EventBus);
        game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        drawn.Select(e => e.Player).Should().Equal(game.Carol, game.Carol, game.Bob, game.Bob);
        discarded.Select(e => e.Card).Should().Equal(oldCarol, oldBob);
        discarded[0].Together.Should().NotBeSameAs(discarded[1].Together);
        game.Alice.Zones.Library.Count.Should().Be(ScenarioKit.Library.Length);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MissingDrawsStillLeadToDiscardBeforeAnyEmptyLibraryLoss(bool oldInHand, bool prevent)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var old = oldInHand ? game.Place(game.Alice, "Memnite", ZoneType.Hand) : null;
        if (prevent)
            game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
                (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: true));
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        bool? lostWhenDiscarding = null;
        game.Services.EventBus.Subscribe<DiscardedEvent>(_ => lostWhenDiscarding = game.Alice.HasLost);
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().BeEmpty();
        game.Alice.HasLost.Should().Be(!prevent);
        if (old is null) discarded.Should().BeEmpty();
        else
        {
            discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(old);
            lostWhenDiscarding.Should().BeFalse();
        }
    }

    [Fact]
    public async Task TheSecondDrawCanFailAfterTheFirstThenTheOnlyCardIsDiscarded()
    {
        using var game = new TestGame(new TestSeat(Deck: ["Forest"]));
        var source = (Permanent)game.Place(game.Alice, TwoDraws);
        var only = game.Alice.Zones.Library.GetCards().Single();
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        Pay(game, game.Alice, "{5}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        drawn.Should().ContainSingle().Which.Card.Should().BeSameAs(only);
        discarded.Should().ContainSingle().Which.Card.Should().BeSameAs(only);
        log.Entries.Should().NotContain(e => e.Decision.Context.Reason == DecisionReason.FromHand);
        game.Alice.HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData("{1}")]
    [InlineData("{2}")]
    public async Task InsufficientOrWrongManaLeavesTheSourceUntapped(string mana)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        Pay(game, game.Alice, mana);
        var before = game.Alice.ManaPool.Counts;
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(before);
        game.Services.Stack.IsEmpty.Should().BeTrue();
        source.IsTapped.Should().BeFalse();
    }

    [Theory]
    [InlineData(OneDraw, "{1}{U}", false)]
    [InlineData("Jalum Tome", "{2}", true)]
    [InlineData("Bonded Fetch", "", true)]
    public async Task TheTapCostChecksSummoningSicknessForCreaturesWithoutHaste(string name, string mana, bool offered)
    {
        using var game = new TestGame();
        var source = (Permanent)await game.EnterAsync(game.Alice, name);
        Pay(game, game.Alice, mana);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().Be(offered);
        source.IsTapped.Should().Be(offered);
        game.Services.Stack.IsEmpty.Should().Be(!offered);
    }

    [Fact]
    public async Task TwoOldCardsStillGiveAMandatoryChoiceWhenTheDrawIsPrevented()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, OneDraw);
        var keep = game.Place(game.Alice, "Memnite", ZoneType.Hand);
        var discard = game.Place(game.Alice, "Shock", ZoneType.Hand);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == game.Alice, (_, _) => null, oneShot: true));
        game.Script(game.Alice).QueueFromHand(options =>
        {
            options.Should().BeEquivalentTo([keep, discard]);
            return discard;
        });
        Pay(game, game.Alice, "{1}{U}");
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeFalse();
        game.Alice.Zones.Hand.GetCards().Should().Equal(keep);
        game.Alice.Zones.Graveyard.GetCards().Should().Equal(discard);
    }

    [Theory]
    [InlineData("Forest", false)]
    [InlineData("Snow-Covered Forest", true)]
    public async Task SnowMustComeFromASnowSource(string land, bool accepted)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island"]));
        var source = (Permanent)game.Place(game.Alice, "Pilfering Hawk");
        var payment = (Permanent)game.Place(game.Alice, land);
        (await game.ActivateAsync(game.Alice, Ability(source))).Should().Be(accepted);
        source.IsTapped.Should().Be(accepted);
        payment.IsTapped.Should().Be(accepted);
        game.Services.Stack.IsEmpty.Should().Be(!accepted);
        if (accepted)
        {
            var discarded = game.Record<DiscardedEvent>();
            await game.ResolveAsync();
            discarded.Should().ContainSingle().Which.Card.Name.Should().Be("Island");
        }
    }
}

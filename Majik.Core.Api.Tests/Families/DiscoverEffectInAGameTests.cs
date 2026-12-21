using System.Globalization;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "focused games for an effect before printed-line proof")]
public sealed class DiscoverEffectInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopsAtTheInclusiveLimitAndFinishesAfterBottomingTheMisses(bool accept)
    {
        using var game = new TestGame(seed: 734);
        var oldExile = game.Place(game.Alice, "Grizzly Bears", ZoneType.Exile);
        var sentinel = PutOnTop(game, "Mountain");
        var hit = CreatureOnTop(game, 10);
        var swamp = PutOnTop(game, "Swamp");
        var expensiveCreature = CreatureOnTop(game, 12);
        var plains = PutOnTop(game, "Plains");
        var expensive = CreatureOnTop(game, 11);
        var forest = PutOnTop(game, "Forest");
        ICard[] misses = [forest, expensive, plains, expensiveCreature, swamp];
        var moves = game.Record<CardMovedEvent>();
        var completed = game.Record<KeywordActionEvent>();
        var casts = game.Record<SpellCastEvent>();
        var expectedBottom = misses.ToList();
        using (var sameSeed = new TestGame(seed: 734))
            GameRandomRegistry.ForOrder(sameSeed.Alice).Shuffle(expectedBottom);
        expectedBottom.Should().NotEqual(misses);
        var offers = new List<(ICard[] Library, ICard[] Exile, int Completed)>();
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            offers.Add((game.Alice.Zones.Library.CardsView.ToArray(),
                game.Alice.Zones.Exile.CardsView.ToArray(), completed.Count));
            return accept;
        };
        var libraryAtBottomMoves = new List<ICard[]>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Library)
                libraryAtBottomMoves.Add(game.Alice.Zones.Library.CardsView.ToArray());
        });
        var completions = new List<(ICard[] Library, ZoneType HitZone)>();
        game.Services.EventBus.Subscribe<KeywordActionEvent>(_ =>
        {
            completions.Add((game.Alice.Zones.Library.CardsView.ToArray(), hit.Zone));
        });

        await ResolveEffect(game, 10);

        var offer = Assert.Single(offers);
        offer.Library.Should().Equal(sentinel);
        offer.Exile.Should().BeEquivalentTo([oldExile, .. misses, hit]);
        offer.Completed.Should().Be(0);
        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile)
            .Select(move => move.ArrivedCard).Should().Equal([.. misses, hit]);
        ICard[] expectedLibrary = [sentinel, .. expectedBottom];
        libraryAtBottomMoves.Should().HaveCount(misses.Length);
        foreach (var library in libraryAtBottomMoves)
            library.Should().Equal(expectedLibrary);
        var completion = Assert.Single(completions);
        completion.Library.Should().Equal(expectedLibrary);
        completion.HitZone.Should().Be(accept ? ZoneType.Stack : ZoneType.Hand);
        oldExile.Zone.Should().Be(ZoneType.Exile);
        hit.Zone.Should().Be(accept ? ZoneType.Battlefield : ZoneType.Hand);
        AssertCompleted(game, completed, 10, hit);
        if (accept)
        {
            var cast = Assert.Single(casts);
            Assert.Single(moves, move => move.Card == hit && move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Stack);
            cast.Spell.Card.Should().BeSameAs(hit);
            Assert.IsType<Spell>(cast.Spell).ManaSpent.Total.Should().Be(0);
        }
        else casts.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ExhaustionNamesOnlyTheLastActualExileIfItQualifies(bool hasCards, bool lastIsLand)
    {
        using var game = new TestGame();
        var last = !hasCards ? null : lastIsLand ? PutOnTop(game, "Plains") : CreatureOnTop(game, 11);
        if (hasCards) PutOnTop(game, "Forest");
        game.Script(game.Alice).OtherOptionalAnswer = UnexpectedOffer;
        var completed = game.Record<KeywordActionEvent>();

        await ResolveEffect(game, 10);

        game.Alice.Zones.Library.Count.Should().Be(hasCards ? 2 : 0);
        game.Alice.Zones.Exile.CardsView.Should().BeEmpty();
        game.Alice.Zones.Hand.CardsView.Should().BeEmpty();
        AssertCompleted(game, completed, 10, lastIsLand ? last : null);
        if (!hasCards) GameRandomRegistry.ForOrder(game.Alice).HasDrawn.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, "Ornithopter")]
    [InlineData(int.MaxValue, "Hill Giant")]
    public async Task RuntimeBoundsIncludeZeroAndDoNotOverflow(int amount, string name)
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, name);
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(true);

        await ResolveEffect(game, amount);

        hit.Zone.Should().Be(ZoneType.Battlefield);
        AssertCompleted(game, completed, amount, hit);
    }

    [Fact]
    public async Task ACombinedSplitCardOverTheLimitIsPassedEvenThoughItsSpellsWouldFit()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Grizzly Bears");
        var split = PutOnTop(game, "Fire // Ice");
        SpellManaValue.Of(split).Should().Be(4);
        var completed = game.Record<KeywordActionEvent>();
        game.Script(game.Alice).QueueYesNo(false);

        await ResolveEffect(game, 2);

        AssertCompleted(game, completed, 2, hit);
        game.Alice.Zones.Library.CardsView.Should().Equal(split);
        hit.Zone.Should().Be(ZoneType.Hand);
        GameRandomRegistry.ForOrder(game.Alice).HasDrawn.Should().BeFalse();
    }

    [Theory]
    [InlineData(3, "Birgi, God of Storytelling")]
    [InlineData(5, "Harnfel, Horn of Bounty")]
    public async Task TheProposedModalFaceMustAlsoFitTheBound(int amount, string spellName)
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Birgi, God of Storytelling");
        var original = hit.Ref;
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        var casts = game.Record<SpellCastEvent>();
        var result = await RunAction(game, amount);

        var spell = Assert.Single(casts).Spell;
        spell.Card.Name.Should().Be(spellName);
        result.Amount.Should().Be(amount);
        result.Discovered.Should().Be(new DiscoveredCard(original with { Incarnation = original.Incarnation + 1 }, 3));
        result.Outcome.Should().Be(DiscoverOutcome.Cast);
        result.Cast.Should().Be(new DiscoverCast(spell.Id, ((Card)spell.Card).Ref, amount));
    }

    [Fact]
    public async Task AnUncastableEligibleCardGoesToHandWithoutScanningFarther()
    {
        using var game = new TestGame();
        var next = PutOnTop(game, "Grizzly Bears");
        var hit = PutOnTop(game, "Fling");
        game.Script(game.Alice).OtherOptionalAnswer = UnexpectedOffer;
        var completed = game.Record<KeywordActionEvent>();

        await ResolveEffect(game, 2);

        AssertCompleted(game, completed, 2, hit);
        hit.Zone.Should().Be(ZoneType.Hand);
        next.Zone.Should().Be(ZoneType.Library);
    }

    [Fact]
    public async Task CancellingTheCastAtTargetsPutsTheSameExiledCardIntoHand()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Lightning Bolt");
        var original = hit.Ref;
        var casts = game.Record<SpellCastEvent>();
        var completed = game.Record<KeywordActionEvent>();
        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.OtherTargets = _ => throw new CastCancelledException();

        var result = await RunAction(game, 1);

        script.TargetRequestsSeen.Should().ContainSingle();
        casts.Should().BeEmpty();
        result.Discovered.Should().Be(new DiscoveredCard(original with { Incarnation = original.Incarnation + 1 }, 1));
        result.Outcome.Should().Be(DiscoverOutcome.PutInHand);
        hit.Ref.Incarnation.Should().Be(original.Incarnation + 2);
        game.Alice.Zones.Hand.CardsView.Should().Equal(hit);
        AssertCompleted(game, completed, 1, hit);
    }

    [Fact]
    public async Task RechecksCastLegalityAfterTheAnswer()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Grizzly Bears");
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            game.Place(game.Bob, "Drannith Magistrate");
            return true;
        };

        var result = await RunAction(game, 2);

        casts.Should().BeEmpty();
        result.Outcome.Should().Be(DiscoverOutcome.PutInHand);
        hit.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public async Task ACardReturnedToExileDuringTheOfferIsOutsideTheAction()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Grizzly Bears");
        var land = PutOnTop(game, "Forest");
        var original = hit.Ref;
        var casts = game.Record<SpellCastEvent>();
        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            game.Services.Zones.MoveCard(hit, ZoneType.Exile, ZoneType.Graveyard);
            game.Services.Zones.MoveCard(hit, ZoneType.Graveyard, ZoneType.Exile);
            return true;
        };

        var result = await RunAction(game, 2);

        result.Discovered.Should().Be(new DiscoveredCard(original with { Incarnation = original.Incarnation + 1 }, 2));
        result.Outcome.Should().Be(DiscoverOutcome.None);
        casts.Should().BeEmpty();
        game.Alice.Zones.Library.CardsView.Should().Equal(land);
        game.Alice.Zones.Exile.CardsView.Should().Equal(hit);
    }

    [Fact]
    public async Task WaitsForAReplacementAndContinuesPastTheRedirectedCard()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Grizzly Bears");
        var redirected = PutOnTop(game, "Glory Seeker");
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var completed = game.Record<KeywordActionEvent>();
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == redirected && move.ToZone == ZoneType.Exile, (_, _) => null,
            async (move, _, _) =>
            {
                reached.SetResult();
                await answer.Task;
                return move with { ToZone = ZoneType.Graveyard };
            }, oneShot: true));
        game.Script(game.Alice).QueueYesNo(false);

        var resolution = ResolveEffect(game, 2);
        try
        {
            Assert.Same(reached.Task, await Task.WhenAny(reached.Task, resolution));
            hit.Zone.Should().Be(ZoneType.Library);
            redirected.Zone.Should().Be(ZoneType.Library);
            completed.Should().BeEmpty();
        }
        finally
        {
            answer.TrySetResult();
            await resolution;
        }

        redirected.Zone.Should().Be(ZoneType.Graveyard);
        hit.Zone.Should().Be(ZoneType.Hand);
        AssertCompleted(game, completed, 2, hit);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APreventedOrReturnedTopIsExaminedOnlyOnce(bool returned)
    {
        using var game = new TestGame();
        var next = PutOnTop(game, "Grizzly Bears");
        var land = PutOnTop(game, "Forest");
        var attempts = 0;
        if (returned)
            game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.Card != land || move.ToZone != ZoneType.Exile) return;
                attempts++;
                if (attempts != 1) return;
                game.Services.Zones.MoveCardTo(land, ZoneType.Library);
                game.Alice.Zones.Library.RemoveCard(land);
                game.Alice.Zones.Library.InsertCardAt(0, land);
            });
        else
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == land && move.ToZone == ZoneType.Exile,
                (_, _) => { attempts++; return null; }, oneShot: true));
        var completed = game.Record<KeywordActionEvent>();

        await ResolveEffect(game, 2);

        attempts.Should().Be(1);
        game.Alice.Zones.Library.CardsView.Should().Equal(land, next);
        AssertCompleted(game, completed, 2, returned ? land : null);
    }

    [Fact]
    public async Task AReplacementContributionOfTheSameCardDoesNotCountAsTheDiscoverysExile()
    {
        using var game = new TestGame();
        var hit = PutOnTop(game, "Grizzly Bears");
        var contributed = PutOnTop(game, "Glory Seeker");
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == contributed && move.ToZone == ZoneType.Exile, (_, _) => null,
            async (_, _, context) =>
            {
                await game.Services.Zones.MoveCardToAsync(contributed, ZoneType.Exile, context);
                return null;
            }, oneShot: true)
        {
            ExistingMoveContributionClaim = (_, card) => card == contributed,
        });
        game.Script(game.Alice).QueueYesNo(false);
        var completed = game.Record<KeywordActionEvent>();

        await ResolveEffect(game, 2);

        contributed.Zone.Should().Be(ZoneType.Exile);
        hit.Zone.Should().Be(ZoneType.Hand);
        AssertCompleted(game, completed, 2, hit);
    }

    [Fact]
    public async Task AHandMovePreventedByReplacementLeavesTheHitInTheBottomBatch()
    {
        using var game = new TestGame(seed: 335);
        var sentinel = PutOnTop(game, "Mountain");
        var hit = PutOnTop(game, "Grizzly Bears");
        var land = PutOnTop(game, "Forest");
        var expectations = new List<ICard> { land, hit };
        using (var sameSeed = new TestGame(seed: 335))
            GameRandomRegistry.ForOrder(sameSeed.Alice).Shuffle(expectations);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == hit && move.ToZone == ZoneType.Hand, (_, _) => null, oneShot: true));
        game.Script(game.Alice).QueueYesNo(false);
        var completed = game.Record<KeywordActionEvent>();

        var result = await RunAction(game, 2);

        game.Alice.Zones.Library.CardsView.Should().Equal([sentinel, .. expectations]);
        result.Outcome.Should().Be(DiscoverOutcome.None);
        AssertCompleted(game, completed, 2, hit);
    }

    private static async Task ResolveEffect(TestGame game, int amount)
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"),
            new EffectDef.Discover(new QuantityDef.Fixed(amount)));
        var definition = CardDefinition.Enchantment("Discover fixture", "").WithAbility(frame).Build();
        await game.EnterAsync(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        await game.ResolveAsync();
    }

    private static ValueTask<DiscoverResult> RunAction(TestGame game, int amount) =>
        DiscoverAction.RunAsync(new ResolutionContext(game.Alice, null, game.Context(), []), game.Alice, amount);

    private static bool? UnexpectedOffer() => throw new InvalidOperationException("Unexpected casting offer");

    private static void AssertCompleted(TestGame game, IEnumerable<KeywordActionEvent> events, int amount, Card? card)
    {
        var entry = Assert.Single(events);
        entry.Action.Should().Be(KeywordActionFamilies.Discover);
        entry.Player.Should().BeSameAs(game.Alice);
        entry.Amount.Should().Be(amount);
        entry.Objects.Should().Equal(card is null ? [] : [card]);
    }

    private static Card CreatureOnTop(TestGame game, int value)
    {
        var cost = "{" + value.ToString(CultureInfo.InvariantCulture) + "}";
        var definition = CardDefinition.Creature("Creature fixture", cost, 3, 3).Build();
        return PutOnTop(game, (Card)DefinitionBuild.Build(definition, game.Alice));
    }

    private static Card PutOnTop(TestGame game, string name) => PutOnTop(game, (Card)game.Game.CreateCard(game.Alice, name));

    private static Card PutOnTop(TestGame game, Card card)
    {
        game.Place(game.Alice, card, ZoneType.Library);
        game.Alice.Zones.Library.RemoveCard(card);
        game.Alice.Zones.Library.InsertCardAt(0, card);
        return card;
    }
}

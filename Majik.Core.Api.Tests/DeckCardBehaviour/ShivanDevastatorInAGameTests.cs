using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class ShivanDevastatorInAGameTests
{
    private const string Dragon = "Shivan Devastator";
    private const string Commander = "Lathliss, Dragon Queen";

    [Theory]
    [InlineData(0, "R")]
    [InlineData(3, "3R")]
    [Validates(Dragon, 2)]
    public async Task TheAnnouncedXIsUsedForEntryBeforeStateBasedActions(int x, string mana)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Dragon, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.CastForX(game, game.Alice, card, x, mana);
        game.Alice.ManaPool.Total.Should().Be(0);

        await game.ResolveAsync();

        var entry = Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Battlefield);
        entry.FromZone.Should().Be(ZoneType.Stack);
        entry.CastX.Should().Be(x);
        if (x == 0)
        {
            card.Zone.Should().Be(ZoneType.Graveyard, "a 0/0 is put into the graveyard (CR 704.5f)");
            var death = Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.FromZone == ZoneType.Battlefield);
            death.LastKnown.Should().NotBeNull();
            death.LastKnown!.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
            (death.LastKnown.Power, death.LastKnown.Toughness).Should().Be((0, 0));
        }
        else
        {
            card.Zone.Should().Be(ZoneType.Battlefield);
            AssertStats(card, x);
        }
    }

    [Theory]
    [InlineData(2, "Grizzly Bears", false)]
    [InlineData(2, "Storm Crow", true)]
    [InlineData(2, "Giant Spider", true)]
    [InlineData(4, "Grizzly Bears", false)]
    [InlineData(4, "Storm Crow", true)]
    [InlineData(4, "Giant Spider", true)]
    [Validates(Dragon, 1)]
    public async Task ItAttacksTheTurnItWasCastAndOnlyFlyingOrReachCanBlock(int seats, string blockerName, bool legal)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: extra, dave: extra);
        var caster = game.Players[seats == 4 ? 3 : 0];
        var defender = game.Bob;
        game.SetTurn(caster);
        var card = (Permanent)game.Place(caster, Dragon, ZoneType.Hand);
        var blocker = (Permanent)game.Place(defender, blockerName);
        var attacks = game.Record<CreatureAttacksEvent>();
        var blocks = game.Record<CreatureBlocksEvent>();
        var damage = game.Record<CombatDamageDealtEvent>();
        await ScenarioKit.CastForX(game, caster, card, 3, "3R");
        await game.ResolveAsync();
        AssertStats(card, 3);
        card.HasSummoningSickness.Should().BeTrue();
        var offered = false;
        game.Script(caster).QueueAttackers(eligible =>
        {
            offered = eligible.Contains(card);
            return offered ? new CombatPlan([new AttackerDeclaration(card, defender)]) : CombatPlan.None;
        });
        game.Script(defender).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, card)]));

        using var faults = EngineDiagnostics.Collect();
        await game.PlayOnAsync(caster, turn: 1, lastTurn: 1);

        var fought = new CombatKeywordLinesInAGameTests.Fought(attacks, blocks, damage, faults.Faults);
        if (!legal) fought.AcknowledgeFlyingRefusal(defender, blocker.Name, Dragon);
        offered.Should().BeTrue("haste permits a same-turn attack (CR 702.10b)");
        Assert.Same(defender, Assert.Single(attacks).DefendingPlayer);
        fought.Attacked(card).Should().BeTrue();
        fought.Blocked(blocker, card).Should().Be(legal, "flying permits flying or reach blockers (CR 702.9b)");
        fought.DealtBy(card, legal ? blocker : defender).Should().Be(3);
        fought.Refused.Should().HaveCount(legal ? 0 : 1);
        defender.LifeTotal.Should().Be(legal ? 20 : 17);
        game.Players.Where(player => !ReferenceEquals(player, defender)).Should().OnlyContain(player => player.LifeTotal == 20);
    }

    [Fact]
    [Validates(Dragon, 2)]
    public async Task ASpellCopyKeepsItsXAndNoncastReentryUsesZero()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Dragon, ZoneType.Hand);
        var moves = game.Record<CardMovedEvent>();
        var spell = await ScenarioKit.CastForX(game, game.Alice, card, 3, "3R");
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, spell, game.Bob);
        await game.ResolveAsync();

        var token = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Bob.Zones.Battlefield.CardsView));
        token.Name.Should().Be(Dragon);
        token.IsToken.Should().BeTrue();
        token.Controller.Should().BeSameAs(game.Bob);
        token.HasEffectiveKeyword("Flying").Should().BeTrue();
        token.HasEffectiveKeyword("Haste").Should().BeTrue();
        AssertStats(token, 3);
        AssertStats(card, 3);
        Assert.Single(moves, move => ReferenceEquals(move.Card, token) && move.ToZone == ZoneType.Battlefield)
            .CastX.Should().Be(3, "the copied permanent spell carries the announced X (CR 707.10)");

        var castPermanent = card.Ref;
        game.Services.Zones.MoveCardTo(card, ZoneType.Exile);
        await game.Services.Zones.MoveCardToAsync(card, ZoneType.Battlefield,
            ResolutionContext.For(game.Alice, null, game.Context(), null), game.Alice);
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard, "a permanent arriving without a cast has X = 0 (CR 107.3m, 704.5f)");
        var reentry = Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.FromZone == ZoneType.Exile);
        reentry.ToZone.Should().Be(ZoneType.Battlefield);
        reentry.CastX.Should().BeNull();
        var original = game.Game.LastKnown(castPermanent);
        original.Should().NotBeNull();
        original!.Status.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        (original.Power, original.Toughness).Should().Be((3, 3));
        var death = Assert.Single(moves, move => ReferenceEquals(move.Card, card) && move.ToZone == ZoneType.Graveyard);
        death.Departed!.Ref.Should().NotBe(castPermanent);
        death.Departed.Status.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        (death.Departed.Power, death.Departed.Toughness).Should().Be((0, 0));
        AssertStats(token, 3);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCompleteCardIsAdmittedAndCastsInAPlayersCommanderGame(int seats)
    {
        var cards = EmbeddedCardRepository.Shared;
        DeckListEntry[] deck = [new(Commander, 1, IsCommander: true), new(Dragon, 1), new("Mountain", 98)];
        CardPlayability.RefusedIn([Dragon], cards, seats).Should().BeEmpty();
        DeckCheck.Problems(deck, [], GameFormat.Commander, cards, seats).Should().BeEmpty();
        var owner = new TestSeat(Deck: [Dragon, .. Enumerable.Repeat("Mountain", 98)], Commanders: [Commander]);
        var opponent = new TestSeat(Deck: Enumerable.Repeat("Mountain", 99).ToArray(), Commanders: [Commander]);
        var extra = seats == 4 ? opponent : null;
        using var game = new TestGame(owner, opponent, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var card = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Library.CardsView, card => card.Name == Dragon));
        game.Services.Zones.MoveCardTo(card, ZoneType.Hand);

        await ScenarioKit.CastForX(game, game.Alice, card, 3, "3R");
        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Battlefield);
        AssertStats(card, 3);
    }

    private static void AssertStats(Permanent card, int x)
    {
        card.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(x);
        (card.GetEffectivePower(), card.GetEffectiveToughness()).Should().Be((x, x));
    }
}

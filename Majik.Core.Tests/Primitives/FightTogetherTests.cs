using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Primitives;

public sealed class FightTogetherTests
{
    [Fact]
    public async Task EveryFightIsMarkedBeforeTheFirstDamageEvent()
    {
        using var game = new TestGame();
        var first = Place(game, game.Alice, "First", 3, 3);
        var mate = Place(game, game.Bob, "Mate", 2, 3);
        var next = Place(game, game.Alice, "Next", 4, 4);
        var last = Place(game, game.Bob, "Last", 5, 4);
        var seen = new List<(int First, int Mate, int Next, int Last)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(_ => seen.Add((first.Damage, mate.Damage, next.Damage, last.Damage)));
        var damage = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();

        await Fx.FightTogetherAsync([new(new(first), new(mate)), new(new(next), new(last))], new(game.Alice, null, null, []));

        seen.Should().Equal((2, 3, 5, 4), (2, 3, 5, 4), (2, 3, 5, 4), (2, 3, 5, 4));
        damage.Select(hit => (hit.SourceCard, hit.TargetCard, hit.Amount)).Should().BeEquivalentTo(
            new[] { ((ICard)first, (ICard)mate, 3), (mate, first, 2), (next, last, 4), (last, next, 5) });
        damage.Should().OnlyContain(hit => hit.DamageType != DamageType.Combat
            && hit.ExplicitSource!.Object == ((Card)hit.SourceCard!).Ref);
        fights.Should().HaveCount(2);
        fights[0].Objects.Should().Equal(first, mate);
        fights[1].Objects.Should().Equal(next, last);
        new[] { first, mate, next, last }.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    [Fact]
    public async Task PreventionDeathtouchLifelinkAndNonpositivePowerUseTheSharedDamageRules()
    {
        using var game = new TestGame();
        var protectedCreature = Place(game, game.Bob, "Protected", 0, 6);
        var other = Place(game, game.Bob, "Other", -1, 6);
        var blocked = Place(game, game.Alice, "Blocked", 1, 3, "Deathtouch", "Lifelink");
        var unblocked = Place(game, game.Alice, "Unblocked", 2, 3, "Deathtouch", "Lifelink");
        game.Services.Replacements.Register(new FiniteDamageShield(protectedCreature, 1));
        var events = game.Record<DamageDealtEvent>();

        var fighters = await Fx.FightTogetherAsync([new(new(blocked), new(protectedCreature)), new(new(unblocked), new(other))],
            new(game.Alice, null, null, []));

        fighters.Should().Equal(blocked.Ref, protectedCreature.Ref, unblocked.Ref, other.Ref);
        var hit = events.Should().ContainSingle().Subject;
        hit.SourceCard.Should().BeSameAs(unblocked);
        hit.TargetCard.Should().BeSameAs(other);
        hit.Amount.Should().Be(2);
        protectedCreature.Damage.Should().Be(0);
        protectedCreature.MarkedForDestructionByDeathtouch.Should().BeFalse();
        other.MarkedForDestructionByDeathtouch.Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public async Task OnlyCurrentCreatureObjectsFightAndASelfFightDealsOneHit()
    {
        using var game = new TestGame();
        var self = Place(game, game.Alice, "Self", 2, 9);
        var stale = Place(game, game.Alice, "Stale", 4, 4);
        var other = Place(game, game.Bob, "Other", 3, 4);
        var noncreature = (Permanent)game.Place(game.Bob, "Forest");
        var original = new Fx.Fighter(stale);
        game.Services.Zones.MoveCard(stale, ZoneType.Battlefield, ZoneType.Exile);
        game.Services.Zones.MoveCard(stale, ZoneType.Exile, ZoneType.Battlefield);
        var events = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();

        var fighters = await Fx.FightTogetherAsync([new(original, new(other)), new(new(noncreature), new(other)), new(new(self), new(self))],
            new(game.Alice, null, null, []));

        fighters.Should().Equal(self.Ref);
        stale.Ref.Should().NotBe(original.Object);
        events.Should().ContainSingle().Which.Amount.Should().Be(4);
        fights.Should().ContainSingle().Which.Objects.Should().Equal(self, self);
        (self.Damage, stale.Damage, other.Damage).Should().Be((4, 0, 0));
    }

    [Fact]
    public async Task TurningFaceUpKeepsTheFighterAndUsesItsCurrentPower()
    {
        using var game = new TestGame();
        var other = Place(game, game.Alice, "Other", 1, 5);
        var giant = (Creature)game.Place(game.Bob, "Hill Giant", ZoneType.Library);
        await ManifestEffect.ResolveAsync(game.Bob, new(game.Bob, null, null, []));
        var wrapper = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.IsFaceDown);
        var named = new Fx.Fighter(wrapper);
        wrapper.TryTurnFaceUp().Should().BeSameAs(giant);
        giant.Ref.Should().Be(named.Object);
        var fights = game.Record<KeywordActionEvent>();

        await Fx.FightTogetherAsync([new(named, new(other))], new(game.Alice, null, null, []));

        fights.Should().ContainSingle().Which.Objects.Should().Equal(giant, other);
        (giant.Damage, other.Damage).Should().Be((1, 3));
    }

    [Fact]
    public async Task ADepartedFighterCancelsAlreadyPreparedReplacementConsequencesForItsPairOnly()
    {
        using var game = new TestGame(carol: new());
        var first = Place(game, game.Alice, "First", 3, 4);
        var mate = Place(game, game.Bob, "Mate", 2, 4);
        var next = Place(game, game.Alice, "Next", 3, 4);
        var last = Place(game, game.Carol, "Last", 2, 4);
        var deferred = new List<string>();
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetCreature == first,
            (hit, _) =>
            {
                hit.InItsPlace(deferred, static effects => effects.Add("instead"));
                hit.Afterwards(() => deferred.Add("cancelled pair"));
                return null;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetCreature == mate, (hit, _) => hit,
            async (hit, _, context) =>
            {
                await game.Services.Zones.MoveCardAsync(mate, ZoneType.Battlefield, ZoneType.Exile, context);
                await game.Services.Zones.MoveCardAsync(mate, ZoneType.Exile, ZoneType.Battlefield, context);
                return hit;
            }));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetCreature == last,
            (hit, _) =>
            {
                hit.Afterwards(() => deferred.Add("surviving pair"));
                return hit;
            }));
        var events = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();
        var oldMate = mate.Ref;

        await Fx.FightTogetherAsync([new(new(first), new(mate)), new(new(next), new(last))],
            new(game.Alice, null, game.Context(), []));

        deferred.Should().Equal("surviving pair");
        mate.Ref.Should().NotBe(oldMate);
        (first.Damage, mate.Damage, next.Damage, last.Damage).Should().Be((0, 0, 2, 3));
        events.Should().HaveCount(2);
        fights.Should().ContainSingle().Which.Objects.Should().Equal(next, last);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AFiniteShieldAccountsForAllHitsAndSpendsOnlyOnSurvivingPairs(bool shared, bool cancelFirst)
    {
        using var game = new TestGame(carol: new());
        var bear = Place(game, game.Alice, "Bear", 1, 6);
        var first = Place(game, game.Bob, "First", 2, 6);
        var second = Place(game, game.Carol, "Second", 2, 6);
        var pool = cancelFirst ? 4 : 3;
        IFiniteDamagePrevention shield = shared
            ? new UnboundFinitePrevention(pool)
            : new FiniteDamageShield(bear, pool);
        game.Services.Replacements.Register(shield);
        if (!shared && !cancelFirst) game.Script(game.Alice).QueueX(2);
        if (cancelFirst)
        {
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (hit, _) => hit.TargetCreature == first, (hit, _) => hit,
                async (hit, _, context) =>
                {
                    // The two hits against Bear have reserved the pool. The
                    // first pair is now invalid, before the last hit is judged.
                    shield.RemainingPool.Should().Be(pool);
                    await game.Services.Zones.MoveCardAsync(first, ZoneType.Battlefield, ZoneType.Exile, context);
                    return hit;
                }));
        }
        var fights = game.Record<KeywordActionEvent>();

        await Fx.FightTogetherAsync([new(new(bear), new(first)), new(new(bear), new(second))],
            new(game.Alice, null, game.Context(), []));

        fights.Should().HaveCount(cancelFirst ? 1 : 2);
        bear.Damage.Should().Be(cancelFirst ? 0 : 1);
        first.Damage.Should().Be(cancelFirst ? 0 : 1);
        second.Damage.Should().Be(cancelFirst && shared ? 0 : 1);
        shield.RemainingPool.Should().Be(cancelFirst ? shared ? 1 : 2 : 0);
    }

    [Fact]
    public async Task ACommittedOneShotPreventsOnlyOneRedirectedHitAndItsRiderRunsOnce()
    {
        using var game = new TestGame(carol: new());
        var first = Place(game, game.Alice, "First", 1, 6);
        var mate = Place(game, game.Bob, "Mate", 2, 6);
        var next = Place(game, game.Alice, "Next", 1, 6);
        var last = Place(game, game.Carol, "Last", 3, 6);
        var bus = game.Services.Replacements;
        bus.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetCreature == first || hit.TargetCreature == next,
            (hit, _) => hit with { TargetPlayer = game.Alice, TargetCreature = null }));
        var prevented = new List<int>();
        bus.Register(new PreventNextDamageFromChosenSourceShield(game.Alice, (amount, _) =>
        {
            prevented.Add(amount);
            DamageFunnel.Deal(game.Alice, 1, mate, bus: bus);
        }));
        var damage = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();

        await Fx.FightTogetherAsync([new(new(first), new(mate)), new(new(next), new(last))],
            new(game.Alice, null, game.Context(), []));

        prevented.Should().Equal(2);
        game.Alice.LifeTotal.Should().Be(16);
        fights.Should().HaveCount(2);
        damage.Where(hit => hit.TargetPlayer == game.Alice).Select(hit => (hit.SourceCard, hit.Amount))
            .Should().Equal((last, 3), (mate, 1));
    }

    [Fact]
    public async Task ADepartedRedirectedObjectReleasesItsReservationWithoutCancellingTheOriginalFight()
    {
        using var game = new TestGame(carol: new(), dave: new());
        var first = Place(game, game.Alice, "First", 1, 6);
        var mate = Place(game, game.Bob, "Mate", 4, 6);
        var next = Place(game, game.Alice, "Next", 1, 6);
        var last = Place(game, game.Carol, "Last", 2, 6);
        var redirected = Place(game, game.Players[3], "Redirected", 0, 6);
        var bus = game.Services.Replacements;
        bus.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.Source == mate && hit.TargetCreature == first,
            (hit, _) => hit with { TargetCreature = redirected }, step: ReplacementStep.SelfReplacement));
        var shield = new UnboundFinitePrevention(4);
        bus.Register(shield);
        var departures = 0;
        bus.Register(new LambdaReplacement<DamageIntent>(
            (hit, _) => hit.TargetCreature == mate && redirected.Zone == ZoneType.Battlefield,
            (hit, _) => hit,
            async (hit, _, context) =>
            {
                departures++;
                await game.Services.Zones.MoveCardAsync(redirected, ZoneType.Battlefield, ZoneType.Exile, context);
                return hit;
            }));
        var damage = game.Record<DamageDealtEvent>();
        var fights = game.Record<KeywordActionEvent>();

        await Fx.FightTogetherAsync([new(new(first), new(mate)), new(new(next), new(last))],
            new(game.Alice, null, game.Context(), []));

        departures.Should().Be(1);
        redirected.Zone.Should().Be(ZoneType.Exile);
        fights.Should().HaveCount(2);
        damage.Should().BeEmpty();
        shield.RemainingPool.Should().Be(0);
    }

    private static Creature Place(TestGame game, Player owner, string name, int power, int toughness, params string[] keywords)
    {
        var creature = new Creature(name, "{G}", power, toughness);
        game.Place(owner, creature);
        foreach (var word in keywords) creature.AddAbility(new KeywordAbility(word, creature, owner));
        return creature;
    }
}

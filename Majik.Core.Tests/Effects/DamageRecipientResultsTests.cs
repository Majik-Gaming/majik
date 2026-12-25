using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #6121 — what damage does to each kind of recipient, whatever deals it (CR 120.3): a player loses life, or gets poison
/// counters from an infect source (a, b); a planeswalker loses loyalty (c); a creature has -1/-1 counters put on it by a
/// wither or infect source, else the damage is marked (d, e); a battle loses defense counters (h); lifelink gains
/// life besides (f); deathtouch (702.2b) matters on a creature. A permanent that is several of these takes every result
/// that its current types call for, whichever class the engine built it as (CR 120.3c, 120.3e, 613.1d, 712.6d).
/// </summary>
public sealed class DamageRecipientResultsTests : IDisposable
{
    private readonly TestGame _game = new();

    public void Dispose() => _game.Dispose();

    public enum Kind { None, Wither, Infect, Deathtouch, Lifelink }

    private Creature Source(Kind kind)
    {
        var source = new Creature("Source", "{1}{G}", 2, 2);
        source.SetOwner(_game.Alice);
        source.SetController(_game.Alice);
        _game.Place(_game.Alice, source);
        if (kind != Kind.None) source.AddAbility(new KeywordAbility(kind.ToString(), source: source, controller: _game.Alice));
        return source;
    }

    private static int Minus(Permanent p) => p.Counters.Count(CounterType.MinusOneMinusOne);

    // ---- a player (CR 120.3a, 120.3b) -------------------------------------------------------------------------

    [Theory]
    [InlineData(Kind.None, 17, 0, 20)]
    [InlineData(Kind.Deathtouch, 17, 0, 20)]
    [InlineData(Kind.Wither, 17, 0, 20)]
    [InlineData(Kind.Infect, 20, 3, 20)]
    [InlineData(Kind.Lifelink, 17, 0, 23)]
    public void APlayer_LosesLife_OrGetsPoison_AndALifelinkSourceGainsAsMuch(Kind kind, int life, int poison, int sourceLife)
    {
        var dealt = DamageFunnel.Deal(_game.Bob, 3, Source(kind));

        dealt.Should().Be(3);
        (_game.Bob.LifeTotal, _game.Bob.PoisonCounters, _game.Alice.LifeTotal).Should().Be((life, poison, sourceLife));
    }

    // ---- a planeswalker (CR 120.3c): loyalty only, whatever the source has -------------------------------------

    [Theory]
    [InlineData(Kind.None, 0)]
    [InlineData(Kind.Infect, 0)]
    [InlineData(Kind.Wither, 0)]
    [InlineData(Kind.Deathtouch, 0)]
    [InlineData(Kind.Lifelink, 3)]
    public void APlaneswalker_LosesLoyalty_AndNothingIsMarkedOnIt(Kind kind, int gained)
    {
        var walker = _game.Place(_game.Bob, new Planeswalker("Test Walker", "{2}{W}", 5));

        DamageFunnel.Deal(walker, 3, Source(kind));

        walker.Loyalty.Should().Be(2);
        (walker.MarkedDamage, Minus(walker)).Should().Be((0, 0));
        walker.MarkedForDestructionByDeathtouch.Should().BeFalse("a planeswalker that is no creature is not destroyed by deathtouch");
        _game.Alice.LifeTotal.Should().Be(20 + gained);
    }

    // ---- a battle (CR 120.3h): defense only, whatever the source has --------------------------------------------

    [Theory]
    [InlineData(Kind.None)]
    [InlineData(Kind.Infect)]
    [InlineData(Kind.Wither)]
    [InlineData(Kind.Deathtouch)]
    [InlineData(Kind.Lifelink)]
    public void ABattle_LosesDefense_AndNothingIsMarkedOnIt(Kind kind)
    {
        var battle = (Permanent)_game.Place(_game.Bob, "Invasion of Gobakhan // Lightshield Array");
        var before = battle.Counters.Count(CounterType.Defense);
        before.Should().BeGreaterThan(2, "it was placed with its printed defense");
        var seen = new List<DamageIntent>();
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((i, _) => { seen.Add(i); return false; }, (i, _) => i, tag: "seen"));

        DamageFunnel.Deal(battle, 2, Source(kind)).Should().Be(2);

        battle.Counters.Count(CounterType.Defense).Should().Be(before - 2, "CR 120.3h");
        (battle.MarkedDamage, Minus(battle), battle.MarkedForDestructionByDeathtouch).Should().Be((0, 0, false));
        _game.Alice.LifeTotal.Should().Be(kind == Kind.Lifelink ? 22 : 20);
        seen.Should().ContainSingle().Which.TargetBattle.Should().BeSameAs(battle);
    }

    // ---- a creature (CR 120.3d, 120.3e, 702.2b) -----------------------------------------------------------------

    [Theory]
    [InlineData(Kind.None, 3, 0, false, 0)]
    [InlineData(Kind.Wither, 0, 3, false, 0)]
    [InlineData(Kind.Infect, 0, 3, false, 0)]
    [InlineData(Kind.Deathtouch, 3, 0, true, 0)]
    [InlineData(Kind.Lifelink, 3, 0, false, 3)]
    public void ACreature_IsMarkedOrGetsMinusCounters_AndDeathtouchFlagsIt(Kind kind, int marked, int minus, bool deathtouch, int gained)
    {
        var bear = _game.Place(_game.Bob, new Creature("Colossal Dreadmaw", "{4}{G}{G}", 6, 6));

        DamageFunnel.Deal(bear, 3, Source(kind));

        (bear.MarkedDamage, Minus(bear), bear.MarkedForDestructionByDeathtouch).Should().Be((marked, minus, deathtouch));
        _game.Alice.LifeTotal.Should().Be(20 + gained);
    }

    // ---- a planeswalker that is also a creature, of the planeswalker class (CR 120.3c + 120.3e; #3664) ----------

    private Planeswalker CreatureWalker()
    {
        var walker = _game.Place(_game.Bob, new Planeswalker("Animated Walker", "{3}", 5));
        _game.Services.Effects.Register(TypeEffects.Animation(walker, []));
        _game.Services.Effects.Register(PtEffects.AnimatedBasePt(walker, 3, 6));
        walker.IsEffectivelyCreature().Should().BeTrue();
        return walker;
    }

    [Theory]
    [InlineData(Kind.None, 3, 0, false)]
    [InlineData(Kind.Wither, 0, 3, false)]
    [InlineData(Kind.Infect, 0, 3, false)]
    [InlineData(Kind.Deathtouch, 3, 0, true)]
    [InlineData(Kind.Lifelink, 3, 0, false)]
    public void ACreatureThatIsAPlaneswalker_LosesLoyalty_AndIsAlsoMarkedOrGetsMinusCounters(Kind kind, int marked, int minus, bool deathtouch)
    {
        var walker = CreatureWalker();
        var before = walker.Loyalty;

        DamageFunnel.Deal(walker, 3, Source(kind));

        walker.Loyalty.Should().Be(before - 3, "damage to a planeswalker removes loyalty whatever the source has (CR 120.3c)");
        _game.Alice.LifeTotal.Should().Be(kind == Kind.Lifelink ? 23 : 20);
        (walker.MarkedDamage, Minus(walker), walker.MarkedForDestructionByDeathtouch).Should().Be((marked, minus, deathtouch));
    }

    // ---- the same, built as another class: a creature with a loyalty body (CR 712.6d) -------------------------------

    private Creature CreatureWithALoyaltyBody()
    {
        var flipped = new Creature("Flipwalker", "{3}", 2, 6);
        flipped.AddCardType(CardType.Planeswalker);
        flipped.SetTransientLoyalty(5);
        _game.Place(_game.Bob, flipped);
        flipped.IsEffectivelyCreature().Should().BeTrue();
        flipped.IsEffectivePlaneswalker().Should().BeTrue();
        return flipped;
    }

    [Theory]
    [InlineData(Kind.None, 3, 0, false)]
    [InlineData(Kind.Wither, 0, 3, false)]
    [InlineData(Kind.Infect, 0, 3, false)]
    [InlineData(Kind.Deathtouch, 3, 0, true)]
    [InlineData(Kind.Lifelink, 3, 0, false)]
    public void ACreatureWithALoyaltyBody_TakesTheSameResults_AsOneOfThePlaneswalkerClass(Kind kind, int marked, int minus, bool deathtouch)
    {
        var flipped = CreatureWithALoyaltyBody();
        var before = flipped.GetEffectiveLoyalty();

        DamageFunnel.Deal(flipped, 3, Source(kind));

        flipped.GetEffectiveLoyalty().Should().Be(before - 3, "loyalty (CR 120.3c)");
        _game.Alice.LifeTotal.Should().Be(kind == Kind.Lifelink ? 23 : 20);
        (flipped.MarkedDamage, Minus(flipped), flipped.MarkedForDestructionByDeathtouch).Should().Be((marked, minus, deathtouch));
    }

    [Fact]
    public void ACreatureWithALoyaltyBody_IsOneIntent_ThatNamesBothItsCreatureAndItsPlaneswalkerFace()
    {
        var flipped = CreatureWithALoyaltyBody();
        var seen = new List<DamageIntent>();
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((i, _) => { seen.Add(i); return false; }, (i, _) => i, tag: "seen"));

        DamageFunnel.Deal(flipped, 3, Source(Kind.None));

        var intent = seen.Should().ContainSingle("one damage event, one intent").Subject;
        intent.TargetCreature.Should().BeSameAs(flipped);
        intent.TargetPlaneswalker.Should().BeSameAs(flipped, "a prevention or replacement of damage to planeswalkers sees it too (CR 120.3c)");
    }

    [Fact]
    public void ACreatureThatIsAPlaneswalker_IsOneIntent_ThatNamesBoth_OfThePlaneswalkerClassToo()
    {
        var walker = CreatureWalker();
        var seen = new List<DamageIntent>();
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>((i, _) => { seen.Add(i); return false; }, (i, _) => i, tag: "seen"));

        DamageFunnel.Deal(walker, 3, Source(Kind.None));

        var intent = seen.Should().ContainSingle().Subject;
        intent.TargetCreature.Should().BeSameAs(walker);
        intent.TargetPlaneswalker.Should().BeSameAs(walker);
    }

    [Theory]
    [InlineData(Kind.None)]
    [InlineData(Kind.Lifelink)]
    [InlineData(Kind.Deathtouch)]
    [InlineData(Kind.Infect)]
    [InlineData(Kind.Wither)]
    public void BattleWithAnotherType_TakesBothResultsOnce(Kind kind)
    {
        var source = Source(kind);
        var hits = _game.Record<DamageDealtEvent>();
        foreach (var other in new[] { CardType.Creature, CardType.Planeswalker })
        {
            var battle = (Permanent)_game.Place(_game.Bob, "Invasion of Gobakhan // Lightshield Array");
            _game.Services.Effects.Register(TypeEffects.AddType(battle, other));
            if (other == CardType.Planeswalker)
                Majik.Core.Services.CountersService.Add(battle, CounterType.Loyalty, 5, replacements: null);
            var before = battle.Counters.Count(CounterType.Defense);
            var intent = DamageFunnel.IntentFor(battle, 2, source, combat: false)!;
            intent.TargetBattle.Should().BeSameAs(battle);
            var creature = other == CardType.Creature;
            (creature ? intent.TargetCreature : intent.TargetPlaneswalker).Should().BeSameAs(battle);

            DamageFunnel.Deal(battle, 2, source).Should().Be(2);

            battle.Counters.Count(CounterType.Defense).Should().Be(before - 2);
            battle.Counters.Count(CounterType.Loyalty).Should().Be(creature ? 0 : 3);
            var counters = kind is Kind.Infect or Kind.Wither;
            battle.MarkedDamage.Should().Be(creature && !counters ? 2 : 0);
            Minus(battle).Should().Be(creature && counters ? 2 : 0);
            battle.MarkedForDestructionByDeathtouch.Should().Be(creature && kind == Kind.Deathtouch);
            hits.Should().ContainSingle(e => e.TargetCard == battle && e.Amount == 2);
        }
        _game.Alice.LifeTotal.Should().Be(kind == Kind.Lifelink ? 24 : 20);
    }

    [Theory]
    [InlineData(Kind.Wither)]
    [InlineData(Kind.Infect)]
    public void PartialPrevention_LeavesOneHitOneTriggerAndOneGain(Kind kind)
    {
        using var scope = _game.Game.EnterScope();
        var walker = CreatureWalker();
        var source = Source(kind);
        source.AddAbility(new KeywordAbility("Deathtouch", source, _game.Alice));
        source.AddAbility(new KeywordAbility("Lifelink", source, _game.Alice));
        var shield = new PreventNextNDamageToCreatureShield(walker, 1);
        _game.Services.Replacements.Register<DamageIntent>(shield);
        var trigger = new TriggeredAbility(walker, _game.Bob, Triggers.DamageReceived());
        _game.Services.Triggers.RegisterTriggeredAbility(trigger);
        var fires = _game.Record<TriggeredAbilityTriggeredEvent>();
        var hits = _game.Record<DamageDealtEvent>();
        var gains = _game.Record<LifeChangedEvent>();

        DamageFunnel.Deal(walker, 3, source).Should().Be(2);

        shield.RemainingPool.Should().Be(0);
        (walker.Loyalty, walker.MarkedDamage, Minus(walker)).Should().Be((3, 0, 2));
        walker.MarkedForDestructionByDeathtouch.Should().BeTrue();
        var hit = hits.Should().ContainSingle().Which;
        hit.Amount.Should().Be(2);
        fires.Should().ContainSingle(e => e.Ability == trigger).Which.TriggeringEvent.Should().BeSameAs(hit);
        gains.Should().ContainSingle();
        _game.Alice.LifeTotal.Should().Be(22);
    }

    [Fact]
    public void OneTypeSpecificReplacement_ChangesTheWholeHitOnce()
    {
        var walker = CreatureWalker();
        var amounts = new List<int>();
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (i, _) => i.TargetPlaneswalker == walker,
            (i, _) => { amounts.Add(i.Amount); return i with { Amount = i.Amount + 1 }; }, tag: "increase"));
        var hits = _game.Record<DamageDealtEvent>();

        DamageFunnel.Deal(walker, 2, Source(Kind.Lifelink));

        amounts.Should().Equal(2);
        hits.Should().ContainSingle().Which.Amount.Should().Be(3);
        (walker.Loyalty, walker.MarkedDamage, _game.Alice.LifeTotal).Should().Be((2, 3, 23));
    }

    [Theory]
    [InlineData(CardType.Battle)]
    [InlineData(CardType.Planeswalker)]
    public void LegacyInfectReplacement_LeavesOverlappingResultsToTheFunnel(CardType type)
    {
        var legacy = InfectDamageReplacement.RegisterGlobal(_game.Services.Replacements);
        var target = type == CardType.Battle
            ? (Permanent)_game.Place(_game.Bob, "Invasion of Gobakhan // Lightshield Array")
            : CreatureWalker();
        if (type == CardType.Battle) _game.Services.Effects.Register(TypeEffects.Animation(target, []));
        var counter = type == CardType.Battle ? CounterType.Defense : CounterType.Loyalty;
        var before = target.Counters.Count(counter);
        var source = Source(Kind.Infect);
        var intent = DamageFunnel.IntentFor(target, 2, source, combat: false)!;
        legacy.Preview(intent, []).Should().BeSameAs(intent);

        DamageFunnel.Deal(target, 2, source).Should().Be(2);

        (target.Counters.Count(counter), Minus(target), target.MarkedDamage).Should().Be((before - 2, 2, 0));
    }

    [Fact]
    public void FormerCreature_WithNoRecipientType_TakesNoDamage()
    {
        var bear = _game.Place(_game.Bob, new Creature("Bear", "{2}", 2, 2));
        _game.Services.Effects.Register(TypeEffects.NotACreature(bear));
        var hits = _game.Record<DamageDealtEvent>();

        DamageFunnel.Deal(bear, 2, Source(Kind.Lifelink)).Should().Be(0, "CR 120.1a");

        hits.Should().BeEmpty();
        (bear.MarkedDamage, _game.Alice.LifeTotal).Should().Be((0, 20));
    }
}

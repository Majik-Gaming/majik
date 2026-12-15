using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #6121 — what damage does to each kind of recipient, whatever deals it (CR 120.3): a player loses life, or gets poison
/// counters from an infect source (a, b); a planeswalker loses loyalty (c); a creature has -1/-1 counters put on it by a
/// wither or infect source, else the damage is marked (d, e); a battle loses defense counters (g, h); lifelink gains
/// life besides (f); deathtouch (702.2b) matters on a creature. A permanent that is several of these takes every result
/// that its current types call for, whichever class the engine built it as (CR 120.3c, 120.3e, 613.1d, 711).
/// </summary>
public class DamageRecipientResultsTests
{
    private readonly TestGame _game = new();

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
        // Kaito, Bane of Nightmares is a creature during its controller's turn, while it has a loyalty counter.
        var kaito = (Planeswalker)_game.Place(_game.Alice, "Kaito, Bane of Nightmares");
        kaito.IsEffectivelyCreature().Should().BeTrue("the fixture is a creature now");
        kaito.IsEffectivePlaneswalker().Should().BeTrue();
        return kaito;
    }

    [Theory]
    [InlineData(Kind.None, 3, 0, false)]
    [InlineData(Kind.Wither, 0, 3, false)]
    [InlineData(Kind.Infect, 0, 3, false)]
    [InlineData(Kind.Deathtouch, 3, 0, true)]
    public void ACreatureThatIsAPlaneswalker_LosesLoyalty_AndIsAlsoMarkedOrGetsMinusCounters(Kind kind, int marked, int minus, bool deathtouch)
    {
        var walker = CreatureWalker();
        var before = walker.Loyalty;

        DamageFunnel.Deal(walker, 3, Source(kind));

        walker.Loyalty.Should().Be(before - 3, "damage to a planeswalker removes loyalty whatever the source has (CR 120.3c)");
        (walker.MarkedDamage, Minus(walker), walker.MarkedForDestructionByDeathtouch).Should().Be((marked, minus, deathtouch));
    }

    // ---- the same, built as another class: a creature with a loyalty body (CR 711) -------------------------------

    private Creature CreatureWithALoyaltyBody()
    {
        var flipped = new Creature("Flipwalker", "{3}", 2, 6);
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
    public void ACreatureWithALoyaltyBody_TakesTheSameResults_AsOneOfThePlaneswalkerClass(Kind kind, int marked, int minus, bool deathtouch)
    {
        var flipped = CreatureWithALoyaltyBody();
        var before = flipped.GetEffectiveLoyalty();

        DamageFunnel.Deal(flipped, 3, Source(kind));

        flipped.GetEffectiveLoyalty().Should().Be(before - 3, "loyalty (CR 120.3c)");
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
}

using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The animated artifacts fight, carry attachments and become artifacts again in whole turns.</summary>
public sealed partial class FixedArtifactAnimationInAGameTests
{
    private static TestGame CombatGame() => new(new(Deck: ScenarioKit.Library), new(Deck: ScenarioKit.Library));

    /// <summary>One attack by the animated artifact: what it leaves of both players' life, itself and the blocker.</summary>
    [Theory]
    [InlineData("Atarka Monument", null, 20, 16, true, true)]
    [InlineData("Azorius Keyrune", null, 20, 18, true, true)]
    [InlineData("Boros Keyrune", null, 20, 18, true, true)] // double strike: 1 and 1 (CR 702.4b)
    [InlineData("Boros Keyrune", "Memnite", 20, 20, true, false)] // and 1/1 first strike against a 1/1
    [InlineData("Darksteel Brute", "Hill Giant", 20, 20, true, true)] // indestructible (CR 702.12b)
    [InlineData("Dimir Keyrune", null, 20, 18, true, true)]
    [InlineData("Dromoka Monument", null, 20, 16, true, true)]
    [InlineData("Firdoch Core", "Hill Giant", 20, 20, true, false)]
    [InlineData("Fountain of Ichor", "Hill Giant", 20, 20, false, false)]
    [InlineData("Golgari Keyrune", "Hill Giant", 20, 20, false, false)] // deathtouch (CR 702.2b)
    [InlineData("Gruul Keyrune", "Memnite", 20, 18, true, false)] // trample: 1 to the blocker, 2 over (CR 702.19b)
    [InlineData("Guardian Idol", "Memnite", 20, 20, true, false)]
    [InlineData("Kolaghan Monument", null, 20, 16, true, true)]
    [InlineData("Ojutai Monument", null, 20, 16, true, true)]
    [InlineData("Orzhov Keyrune", null, 21, 19, true, true)] // lifelink (CR 702.15b)
    [InlineData("Rakdos Keyrune", "Hill Giant", 20, 20, true, false)] // first strike (CR 702.7b)
    [InlineData("Selesnya Keyrune", "Grizzly Bears", 20, 20, true, false)]
    [InlineData("Silumgar Monument", null, 20, 16, true, true)]
    [InlineData("Simic Keyrune", null, 20, 18, true, true)]
    [InlineData("Stuffed Bear", "Hill Giant", 20, 20, true, false)]
    [InlineData("Thunder Totem", "Wind Drake", 20, 20, true, false)] // a flyer may block it, first strike kills the 2/2 first
    public async Task EachAnimatedArtifactFightsWithItsPrintedStatsAndKeywords(
        string name, string? blockerName, int yourLife, int theirLife, bool survives, bool blockerSurvives)
    {
        using var game = CombatGame();
        var source = (Permanent)game.Place(game.Alice, name);
        var blocker = (Permanent)game.Place(game.Bob, blockerName ?? "Hill Giant");
        await Animate(game, source, Expected(name).Cost);
        await game.ResolveAsync();

        var evades = Expected(name).Keywords.Contains("Flying") || name == "Dimir Keyrune";
        CombatRestrictionGames.Offered(game, blocker, source).Should().Be(!evades || blockerName == "Wind Drake");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, game.Bob)]));
        if (blockerName is not null) game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, source)]));

        await game.RunTurnAsync(game.Alice);

        (game.Alice.LifeTotal, game.Bob.LifeTotal).Should().Be((yourLife, theirLife));
        source.Zone.Should().Be(survives ? ZoneType.Battlefield : ZoneType.Graveyard);
        blocker.Zone.Should().Be(blockerSurvives ? ZoneType.Battlefield : ZoneType.Graveyard);
        if (survives) AssertReverted(game, source, Expected(name).Keywords);
        source.MarkedDamage.Should().Be(0, "CR 514.2");
    }

    /// <summary>CR 302.6. The artifact's own time under its controller counts, not how long it has been a creature.</summary>
    [Fact]
    public async Task AnArtifactCastThisTurnCannotAttackAndOneHeldSinceTheTurnBeganCan()
    {
        using var game = CombatGame();
        var source = game.Place(game.Alice, "Selesnya Keyrune", ZoneType.Hand);
        game.AddMana(game.Alice, "{3}");
        (await game.CastAsync(game.Alice, source)).Should().BeTrue();
        await game.ResolveAsync();
        var keyrune = (Permanent)source;
        bool CanAttack() => CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects).Contains(keyrune);

        await Animate(game, keyrune, "{G}{W}");
        await game.ResolveAsync();
        CanAttack().Should().BeFalse("it came under your control this turn");

        await game.RunTurnAsync(game.Bob, 2);
        AssertReverted(game, keyrune, []);
        await game.RunTurnAsync(game.Alice, 3);
        await Animate(game, keyrune, "{G}{W}");
        await game.ResolveAsync();
        CanAttack().Should().BeTrue();
        var mana = keyrune.Abilities.OfType<ManaAbility>().First();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(keyrune, mana))).Should().BeTrue();
        game.Alice.ManaPool.Total.Should().Be(1);

        game.Services.Effects.Register(ControlEffects.Gain(keyrune, game.Bob));
        keyrune.Untap();
        CurrentCharacteristics.HasType(keyrune, CardType.Creature).Should().BeTrue("the animation follows the object");
        CombatDeclarationRules.EligibleAttackers(game.Bob, game.Players, game.Services.Effects).Should()
            .NotContain(keyrune, "its new controller has not had it since their turn began");
    }

    /// <summary>CR 514.2, 704.5m–n: the animation, the damage and what only a creature can carry end together.</summary>
    [Fact]
    public async Task ABlockingArtifactLosesItsDamageAndAttachmentsWhenTheAnimationEnds()
    {
        using var game = CombatGame();
        var keyrune = (Permanent)game.Place(game.Alice, "Orzhov Keyrune");
        var axe = (Permanent)game.Place(game.Alice, "Bonesplitter");
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        CountersService.Add(keyrune, CounterType.PlusOnePlusOne, 1);
        await Animate(game, keyrune, "{W}{B}");
        await game.ResolveAsync();
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Rancor", "{G}", keyrune);
        await game.ResolveAsync();
        game.AddMana(game.Alice, "{1}");
        (await game.ActivateAsync(game.Alice, axe.Abilities.OfType<ActivatedAbility>().Single(), keyrune)).Should().BeTrue();
        await game.ResolveAsync();
        (keyrune.GetEffectivePower(), keyrune.GetEffectiveToughness()).Should().Be((6, 5), "1/4, a counter, and +2/+0 twice");

        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(giant, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(keyrune, giant)]));
        await game.RunTurnAsync(game.Bob);

        giant.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(26, "lifelink");
        AssertReverted(game, keyrune, ["Lifelink"]);
        keyrune.MarkedDamage.Should().Be(0);
        aura.Zone.Should().Be(ZoneType.Hand, "Rancor went to the graveyard and its trigger returned it");
        axe.Zone.Should().Be(ZoneType.Battlefield);
        axe.AttachedTo.Should().BeNull();

        await Animate(game, keyrune, "{W}{B}");
        await game.ResolveAsync();
        (keyrune.GetEffectivePower(), keyrune.GetEffectiveToughness()).Should().Be((2, 5), "only the counter stayed");
    }

    /// <summary>CR 613.7, 707.2: the latest animation wins in each layer, an older loss of abilities does not reach a later
    /// grant, and a copy takes the printed artifact.</summary>
    [Fact]
    public async Task LaterTimestampsWinAndACopyOfAnAnimatedArtifactIsNotACreature()
    {
        using var game = CombatGame();
        var keyrune = (Permanent)game.Place(game.Alice, "Azorius Keyrune");
        var effects = game.Services.Effects;
        await Animate(game, keyrune, "{W}{U}");
        effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(keyrune));
        await game.ResolveAsync();
        keyrune.HasEffectiveKeyword("Flying").Should().BeTrue("the grant is later than the loss");

        effects.Register(TypeEffects.Animation(keyrune, [CardSubtype.Golem], replaceCreatureSubtypes: true));
        effects.Register(ColorEffects.BecomesColors(keyrune, [ManaColor.Red]));
        effects.Register(PtEffects.AnimatedBasePt(keyrune, 0, 1));
        (keyrune.GetEffectivePower(), keyrune.GetEffectiveToughness()).Should().Be((0, 1));
        effects.EffectiveColors(keyrune).Should().Equal(ManaColor.Red);
        CurrentCharacteristics.HasSubtype(keyrune, CardSubtype.Bird).Should().BeFalse();

        var copy = TokenFactory.CreateCopies(keyrune, game.Alice, 1, game.Services.Zones).Single();
        CurrentCharacteristics.HasType(copy, CardType.Creature).Should().BeFalse();
        effects.EffectiveColors(copy).Should().BeEmpty();
        copy.Abilities.OfType<IManaAbility>().Should().HaveCount(2);
        await Animate(game, copy, "{W}{U}");
        await game.ResolveAsync();
        AssertAnimated(game, copy, Expected("Azorius Keyrune"));
        (keyrune.GetEffectivePower(), keyrune.GetEffectiveToughness()).Should().Be((0, 1), "the copy's ability names the copy");
    }
}

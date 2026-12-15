using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticKeywordTargetingTests
{
    internal const string Bearer = "Benthic Giant";
    private const string Bogle = "Slippery Bogle";
    private const string Bears = "Grizzly Bears";
    private const string Bolt = "Lightning Bolt";

    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task OpponentCannotCommitSpellOrAbilityAgainstBearer_CR601_2c_602_2b()
    {
        using var game = new TestGame();
        var subject = game.Place(game.Bob, Bearer);
        var decoy = (Permanent)game.Place(game.Bob, Bears);
        var bolt = game.Place(game.Alice, Bolt, ZoneType.Hand);
        var (master, ability) = ReadyDecoy(game, game.Alice);
        game.AddMana(game.Alice, "RW");

        (await game.CastAsync(game.Alice, bolt, subject)).Should().BeFalse();
        (await game.ActivateAsync(game.Alice, ability, subject)).Should().BeFalse();
        bolt.Zone.Should().Be(ZoneType.Hand);
        master.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Total.Should().Be(2);
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Script(game.Alice).DiscardQueuedAnswers();

        var activationChoices = await KeywordLines.TargetsOffered(game, () => game.ActivateAsync(game.Alice, ability, decoy));
        activationChoices.Should().Contain(decoy).And.NotContain(subject);
        await game.ResolveAsync();
        decoy.IsTapped.Should().BeTrue();

        var spellChoices = await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, bolt, decoy));
        spellChoices.Should().Contain(decoy).And.NotContain(subject);
        await game.ResolveAsync();
        decoy.Zone.Should().Be(ZoneType.Graveyard);
        subject.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public async Task ControllerCanUseSpellAndAbilityOnItsBearer_CR702_11b()
    {
        using var game = new TestGame();
        var subject = (Creature)game.Place(game.Alice, Bearer);
        var power = subject.Power;
        var (_, ability) = ReadyDecoy(game, game.Alice);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "GW");

        (await KeywordLines.TargetsOffered(game, () => game.ActivateAsync(game.Alice, ability, subject))).Should().Contain(subject);
        await game.ResolveAsync();
        subject.IsTapped.Should().BeTrue();
        (await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, growth, subject))).Should().Contain(subject);
        await game.ResolveAsync();
        subject.Power.Should().Be(power + 3);
    }

    [Fact]
    public async Task HexproofAppliesOnTheBattlefield_CR113_6()
    {
        using var game = new TestGame(bob: new(Deck: ["Swamp"]));
        var subject = game.Place(game.Alice, Bearer, ZoneType.Hand);
        game.AddMana(game.Alice, "5U");
        (await game.CastAsync(game.Alice, subject)).Should().BeTrue();
        var spell = game.Services.Stack.Top!;
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();
        subject.Zone.Should().Be(ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Bob, "Cremate", "B", subject);
        await game.ResolveAsync();
        subject.Zone.Should().Be(ZoneType.Exile);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily("line.static-keyword", Scenario.LastKnownInformation)]
    public async Task ResolvingBoltUsesCurrentHexproof_CR608_2b(bool loseHexproof)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, Bears);
        await ScenarioKit.Cast(game, game.Alice, Bolt, "R", target);
        var pending = game.Services.Stack.Top!;
        var resolved = game.Record<StackObjectResolvedEvent>();

        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(target, "Hexproof"));
        if (loseHexproof) game.Services.Effects.Register(AbilityEffects.RemoveUntilEndOfTurn(target, "Hexproof"));
        await game.ResolveAsync();

        target.Zone.Should().Be(loseHexproof ? ZoneType.Graveyard : ZoneType.Battlefield);
        target.MarkedDamage.Should().Be(0, "no damage remains on the battlefield or carries over to a new zone");
        resolved.Count(e => e.StackObject == pending).Should().Be(loseHexproof ? 1 : 0);
    }

    [Fact]
    public async Task ArcTrailKeepsOnlyTheOtherTargetsAssignedDamage_CR608_2b()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, Bears);
        await ScenarioKit.Cast(game, game.Alice, "Arc Trail", "1R", target, game.Bob);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(target, "Hexproof"));
        await game.ResolveAsync();
        target.MarkedDamage.Should().Be(0);
        target.Zone.Should().Be(ZoneType.Battlefield);
        game.Bob.LifeTotal.Should().Be(19);
    }

    [Fact]
    public async Task ChangingControlInvalidatesAFormerControllersPendingBolt_CR608_2b()
    {
        using var game = new TestGame();
        var subject = (Permanent)game.Place(game.Alice, Bogle);
        await ScenarioKit.Cast(game, game.Alice, Bolt, "R", subject);
        game.Services.Effects.Register(ControlEffects.Gain(subject, game.Bob));
        await game.ResolveAsync();
        subject.Controller.Should().BeSameAs(game.Bob);
        subject.Zone.Should().Be(ZoneType.Battlefield);
        subject.MarkedDamage.Should().Be(0);
    }

    [Fact]
    public async Task HexproofFromBlueUsesSourceColor_CR105_2_702_11d()
    {
        using var game = new TestGame();
        var subject = (Permanent)game.Place(game.Bob, "Hill Giant");
        var comparator = (Permanent)game.Place(game.Bob, Bears);
        game.Services.Effects.Register(AbilityEffects.Grant(subject, "Hexproof from blue"));
        var blue = game.Place(game.Alice, "Unsummon", ZoneType.Hand);
        var multicolor = game.Place(game.Alice, "Electrolyze", ZoneType.Hand);
        var red = game.Place(game.Alice, "Shock", ZoneType.Hand);
        var (decoy, tap) = ReadyDecoy(game, game.Alice);
        game.Services.Effects.Register(ColorEffects.BecomesColors(decoy, [ManaColor.Blue]));
        var ownBlue = game.Place(game.Bob, "Unsummon", ZoneType.Hand);

        foreach (var source in new[] { blue, multicolor, decoy })
            StaticKeywordProof.Candidates(game, game.Alice, source).Should().Contain(comparator).And.NotContain(subject);
        game.AddMana(game.Alice, "W");
        (await KeywordLines.TargetsOffered(game, () => game.ActivateAsync(game.Alice, tap, comparator)))
            .Should().Contain(comparator).And.NotContain(subject);
        await game.ResolveAsync();
        comparator.IsTapped.Should().BeTrue();

        game.AddMana(game.Alice, "R");
        (await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Alice, red, subject))).Should().Contain(subject);
        await game.ResolveAsync();
        subject.MarkedDamage.Should().Be(2);
        game.AddMana(game.Bob, "U");
        (await KeywordLines.TargetsOffered(game, () => game.CastAsync(game.Bob, ownBlue, subject))).Should().Contain(subject);
        await game.ResolveAsync();
        subject.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact]
    public Task PlayerHexproofPersistsUntilTheLastGrantLeaves_CR702_11c() =>
        CheckTwoPlayerGrants("Leyline of Sanctity");

    [Fact(Skip = "Blocked by Majik-Gaming/majik#4791")]
    public Task WitchbaneOrbMaintainsPlayerHexproofAfterLeylineLeaves_CR702_11c() =>
        CheckTwoPlayerGrants("Witchbane Orb");

    private static async Task CheckTwoPlayerGrants(string secondName)
    {
        using var game = new TestGame();
        var leyline = await game.EnterAsync(game.Bob, "Leyline of Sanctity");
        var second = await game.EnterAsync(game.Bob, secondName);
        await game.ResolveAsync();
        var creature = game.Place(game.Bob, Bears);
        var bolt = game.Place(game.Alice, Bolt, ZoneType.Hand);
        var ownBolt = game.Place(game.Bob, Bolt, ZoneType.Hand);
        var any = TargetSpec.Target("any target");
        IReadOnlyList<object> Choices(Player who, ICard spell) =>
            TargetEvaluator.Candidates(any, game.Context(who), new TargetChooser(who, spell));

        Choices(game.Alice, bolt).Should().Contain(creature).And.NotContain(game.Bob);
        Choices(game.Bob, ownBolt).Should().Contain(game.Bob);
        ScenarioKit.Leave(game, leyline);
        Choices(game.Alice, bolt).Should().NotContain(game.Bob);
        Choices(game.Bob, ownBolt).Should().Contain(game.Bob);
        ScenarioKit.Leave(game, second);
        Choices(game.Alice, bolt).Should().Contain(game.Bob);
    }

    [Fact]
    public async Task AGlobalEffectStillDestroysTheBearer_CR115_10()
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Bob, Bogle);
        var comparator = game.Place(game.Bob, Bears);
        var targetPrompts = 0;
        game.Services.Decisions.Decided += entry => { if (entry.Decision is ChooseTargets) targetPrompts++; };
        // Day of Judgment exercises the bulk destroy. Wrath's regeneration clause is tracked in #3939.
        await ScenarioKit.Cast(game, game.Alice, "Day of Judgment", "2WW");
        await game.ResolveAsync();
        targetPrompts.Should().Be(0);
        bearer.Zone.Should().Be(ZoneType.Graveyard);
        comparator.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task AnAuraTargetsAsASpellAndCanAttachOnEntry_CR115_1b_303_4f()
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Bob, Bogle);
        var pacifism = game.Place(game.Alice, "Pacifism", ZoneType.Hand);
        game.Place(game.Bob, Bears);
        game.AddMana(game.Alice, "1W");
        (await game.CastAsync(game.Alice, pacifism, bearer)).Should().BeFalse();
        game.Script(game.Alice).DiscardQueuedAnswers();

        game.Script(game.Alice).QueueChoice(candidates => [candidates.Single(candidate => candidate == bearer)]);
        var attached = (Permanent)await game.EnterAsync(game.Alice, "Pacifism");
        attached.AttachedTo.Should().BeSameAs(bearer);
    }

    [Fact]
    public async Task GainingHexproofDoesNotEndAnAttachment_CR702_11b()
    {
        using var game = new TestGame();
        var subject = (Permanent)game.Place(game.Bob, Bears);
        var aura = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", subject);
        await game.ResolveAsync();
        game.Services.Effects.Register(AbilityEffects.Grant(subject, "Hexproof"));
        await game.ResolveAsync();
        aura.AttachedTo.Should().BeSameAs(subject);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingActivationUsesSourceLkiAndTargetIdentity_CR113_7a_400_7(bool flickerTarget)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, Bearer);
        var (source, ability) = ReadyDecoy(game, game.Alice);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(target, "Flying"));
        game.AddMana(game.Alice, "W");
        (await game.ActivateAsync(game.Alice, ability, target)).Should().BeTrue();
        ScenarioKit.Leave(game, source);
        var original = target.Ref;
        if (flickerTarget)
        {
            ScenarioKit.Leave(game, target, ZoneType.Exile);
            game.Services.Zones.MoveCardTo(target, ZoneType.Battlefield);
        }
        await game.ResolveAsync();
        target.IsTapped.Should().Be(!flickerTarget);
        if (!flickerTarget) return;
        target.Ref.Should().NotBe(original);
        target.HasEffectiveKeyword("Hexproof").Should().BeTrue();
        target.HasEffectiveKeyword("Flying").Should().BeFalse();
    }

    [Fact]
    public async Task ConcedingOwnerRemovesStolenTargetAndSurvivorsContinue_CR800_4a()
    {
        using var game = new TestGame(carol: new());
        var target = ScenarioKit.Steal(game, game.Bob, game.Alice, Bearer);
        var bolt = await ScenarioKit.Cast(game, game.Alice, Bolt, "R", target);
        var pending = game.Services.Stack.Top;
        var resolved = game.Record<StackObjectResolvedEvent>();
        var departure = game.Game.ConcedeWhenNextChecked(game.Bob);
        await game.ResolveAsync();
        departure.IsCompletedSuccessfully.Should().BeTrue();
        game.Alice.Zones.Battlefield.GetCards().Should().NotContain(target);
        resolved.Should().NotContain(entry => entry.StackObject == pending);
        bolt.Zone.Should().Be(ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Carol, Bolt, "R", game.Alice);
        await game.ResolveAsync();
        game.Alice.LifeTotal.Should().Be(17);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    public async Task ACopyTakesPrintedHexproofAndUsesItsOwnController_CR707_2_707_10()
    {
        using var game = new TestGame();
        var printed = (Permanent)game.Place(game.Alice, Bearer);
        var granted = (Permanent)game.Place(game.Alice, Bears);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(granted, "Hexproof"));
        var printedCopy = TokenFactory.CreateCopies(printed, game.Bob, 1, game.Services.Zones).Single();
        var grantedCopy = TokenFactory.CreateCopies(granted, game.Bob, 1, game.Services.Zones).Single();
        var growth = await ScenarioKit.Cast(game, game.Alice, "Giant Growth", "G", printed);
        StaticKeywordProof.Candidates(game, game.Alice, growth).Should().Contain(grantedCopy).And.NotContain(printedCopy);
        StaticKeywordProof.Candidates(game, game.Bob, growth).Should().Contain(printedCopy).And.NotContain(printed);
        var original = game.Services.Stack.Top!;
        var resolved = game.Record<StackObjectResolvedEvent>();
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, game.Bob);
        await game.ResolveAsync();
        resolved.Select(entry => entry.StackObject).Should().Equal(original);
        printed.GetEffectivePower().Should().Be(7);
    }

    [Fact]
    [ExpectsRefusedAnswer(typeof(ChooseTargets))]
    public async Task OnlyTheLegalLethalBoltInteractsWithRestInPeace_CR614_1()
    {
        using var game = new TestGame();
        var subject = game.Place(game.Alice, Bogle);
        await ScenarioKit.PutReplacement(game, game.Bob, "Rest in Peace");
        var hostile = game.Place(game.Bob, Bolt, ZoneType.Hand);
        game.AddMana(game.Bob, "R");
        (await game.CastAsync(game.Bob, hostile, subject)).Should().BeFalse();
        hostile.Zone.Should().Be(ZoneType.Hand);
        game.Services.Stack.GetAll().Should().BeEmpty();
        subject.Zone.Should().Be(ZoneType.Battlefield);
        await ScenarioKit.Cast(game, game.Alice, Bolt, "R", subject);
        await game.ResolveAsync();
        subject.Zone.Should().Be(ZoneType.Exile);
    }

    private static (Permanent Source, ActivatedAbility Ability) ReadyDecoy(TestGame game, Player controller)
    {
        var master = (Permanent)game.Place(controller, "Master Decoy");
        master.ClearSummoningSickness();
        return (master, master.Abilities.OfType<ActivatedAbility>().Single());
    }
}

using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatRestrictionSpellsInAGameTests
{
    internal static readonly string[] Spells =
    [
        "Ghostform", "Infiltrate", "Mugging", "Off Balance", "Panic Attack", "Stealth Mission", "Trailblazer", "Unearthly Blizzard",
    ];

    internal static readonly string[] Activations =
    [
        "Assassin Den", "Break Through the Line", "Cephalid Inkshrouder", "Merciless Javelineer", "Vectis Agents",
    ];

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var name in Spells.Concat(Activations)) data.Add(name);
        return data;
    }

    // Every newly admitted card is built by name, plays its printed line and checks the
    // other printed rules line, where there is one (Assassin Den's defender).
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task NewCardPlaysEveryPrintedLine(string name) => Play(name, Variant.Plain);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheCompletedCardsPassTheDeckGate(int seats) =>
        CardPlayability.RefusedIn(Spells.Concat(Activations), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    internal static async Task Play(string name, Variant variant)
    {
        using var game = variant == Variant.Plain
            ? new TestGame(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library), playersGame: true)
            : Table.New(variant, ScenarioKit.Library);
        if (variant == Variant.Plain) Table.Count();
        var table = Table.Of(game);
        var you = table.You;
        var foe = table.Foe;
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var counted = row.OracleText?.StartsWith("X target creatures can't block", StringComparison.Ordinal) == true;
        var sourceIsSpell = counted || Spells.Contains(name);
        var block = counted || name is "Mugging" or "Off Balance" or "Panic Attack" or "Unearthly Blizzard" or "Merciless Javelineer";
        var subject = (Permanent)game.Place(block ? foe : you, "Hill Giant");
        var target = name == "Break Through the Line" ? (Permanent)game.Place(you, "Grizzly Bears") : subject;
        var second = (Permanent)game.Place(target.Controller!, "Grizzly Bears");
        var partner = (Permanent)game.Place(block ? you : foe, "Hill Giant");
        var copy = sourceIsSpell && variant == Variant.Copy;
        if (name == "Break Through the Line") target.HasSummoningSickness = true;
        game.SetTurn(you);

        if (sourceIsSpell)
        {
            var picks = counted || name is "Ghostform" or "Panic Attack" or "Unearthly Blizzard" ? new object[] { target, second } : [target];
            if (copy)
                await ScenarioKit.CastAndCopy(game, you, name == "Stealth Mission" ? you : foe, name, SpellLines.Mana(row.ManaCost), target);
            else
            {
                var spell = game.Place(variant == Variant.ControlChange ? table.Owner : you, name,
                    variant == Variant.ControlChange ? ZoneType.Exile : ZoneType.Hand);
                game.AddMana(you, SpellLines.Mana(row.ManaCost?.Replace("{X}", "", StringComparison.Ordinal)));
                if (counted)
                {
                    game.AddMana(you, "CC");
                    game.Script(you).QueueX(2);
                }
                game.Script(you).QueueTargets(picks);
                if (variant == Variant.ControlChange)
                {
                    ExilePlayPermission.Grant(spell, you, PermittedCastPrice.ItsManaCost);
                    var way = PlayPermissions.Casts(you, game.Players, you, 1).Single(w => w.Card == spell).Cost;
                    (await game.ActAsync(you, new PriorityAction.CastSpell(spell, [], AlternativeCost: way))).Should().BeTrue();
                }
                else
                    (await game.ActAsync(you, new PriorityAction.CastSpell(spell, []))).Should().BeTrue(name);
                await game.ResolveAsync();
            }

            if (picks.Length > 1 && !copy)
                HasRestriction(game, second, block).Should().BeTrue("the second pick in the same target slot is also restricted");
        }
        else
        {
            var source = table.Arrive(name);
            var ability = source.Abilities.OfType<ActivatedAbility>().Should().ContainSingle().Which;
            var self = name is "Cephalid Inkshrouder" or "Vectis Agents";
            if (self) target = source;
            if (name == "Assassin Den")
            {
                CombatAbilities.HasDefender(source).Should().BeTrue("CR 702.3");
                BlockLegality.CanAttack(source, out _, game.Services.Effects).Should().BeFalse("defender, CR 702.3");
                ability.IsSorcerySpeed.Should().BeTrue("CR 602.5d");
            }
            var printed = PrintedLines.Of(row).Single(line => line.Text.Contains("can't ", StringComparison.Ordinal));
            var costs = printed.Text[..printed.Text.IndexOf(':')];
            CombatRestrictionGames.Fodder(game, you, costs);
            CombatRestrictionGames.PayMana(game, you, costs);
            (await game.ActivateAsync(you, ability, self ? [] : [target])).Should().BeTrue(name);
            await game.ResolveAsync();
            if (costs.Contains("Discard a card", StringComparison.Ordinal))
                you.Zones.Graveyard.GetCards().Should().Contain(c => c.Name == "Forest");
        }

        if (name == "Mugging" && copy)
            target.Zone.Should().Be(ZoneType.Graveyard, "two copies of two damage are lethal to Hill Giant");
        else
        {
            HasRestriction(game, target, block).Should().BeTrue(name);
            CombatRestrictionGames.Offered(game, block ? target : partner, block ? partner : target)
                .Should().BeFalse("CR 509.1b");
        }
        if (!counted && name is not ("Ghostform" or "Panic Attack" or "Unearthly Blizzard"))
            HasRestriction(game, second, block).Should().BeFalse("only the named object is restricted");

        if (name == "Mugging" && !copy) target.MarkedDamage.Should().Be(2);
        if (name == "Off Balance") BlockLegality.CanAttack(target, out _, game.Services.Effects).Should().BeFalse("CR 508.1c");
        if (name == "Stealth Mission") target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(copy ? 4 : 2);
        if (name == "Assassin Den") target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
        if (name == "Merciless Javelineer") target.Counters.Count(CounterType.MinusOneMinusOne).Should().Be(1);
        if (name == "Vectis Agents") target.GetEffectivePower().Should().Be(2);
        if (name == "Break Through the Line") BlockLegality.CanAttack(target, out _, game.Services.Effects).Should().BeTrue("haste, CR 702.10");
        if (name == "Cephalid Inkshrouder")
            CombatAbilities.HasKeyword(target, "Shroud").Should().BeTrue("shroud, CR 702.18");
    }

    [Fact]
    public async Task SlipThroughSpaceCastsTheSharedBody()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var spell = await ScenarioKit.Cast(game, game.Alice, "Slip Through Space", "U", target);
        var body = game.Services.Stack.GetAll().OfType<Majik.Core.Spells.Spell>().Should().ContainSingle().Which;
        body.Program!.Origin.Route.Should().Be(ScryfallCardFactory.SpellDefinitionSource.Adapted);
        var hand = game.Alice.Zones.Hand.GetCards().Count();
        await game.ResolveAsync();
        HasRestriction(game, target, block: false).Should().BeTrue();
        target.GetEffectivePower().Should().Be(2);
        game.Alice.Zones.Hand.GetCards().Should().HaveCount(hand + 1);
        ((Card)spell).IsDevoid.Should().BeTrue("CR 702.114");
    }

    internal static async Task PlayCascadeBlockRestriction(string name)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var you = game.Alice;
        var target = game.Place(game.Players[^1], "Grizzly Bears");
        var bystander = game.Place(game.Players[^1], "Grizzly Bears");
        var attacker = game.Place(you, "Hill Giant");
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        CascadeKeywordProofTests.DeclineOffers(game.Script(you));
        await ScenarioKit.Cast(game, you, name, SpellLines.Mana(row.ManaCost), target);
        await game.ResolveAsync();

        CombatRestrictionGames.Offered(game, (Permanent)target, (Permanent)attacker).Should().BeFalse();
        CombatRestrictionGames.Offered(game, (Permanent)bystander, (Permanent)attacker).Should().BeTrue();
    }

    [Fact]
    public async Task ChangingTheChosenCreaturesControllerDoesNotEndItsRestriction()
    {
        using var game = new TestGame(carol: new TestSeat());
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var opponent = (Permanent)game.Place(game.Carol, "Hill Giant");
        await ScenarioKit.Cast(game, game.Alice, "Stealth Mission", "2U", target);
        await game.ResolveAsync();
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
        target.Controller.Should().Be(game.Bob);
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
        CombatRestrictionGames.Offered(game, opponent, target).Should().BeFalse("CR 611.2c");
    }

    private static bool HasRestriction(TestGame game, Permanent target, bool block) =>
        game.Services.Effects.HasRestriction(target, block ? CombatRestriction.CannotBlock : CombatRestriction.CannotBeBlocked);

    [Fact]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.DeclareBlockers))]
    public async Task AbandonThePostRestrictsAnimatedMutavaultBeforeLureIsMaximised()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        attacker.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", attacker, game.Alice));
        var animated = (Permanent)game.Place(game.Bob, "Mutavault");
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.AddMana(game.Bob, "C");
        var animate = animated.Abilities.OfType<ActivatedAbility>().Single();
        (await game.ActivateAsync(game.Bob, animate)).Should().BeTrue();
        await game.ResolveAsync();
        BlockLegality.CanBlock(animated, attacker, out _, game.Services.Effects).Should().BeTrue();

        await ScenarioKit.Cast(game, game.Alice, "Abandon the Post", "1R", animated);
        await game.ResolveAsync();

        // CR 509.1b precedes 509.1c. The lure is satisfied by the one legal blocker.
        HasRestriction(game, animated, block: true).Should().BeTrue();
        var request = new BlockRequest(game.Bob, [attacker],
            CombatDeclarationRules.EligibleBlockers(game.Bob, game.Services.Effects),
            game.Services.Effects, game.Services.AttackRestrictions);
        request.Check(new BlockPlan([new BlockerDeclaration(animated, attacker), new BlockerDeclaration(other, attacker)]))
            .Should().NotBeNull();
        request.Check(new BlockPlan([new BlockerDeclaration(other, attacker)])).Should().BeNull();
        request.RequirementsToObey.Should().Be(1);
        request.Default.Blockers.Should().ContainSingle().Which.Blocker.Should().Be(other);
        var result = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (animated, attacker));
        result.Blocked(animated, attacker).Should().BeFalse();
        result.Blocked(other, attacker).Should().BeTrue();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public async Task CountedTargetsAllowNoneAndKeepOnlyTheLegalPick(int count, bool leaves)
    {
        using var game = new TestGame();
        var first = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Bob, "Hill Giant");
        var spell = game.Place(game.Alice, "Panic Attack", ZoneType.Hand);
        game.AddMana(game.Alice, "RCC");
        game.Script(game.Alice).QueueTargets(count == 0 ? [] : [first, second]);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().BeTrue();
        if (leaves) ScenarioKit.Leave(game, second, ZoneType.Exile);
        await game.ResolveAsync();
        if (leaves) game.Services.Zones.MoveCard(second, ZoneType.Exile, ZoneType.Battlefield);
        HasRestriction(game, first, block: true).Should().Be(count > 0);
        HasRestriction(game, second, block: true).Should().BeFalse("CR 400.7 and 608.2b");
    }

    [Theory]
    [InlineData("Doubling Season", 4)]
    [InlineData("Solemnity", 0)]
    public async Task CounterReplacementDoesNotGateTheRestriction(string replacement, int count)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await ScenarioKit.PutReplacement(game, game.Alice, replacement);
        await ScenarioKit.Cast(game, game.Alice, "Stealth Mission", "2U", target);
        await game.ResolveAsync();
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(count);
        HasRestriction(game, target, block: false).Should().BeTrue("CR 608.2c and 614.16");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreventedDamageStillRestrictsButAnIllegalTargetGetsNeither(bool leaves)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        // Blindblast's damage/restriction paragraph; its separate draw is #5399.
        var fixture = Paragraph(game, "Blindblast");
        game.Services.Replacements.Register(new FiniteDamageShield(target, 2));
        game.AddMana(game.Alice, "RCC");
        (await game.CastAsync(game.Alice, fixture, target)).Should().BeTrue();
        if (leaves) ScenarioKit.Leave(game, target, ZoneType.Exile);
        await game.ResolveAsync();
        if (leaves) game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
        target.MarkedDamage.Should().Be(0);
        HasRestriction(game, target, block: true).Should().Be(!leaves, "CR 608.2b–c");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TaigamsStrikeAppliesBothPartsToOneObjectAndBothExpire(bool leaves)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        // Taigam's Strike's spell instruction; Rebound is a separate line (CR 702.88).
        var fixture = Paragraph(game, "Taigam's Strike");
        game.AddMana(game.Alice, "UCCC");
        (await game.CastAsync(game.Alice, fixture, target)).Should().BeTrue();
        if (leaves)
        {
            ScenarioKit.Leave(game, target, ZoneType.Exile);
            game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
        }
        await game.ResolveAsync();
        target.GetEffectivePower().Should().Be(leaves ? 2 : 4);
        HasRestriction(game, target, block: false).Should().Be(!leaves, "CR 608.2b");
        await game.RunTurnAsync(game.Alice);
        target.GetEffectivePower().Should().Be(2, "CR 514.2");
        HasRestriction(game, target, block: false).Should().BeFalse("CR 514.2");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RandomTargetedRestrictionsAgreeWithEveryPairOnTheBoard(int effects)
    {
        using var game = new TestGame(seed: 6236 + effects);
        var random = new System.Random(6236 + effects);
        var attackers = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var blockers = Enumerable.Range(0, 4).Select(_ => (Permanent)game.Place(game.Bob, "Hill Giant")).ToArray();
        var cannotBlock = new HashSet<Permanent>();
        var cannotBeBlocked = new HashSet<Permanent>();
        for (var i = 0; i < effects; i++)
        {
            if (random.Next(2) == 0)
            {
                var target = blockers[random.Next(blockers.Length)];
                await ScenarioKit.Cast(game, game.Alice, "Off Balance", "W", target);
                cannotBlock.Add(target);
            }
            else
            {
                var target = attackers[random.Next(attackers.Length)];
                await ScenarioKit.Cast(game, game.Alice, "Infiltrate", "U", target);
                cannotBeBlocked.Add(target);
            }
            await game.ResolveAsync();
        }

        foreach (var attacker in attackers)
        foreach (var blocker in blockers)
            CombatRestrictionGames.Offered(game, blocker, attacker)
                .Should().Be(!cannotBlock.Contains(blocker) && !cannotBeBlocked.Contains(attacker), "CR 509.1b");
    }

    /// <summary>The first pick of a counted slot leaving does not take the rest with it (CR 608.2b).</summary>
    [Fact]
    public async Task TheFirstPickLeavingLeavesTheOthersRestricted()
    {
        using var game = new TestGame(carol: new TestSeat());
        var gone = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var bobs = (Permanent)game.Place(game.Bob, "Hill Giant");
        var carols = (Permanent)game.Place(game.Carol, "Hill Giant");
        await CastAt(game, "Panic Attack", "RCC", gone, bobs, carols);
        ScenarioKit.Leave(game, gone, ZoneType.Exile);
        await game.ResolveAsync();

        HasRestriction(game, gone, block: true).Should().BeFalse("CR 608.2b");
        HasRestriction(game, bobs, block: true).Should().BeTrue("CR 608.2b");
        HasRestriction(game, carols, block: true).Should().BeTrue("CR 608.2b");
    }

    /// <summary>"You may choose new targets for the copy" replaces each pick of a counted slot (CR 707.10c).</summary>
    [Fact]
    public async Task ACopyWithNewTargetsRestrictsThoseAndTheSpellItsOwn()
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, 5).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        await CastAt(game, "Panic Attack", "RCC", creatures[0], creatures[1]);
        var spell = game.Services.Stack.GetAll().Single();
        var reverberate = game.Place(game.Alice, ScenarioKit.SpellCopier, ZoneType.Hand);
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargets([spell]);
        foreach (var pick in creatures[2..4]) game.Script(game.Alice).QueueTargets([pick]);
        (await game.CastAsync(game.Alice, reverberate)).Should().BeTrue();
        await game.ResolveAsync();

        creatures.Select(c => HasRestriction(game, c, block: true)).Should().Equal([true, true, true, true, false], "CR 707.10c");
    }

    /// <summary>Evasion given once blockers are declared undoes no block (CR 509.1h).</summary>
    [Fact]
    public async Task InfiltrateAfterBlocksLeavesTheBlock()
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library);
        var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var blocker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var infiltrate = game.Place(game.Alice, "Infiltrate", ZoneType.Hand);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            game.AddMana(game.Alice, "U");
            return new PriorityAction.CastSpell(infiltrate, []);
        });
        game.Script(game.Alice).QueueTargets([attacker]);

        var fought = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [attacker], (blocker, attacker));

        infiltrate.Zone.Should().Be(ZoneType.Graveyard, "the spell resolved after blocks");
        fought.Blocked(blocker, attacker).Should().BeTrue("CR 509.1h");
        fought.DealtBy(attacker, game.Bob).Should().Be(0);
    }

    /// <summary>Both instructions read one slot, so a target that stopped matching its printed words gets neither (CR 608.2b).</summary>
    [Fact]
    public async Task ATargetTakenByAnotherPlayerGetsNeitherInstruction()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await CastAt(game, "Stealth Mission", "2U", target);
        game.Services.Effects.Register(ControlEffects.Gain(target, game.Bob));
        await game.ResolveAsync();

        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0, "CR 608.2b");
        HasRestriction(game, target, block: false).Should().BeFalse("CR 608.2b");
    }

    /// <summary>The power limit of Break Through the Line is checked once, as the ability starts to resolve (CR 608.2b).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APowerLimitGatesBothInstructionsOnlyAsTheAbilityResolves(bool grownInResponse)
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Break Through the Line");
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "R");
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single(), target)).Should().BeTrue();
        void Grow() => game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(target, 1, 0));
        if (grownInResponse) Grow();
        await game.ResolveAsync();
        if (!grownInResponse) Grow();

        CombatAbilities.HasKeyword(target, "Haste").Should().Be(!grownInResponse);
        HasRestriction(game, target, block: false).Should().Be(!grownInResponse, "CR 608.2b, 611.2c");
    }

    /// <summary>An ability that names its own card reaches no new object (CR 400.7).</summary>
    [Fact]
    public async Task CephalidInkshrouderReturningInResponseGetsNeitherInstruction()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Cephalid Inkshrouder");
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        (await game.ActivateAsync(game.Alice, source.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        ScenarioKit.Leave(game, source, ZoneType.Exile);
        game.Enter(game.Alice, source);
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        CombatAbilities.HasKeyword(source, "Shroud").Should().BeFalse("CR 400.7");
        HasRestriction(game, source, block: false).Should().BeFalse("CR 400.7");
    }

    private static async Task CastAt(TestGame game, string name, string mana, params Permanent[] picks)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        game.Script(game.Alice).QueueTargets(picks);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, []))).Should().BeTrue(name);
    }

    private static Card Paragraph(TestGame game, string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new CombatRestrictionThisTurnFamily();
        var reading = PrintedLines.Of(row).Select(line => family.Read(row, line.RecordText)).OfType<LineReading>().Single();
        var builder = LineText.IsA(row, "Instant")
            ? CardDefinition.Instant("Restriction fixture", row.ManaCost!)
            : CardDefinition.Sorcery("Restriction fixture", row.ManaCost!);
        var card = (Card)DefinitionBuild.Build(builder.WithSpell(family.DefineSpell(reading)!), game.Alice);
        return game.Place(game.Alice, card, ZoneType.Hand);
    }
}

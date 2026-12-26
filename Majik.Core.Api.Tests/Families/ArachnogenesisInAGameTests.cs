using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(AttackerCountTokensAndPreventionFamily.FamilyName)]
public sealed partial class ArachnogenesisInAGameTests
{
    internal const string Arachnogenesis = "Arachnogenesis";
    private const string Family = "line." + AttackerCountTokensAndPreventionFamily.FamilyName;
    private const string Text = "Create X 1/2 green Spider creature tokens with reach, where X is the number of creatures attacking you. "
        + "Prevent all combat damage that would be dealt this turn by non-Spider creatures.";
    private static readonly AttackerCountTokensAndPreventionFamily Reader = new();

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static TheoryData<string> Cards() => Reader.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ARealAttackMakesOneSpiderAndTheNonSpiderAttackerDoesNoDamage(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        var foe = game.Bob;
        var spell = game.Place(you, name, ZoneType.Hand);
        var attacker = (Permanent)game.Place(foe, "Wind Drake");
        var hits = game.Record<CombatDamageDealtEvent>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(moved =>
        {
            if (moved.ToZone != ZoneType.Battlefield || moved.Card is not Permanent { IsToken: true } spider) return;
            game.Services.Replacements.Registered<DamageIntent>().OfType<PreventAllCombatDamageShield>()
                .Should().BeEmpty("token entry precedes the prevention instruction");
            game.Script(you).QueueBlockers(new BlockPlan([new(spider, attacker)]));
        });
        game.Script(foe).QueueAttackers(new CombatPlan([new(attacker, you)]));
        CastAt(game, you, spell);

        await game.RunTurnAsync(foe);

        var blocker = CheckSpiders(you, 1).Single();
        var hit = hits.Should().ContainSingle().Which;
        (hit.SourceCard, hit.TargetCard, hit.Amount).Should().Be((blocker, attacker, 1));
        you.LifeTotal.Should().Be(20);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StrictDeckConstructionLetsTheCardResolveInCombatAtBothTableSizes(int seats)
    {
        const string commander = "Ghalta, Primal Hunger";
        var repository = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Arachnogenesis], repository, seats).Should().BeEmpty();
        DeckCheck.Problems([new(commander, 1, IsCommander: true), new(Arachnogenesis, 1), new("Forest", 98)],
            [], GameFormat.Commander, repository, seats).Should().BeEmpty();
        var deck = new TestSeat(Deck: [Arachnogenesis, .. Enumerable.Repeat("Forest", 98)], Commanders: [commander]);
        using var game = new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var spell = you.Zones.Library.GetCards().Single(card => card.Name == Arachnogenesis);
        game.Services.Zones.MoveCard(spell, ZoneType.Library, ZoneType.Hand);
        var first = (Permanent)game.Place(foe, "Grizzly Bears");
        var second = (Permanent)game.Place(foe, "Hill Giant");
        game.Script(foe).QueueAttackers(new CombatPlan([new(first, you), new(second, you)]));
        CastAt(game, you, spell);
        await game.RunTurnAsync(foe);

        CheckSpiders(you, 2);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Players.Should().OnlyContain(player => player.LifeTotal == 40);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task OnlyDirectAttackersAreCountedAndPreventionReadsEffectiveSpiderTypesAcrossSeats()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var (you, foe, other) = (game.Alice, game.Bob, game.Carol);
        var gainedSpider = (Permanent)game.Place(foe, "Grizzly Bears");
        var lostSpider = (Permanent)game.Place(foe, "Giant Spider");
        var atWalker = (Permanent)game.Place(foe, "Hill Giant");
        var atOther = (Permanent)game.Place(foe, "Runeclaw Bear");
        var blocker = (Permanent)game.Place(other, "Hill Giant");
        var walker = (Planeswalker)game.Place(you, "Jace, the Mind Sculptor");
        var loyalty = walker.Loyalty;
        var spell = game.Place(you, Arachnogenesis, ZoneType.Hand);
        game.Script(foe).QueueAttackers(new CombatPlan(
            [new(gainedSpider, you), new(lostSpider, you), new(atWalker, walker), new(atOther, other)]));
        game.Script(other).QueueBlockers(new BlockPlan([new(blocker, atOther)]));
        CastAt(game, you, spell);
        game.Script(foe).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            CheckSpiders(you, 2);
            game.Services.Effects.Register(TypeEffects.AddSubtype(gainedSpider, CardSubtype.Spider, untilEndOfTurn: true));
            game.Services.Effects.Register(TypeEffects.LoseAllCreatureTypesUntilEndOfTurn(lostSpider));
            return PriorityAction.Pass;
        });
        var hits = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(foe);

        CheckSpiders(you, 2);
        hits.Select(hit => (hit.SourceCard, hit.TargetPlayer, hit.Amount)).Should().Equal((gainedSpider, you, 2));
        you.LifeTotal.Should().Be(18);
        other.LifeTotal.Should().Be(20);
        walker.Loyalty.Should().Be(loyalty);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task AnAttackerThatLeftAndReturnedWhileTheSpellWaitedDoesNotCount()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var attacker = (Permanent)game.Place(game.Bob, "Hill Giant");
        var departed = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.SetTurn(game.Bob, StepStateType.DeclareAttackers, turn: 2);
        var combat = LiveAttack.Declare(game.Bob, game.Alice, attacker, departed);
        var spell = game.Place(game.Alice, Arachnogenesis, ZoneType.Hand);
        await PayAndCast(game, game.Alice, spell);
        var old = departed.Ref;
        game.Leave(departed, ZoneType.Exile);
        game.Services.Zones.MoveCard(departed, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        departed.Ref.Should().NotBe(old);
        combat.IsAttacking(departed).Should().BeFalse();
        await game.ResolveAsync();

        CheckSpiders(game.Alice, 1);
    }

    [Fact]
    public async Task CreaturesPutOntoTheBattlefieldAttackingCountWhenTheSpellResolves()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var hero = (Permanent)game.Place(game.Bob, "Hero of Bladehold");
        var spell = game.Place(game.Alice, Arachnogenesis, ZoneType.Hand);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(hero, game.Alice)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            context.Combat!.Attacks.Count(attack => !attack.Declared).Should().Be(2);
            game.AddMana(game.Alice, "2G");
            return new PriorityAction.CastSpell(spell, []);
        });

        await game.RunTurnAsync(game.Bob);

        CheckSpiders(game.Alice, 3);
        game.Alice.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task AForeignOwnedSpellCountsItsCasterAndLeavesOtherDefendersUncounted()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var owner = game.Alice;
        var caster = game.Carol;
        var foe = game.Bob;
        var spell = (Card)game.Place(owner, Arachnogenesis, ZoneType.Exile);
        spell.GrantRuntimeExileCast(caster, PermittedCastPrice.ItsManaCost);
        var atOwner = (Permanent)game.Place(foe, "Hill Giant");
        var alsoAtOwner = (Permanent)game.Place(foe, "Runeclaw Bear");
        var atCaster = (Permanent)game.Place(foe, "Grizzly Bears");
        game.Script(foe).QueueAttackers(new CombatPlan([new(atOwner, owner), new(alsoAtOwner, owner), new(atCaster, caster)]));
        game.Script(caster).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(caster, "2G");
            return new PriorityAction.CastSpell(spell, [],
                AlternativeCost: new ExileCastAlternativeCost("Exiled spell", spell.RuntimeExileCastCost!));
        });

        await game.RunTurnAsync(foe);

        CheckSpiders(caster, 1);
        CheckSpiders(owner, 0);
        caster.LifeTotal.Should().Be(20);
        owner.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task ASpellCopyCountsTheAttackersOfItsOwnController()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var (you, foe, other) = (game.Alice, game.Bob, game.Carol);
        var first = (Permanent)game.Place(foe, "Grizzly Bears");
        var second = (Permanent)game.Place(foe, "Hill Giant");
        var third = (Permanent)game.Place(foe, "Runeclaw Bear");
        game.SetTurn(foe, StepStateType.DeclareAttackers, turn: 2);
        LiveAttack.Declare(foe, you, first);
        LiveAttack.Declare(foe, other, second, third);
        var spell = game.Place(you, Arachnogenesis, ZoneType.Hand);
        await PayAndCast(game, you, spell);
        using (game.Game.EnterScope()) SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, other);
        await game.ResolveAsync();

        CheckSpiders(you, 1);
        CheckSpiders(other, 2);
        game.Services.Replacements.Registered<DamageIntent>().OfType<PreventAllCombatDamageShield>().Should().HaveCount(2);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task TokenDoublingAndDamageThatCannotBePreventedUseTheirExistingReplacementPaths()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, Arachnogenesis, ZoneType.Hand);
        game.Place(game.Alice, "Parallel Lives");
        var skullcrack = game.Place(game.Bob, "Skullcrack", ZoneType.Hand);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(bear, game.Alice)]));
        CastAt(game, game.Alice, spell);
        game.Script(game.Bob).QueueTargets([game.Alice]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            CheckSpiders(game.Alice, 2);
            game.AddMana(game.Bob, "1R");
            return new PriorityAction.CastSpell(skullcrack, []);
        });

        await game.RunTurnAsync(game.Bob);

        CheckSpiders(game.Alice, 2);
        skullcrack.Zone.Should().Be(ZoneType.Graveyard);
        game.Alice.LifeTotal.Should().Be(15);
    }

    [Fact]
    public async Task TheShieldAllowsNoncombatDamageFromACreatureAndExpiresAtCleanup()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var pinger = (Permanent)game.Place(game.Bob, "Izzet Staticaster");
        var ability = pinger.Abilities.OfType<ActivatedAbility>().Single();
        var spell = game.Place(game.Alice, Arachnogenesis, ZoneType.Hand);
        var attacks = new CombatPlan([new(bear, game.Alice)]);
        game.Script(game.Bob).QueueAttackers(attacks);
        CastAt(game, game.Alice, spell);
        game.Script(game.Bob).QueueTargets([bear]);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareBlockers,
            _ => new PriorityAction.ActivateAbility(ability, []));
        var hits = game.Record<DamageDealtEvent>();
        var combatHits = game.Record<CombatDamageDealtEvent>();
        await game.RunTurnAsync(game.Bob);

        game.Alice.LifeTotal.Should().Be(20);
        hits.Select(hit => (hit.SourceCard, hit.TargetCard, hit.DamageType, hit.Amount)).Should().Equal((pinger, bear, DamageType.Ability, 1));
        combatHits.Should().BeEmpty();
        game.Services.Replacements.Registered<DamageIntent>().OfType<PreventAllCombatDamageShield>().Should().BeEmpty();
        game.Script(game.Bob).QueueAttackers(attacks);
        await game.RunTurnAsync(game.Bob);
        game.Alice.LifeTotal.Should().Be(18);
        combatHits.Select(hit => (hit.SourceCard, hit.TargetPlayer, hit.Amount)).Should().Equal((bear, game.Alice, 2));
    }

    [Fact]
    public async Task NoDirectAttackerStillPreventsDamageToAnOpponent()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var bear = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, Arachnogenesis, ZoneType.Hand);
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new(bear, game.Carol)]));
        CastAt(game, game.Alice, spell);
        await game.RunTurnAsync(game.Bob);

        CheckSpiders(game.Alice, 0);
        spell.Zone.Should().Be(ZoneType.Graveyard);
        game.Carol.LifeTotal.Should().Be(20);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task TheWholeSpellProofRequiresBothInstructionsAndTheirPrintedParameters()
    {
        var proof = ProofRunner.For(new AttackerCountTokensAndPreventionProof());
        var reading = proof.Cases.Should().ContainSingle().Which;
        await proof.Baseline(reading);
        (await proof.KillsLineRemoval(reading)).Should().BeTrue();
        foreach (var mutant in proof.Mutations(reading))
            (await proof.Kills(reading, mutant)).Should().BeTrue("the printed paragraph requires {0}", mutant);
    }

    [Theory]
    [InlineData("Create X 1/2 green Spider creature tokens with reach, where X is the number of creatures attacking you.")]
    [InlineData("Prevent all combat damage that would be dealt this turn by non-Spider creatures.")]
    [InlineData("Create X 1/2 green Spider creature tokens with reach, where X is the number of attacking creatures. Prevent all combat damage that would be dealt this turn by non-Spider creatures.")]
    [InlineData("Create X 1/2 green Spider creature tokens with flying, where X is the number of creatures attacking you. Prevent all combat damage that would be dealt this turn by non-Spider creatures.")]
    [InlineData("Create X 1/2 green Spider creature tokens with reach, where X is the number of creatures attacking you. Prevent all damage that would be dealt this turn by non-Spider creatures.")]
    [InlineData("Create X 1/2 green Spider creature tokens with reach, where X is the number of creatures attacking you. Prevent all combat damage that would be dealt to you this turn by non-Spider creatures.")]
    public void TheReaderLeavesPartialOrChangedSpellParagraphs(string text)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = text };
        Reader.Read(row, text).Should().BeNull();
    }

    [Fact]
    public void TheReaderAndWriterKeepTheExactOwnedParagraphAndInstructionOrder()
    {
        var quoted = $"Equipped creature has “Flying\n{Text}”";
        var mixed = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = $"{quoted}\n{Text}" };
        Reader.Read(mixed, Text).Should().BeNull();
        PrintedLines.Of(mixed).Should().OnlyContain(line => Reader.Read(mixed, line) == null);

        var row = new CardEntity { Name = "Fixture", TypeLine = "Instant", OracleText = Text };
        var owned = PrintedLines.Of(row).Where(line => Reader.Read(row, line) is not null).Should().ContainSingle().Which;
        owned.Number.Should().Be(1);
        var reading = Reader.Read(row, owned)!;
        Reader.Uncite(Reader.Cite(reading), row, owned).Should().Be(reading);
        Reader.TryRender(reading).Should().Be(Text);
        var frame = Reader.DefineSpell(reading)!;
        var writer = (IAbilitySourceWriter)Reader;
        var parts = ((EffectDef.Sequence)frame.Effect).Steps;
        writer.TryWriteSpell(frame, row.Name).Should().NotBeNull();
        writer.TryWriteSpell(new SpellDef(default, parts[0]), row.Name).Should().BeNull();
        writer.TryWriteSpell(new SpellDef(default, parts[1]), row.Name).Should().BeNull();
        writer.TryWriteSpell(new SpellDef(default, new EffectDef.Sequence(Seq.Of(parts[1], parts[0]))), row.Name).Should().BeNull();
    }

    internal static void CastAt(TestGame game, Player caster, ICard spell) =>
        game.Script(caster).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.AddMana(caster, "2G");
            return new PriorityAction.CastSpell(spell, []);
        });

    private static async Task PayAndCast(TestGame game, Player player, ICard spell)
    {
        game.AddMana(player, "2G");
        (await game.CastAsync(player, spell)).Should().BeTrue();
        player.ManaPool.IsEmpty.Should().BeTrue();
    }

    internal static Permanent[] CheckSpiders(Player owner, int count)
    {
        var tokens = owner.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        tokens.Should().HaveCount(count);
        foreach (var token in tokens)
        {
            token.Name.Should().Be("Spider Token");
            token.Owner.Should().BeSameAs(owner);
            token.Controller.Should().BeSameAs(owner);
            token.GetEffectiveSubtypes().Should().Equal(CardSubtype.Spider);
            token.GetEffectiveColors().Should().Equal(ManaColor.Green);
            (token.GetEffectivePower(), token.GetEffectiveToughness()).Should().Be((1, 2));
            CombatAbilities.HasReach(token).Should().BeTrue();
        }
        return tokens;
    }
}

public sealed class AttackerCountTokensAndPreventionProof : WholeLineProof<AttackerCountTokensAndPreventionFamily>
{
    protected override CardEntity Host(LineReading node) => EmbeddedCardRepository.Shared.GetByName(ArachnogenesisInAGameTests.Arachnogenesis)!;

    public override void Arrange(LineReading node, Scene scene)
    {
        var attacker = (Permanent)scene.Game.Place(scene.Game.Bob, "Grizzly Bears");
        scene.Game.Script(scene.Game.Bob).QueueAttackers(new CombatPlan([new(attacker, scene.You)]));
    }

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var spell = game.Place(scene.You, ArachnogenesisInAGameTests.Arachnogenesis, ZoneType.Hand);
        if (!omitLine) ArachnogenesisInAGameTests.CastAt(game, scene.You, spell);
        await game.RunTurnAsync(game.Bob);
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        ArachnogenesisInAGameTests.CheckSpiders(scene.You, 1);
        scene.You.LifeTotal.Should().Be(20);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        yield return node with { Parameters = node.Parameters.Replace("attacking-you", "all-attackers", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace(";1;2;", ";2;2;", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("green", "blue", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("reach", "flying", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("non-spider-combat", "all-combat", StringComparison.Ordinal) };
        yield return node with { Parameters = node.Parameters.Replace("this-turn", "next-combat", StringComparison.Ordinal) };
    }
}

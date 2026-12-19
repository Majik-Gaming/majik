using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// #5790 — the printed lines beside "Melee" (CR 702.121) on the cards with that keyword, and the two cards that grant
/// it without having it. The Melee lines themselves are the <c>melee</c> family's.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class MeleeCardsInAGameTests
{
    private const string Titan = "Depthshaker Titan";
    private const string Glory = "Glory to the Empire!";
    private const string Tifa = "Tifa, Martial Artist";
    private const string Titania = "Titania, Proud Pummeler";
    private const string Adriana = "Adriana, Captain of the Guard";
    private const string Skyhunter = "Skyhunter Strike Force";
    private const string Custodi = "Custodi Soulcaller";
    private const string Drogskol = "Drogskol Reinforcements";
    private const string Fang = "Fang of the Pack";
    private const string Ruffians = "Grenzo's Ruffians";
    private const string Stampede = "Vivien's Stampede";
    private const string Bears = "Grizzly Bears";

    private static TestSeat Seat() => new(Deck: ScenarioKit.Library);

    private static TestGame Two() => new(Seat(), Seat());

    private static TestGame Three() => new(Seat(), Seat(), Seat());

    private static Creature Ready(TestGame g, Player player, string name)
    {
        var creature = (Creature)g.Place(player, name);
        creature.ClearSummoningSickness();
        return creature;
    }

    private static Creature Giant(TestGame g, Player player, int size)
    {
        var giant = g.Place(player, new Creature("Test giant", "", size, size));
        giant.ClearSummoningSickness();
        return giant;
    }

    private static Planeswalker Walker(TestGame g, Player player) => g.Place(player, new Planeswalker("Test walker", "", 9));

    /// <summary>Runs <paramref name="act"/> at the next priority <paramref name="player"/> gets in the step.</summary>
    private static void At(TestGame g, Player player, StepStateType step, Action act) =>
        g.Script(player).QueuePriorityAt(step, _ =>
        {
            act();
            return PriorityAction.Pass;
        });

    private static void Attack(TestGame g, Player attacker, params (Creature Attacker, object Defender)[] attacks) =>
        g.Script(attacker).QueueAttackers(new CombatPlan(attacks
            .Select(a => a.Defender is Player player
                ? new AttackerDeclaration(a.Attacker, player)
                : new AttackerDeclaration(a.Attacker, (Planeswalker)a.Defender))
            .ToList()));

    private static IReadOnlyList<Permanent> Tokens(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(p => p.IsToken).ToList();

    private static (int Power, int Toughness) Size(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    // ── Depthshaker Titan ───────────────────────────────────────────────

    [Fact]
    [Validates(Titan, 1)]
    public async Task DepthshakerTitan_AnimatesTheArtifactsItTargets_AndSacrificesThemAtTheNextEndStep()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var stone = (Permanent)g.Place(you, "Mind Stone");
        var ring = (Permanent)g.Place(you, "Sol Ring");
        var spare = (Permanent)g.Place(you, "Fellwar Stone");
        var thopter = (Permanent)g.Place(you, "Ornithopter");
        var theirs = (Permanent)g.Place(foe, "Sol Ring");
        g.Script(you).QueueTargets([stone, ring]);

        await g.EnterAsync(you, Titan);
        await g.ResolveAsync();

        g.Script(you).TargetRequestsSeen.Last().LegalCandidates.Should().Contain([stone, ring, spare])
            .And.NotContain(thopter, "an artifact creature is not a noncreature artifact")
            .And.NotContain(theirs, "you don't control it");
        foreach (var animated in new[] { stone, ring })
        {
            animated.IsEffectivelyCreature().Should().BeTrue();
            Size(animated).Should().Be((3, 3));
        }

        spare.IsEffectivelyCreature().Should().BeFalse("it was not targeted");

        await g.BeginStepAsync(StepStateType.End);

        stone.Zone.Should().Be(ZoneType.Graveyard);
        ring.Zone.Should().Be(ZoneType.Graveyard);
        spare.Zone.Should().Be(ZoneType.Battlefield);
        thopter.Zone.Should().Be(ZoneType.Battlefield);
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 115.6 — "any number" includes none.
    [Validates(Titan, 1)]
    public async Task DepthshakerTitan_MayTargetNothing()
    {
        using var g = Two();
        var stone = (Permanent)g.Place(g.Alice, "Mind Stone");
        g.Script(g.Alice).QueueTargets([]);

        await g.EnterAsync(g.Alice, Titan);
        await g.ResolveAsync();
        await g.BeginStepAsync(StepStateType.End);

        stone.IsEffectivelyCreature().Should().BeFalse();
        stone.Zone.Should().Be(ZoneType.Battlefield);
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 701.21a — only a permanent you control can be sacrificed by you.
    [Validates(Titan, 1)]
    public async Task DepthshakerTitan_DoesNotSacrificeAnArtifactAnotherPlayerNowControls()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var stone = (Permanent)g.Place(you, "Mind Stone");
        g.Script(you).QueueTargets([stone]);
        await g.EnterAsync(you, Titan);
        await g.ResolveAsync();
        g.Services.Effects.Register(ControlEffects.Gain(stone, foe));

        await g.BeginStepAsync(StepStateType.End);

        stone.Zone.Should().Be(ZoneType.Battlefield);
        stone.Controller.Should().BeSameAs(foe);
    }

    [Fact] // CR 400.7 — a blinked artifact is a new object, which the delayed trigger does not know.
    [Validates(Titan, 1)]
    public async Task DepthshakerTitan_DoesNotSacrificeAnArtifactThatLeftAndReturned()
    {
        using var g = Two();
        var you = g.Alice;
        var stone = (Permanent)g.Place(you, "Mind Stone");
        g.Script(you).QueueTargets([stone]);
        await g.EnterAsync(you, Titan);
        await g.ResolveAsync();
        await ScenarioKit.Cast(g, you, "Cloudshift", "W", stone);
        await g.ResolveAsync();

        await g.BeginStepAsync(StepStateType.End);

        stone.Zone.Should().Be(ZoneType.Battlefield);
        stone.IsEffectivelyCreature().Should().BeFalse();
    }

    [Fact] // CR 707.2 — a token copy has the ability, and its controller chooses the artifacts.
    [Validates(Titan, 1)]
    public async Task DepthshakerTitan_ATokenCopyAnimatesToo()
    {
        using var g = Two();
        var you = g.Alice;
        var titan = (Creature)g.Place(you, Titan);
        var stone = (Permanent)g.Place(you, "Mind Stone");
        await ScenarioKit.Cast(g, you, "Cackling Counterpart", "1UU", titan);
        g.Script(you).QueueTargets([stone]);

        await g.ResolveAsync();

        Tokens(you).Should().ContainSingle();
        stone.IsEffectivelyCreature().Should().BeTrue();
        Size(stone).Should().Be((3, 3));
    }

    [Fact] // CR 702.10b, 702.19b, 702.121a — the turn it arrives it attacks, grows and tramples over.
    [Validates(Titan, 2)]
    public async Task DepthshakerTitan_ItsArtifactCreaturesHaveMeleeTrampleAndHaste()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var stone = (Permanent)g.Place(you, "Mind Stone");
        var blocker = Ready(g, foe, Bears);
        var bears = Ready(g, you, Bears);
        var theirThopter = (Creature)g.Place(foe, "Ornithopter");
        var card = g.Place(you, Titan, ZoneType.Hand);
        Creature? titan = null;
        (int, int)? titanSize = null, stoneSize = null;
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            g.AddMana(you, "5RR");
            return new PriorityAction.CastSpell(card, []);
        });
        g.Script(you).QueueTargets([stone]);
        g.Script(you).QueueAttackers(offered =>
        {
            titan = offered.OfType<Creature>().Single(c => c.Name == Titan);
            offered.Should().Contain(stone);
            return new CombatPlan([new(titan, foe), new(stone, foe)]);
        });
        g.Script(foe).QueueBlockers(new BlockPlan([new(blocker, (Permanent)card)]));
        At(g, you, StepStateType.DeclareBlockers, () =>
        {
            titanSize = Size(titan!);
            stoneSize = Size(stone);
            bears.HasEffectiveKeyword("Haste").Should().BeFalse("it is no artifact creature");
            bears.HasEffectiveKeyword("Trample").Should().BeFalse();
            bears.HasEffectiveKeyword("Melee").Should().BeFalse();
            theirThopter.HasEffectiveKeyword("Haste").Should().BeFalse("you don't control it");
        });

        await g.RunTurnAsync(you);

        titanSize.Should().Be((6, 6), "melee, one opponent attacked");
        stoneSize.Should().Be((4, 4));
        foe.LifeTotal.Should().Be(20 - 4 - 4, "6 power tramples 4 over a 2 toughness blocker");
    }

    // ── Glory to the Empire! ────────────────────────────────────────────

    [Theory] // CR 102.2, 102.3 — one token for each opponent.
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    [Validates(Glory, 1)]
    public async Task GloryToTheEmpire_CreatesAKlingonWarriorForEachOpponent(bool threeSeats, int expected)
    {
        using var g = threeSeats ? Three() : Two();

        await g.EnterAsync(g.Alice, Glory);
        await g.ResolveAsync();

        var tokens = Tokens(g.Alice);
        tokens.Should().HaveCount(expected);
        foreach (var token in tokens)
        {
            token.Name.Should().Be("Klingon Warrior Token", "CR 111.4: both subtypes are in the default name");
            Size(token).Should().Be((2, 1));
            token.GetEffectiveColors().Should().BeEquivalentTo([ManaColor.Red]);
            token.GetEffectiveSubtypes().Should().BeEquivalentTo([CardSubtype.Klingon, CardSubtype.Warrior]);
            token.HasEffectiveKeyword("Haste").Should().BeTrue();
        }

        foreach (var opponent in g.Players.Skip(1)) Tokens(opponent).Should().BeEmpty();
    }

    [Fact] // CR 800.4a — a player who has left is no opponent.
    [Validates(Glory, 1)]
    public async Task GloryToTheEmpire_CountsNoPlayerWhoHasLeft()
    {
        using var g = Three();
        g.Carol.LoseLife(20);
        g.CheckStateBasedActions();
        g.Carol.HasLost.Should().BeTrue();

        await g.EnterAsync(g.Alice, Glory);
        await g.ResolveAsync();

        Tokens(g.Alice).Should().ContainSingle();
    }

    [Fact] // CR 702.10b, 702.121a — the tokens attack the turn they are made, each with melee.
    [Validates(Glory, 1)]
    [Validates(Glory, 2)]
    public async Task GloryToTheEmpire_ItsTokensAttackAtOnce_AndCreaturesYouControlHaveMelee()
    {
        using var g = Three();
        var (you, bob, carol) = (g.Alice, g.Bob, g.Carol);
        var card = g.Place(you, Glory, ZoneType.Hand);
        var theirs = Ready(g, bob, Bears);
        List<(int, int)>? sizes = null;
        List<Permanent> attackers = [];
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            g.AddMana(you, "5R");
            return new PriorityAction.CastSpell(card, []);
        });
        g.Script(you).QueueAttackers(offered =>
        {
            attackers = offered.Where(p => p.IsToken).ToList();
            return new CombatPlan([new((Creature)attackers[0], bob), new((Creature)attackers[1], carol)]);
        });
        At(g, you, StepStateType.DeclareBlockers, () =>
        {
            sizes = attackers.Select(Size).ToList();
            theirs.HasEffectiveKeyword("Melee").Should().BeFalse("you don't control it");
        });

        await g.RunTurnAsync(you);

        sizes.Should().Equal([(4, 3), (4, 3)], "two opponents attacked: +2/+2 each");
        bob.LifeTotal.Should().Be(16);
        carol.LifeTotal.Should().Be(16);
    }

    [Fact] // CR 109.5 — "you" is whoever controls the enchantment now.
    [Validates(Glory, 2)]
    public async Task GloryToTheEmpire_UnderAnotherController_GivesItsCreaturesMelee()
    {
        using var g = Two();
        var mine = Ready(g, g.Alice, Bears);
        var theirs = Ready(g, g.Bob, Bears);
        var glory = (Permanent)g.Place(g.Alice, Glory);
        await g.ResolveAsync();
        mine.HasEffectiveKeyword("Melee").Should().BeTrue();

        g.Services.Effects.Register(ControlEffects.Gain(glory, g.Bob));
        g.Services.Effects.SyncAbilityGrants();

        mine.HasEffectiveKeyword("Melee").Should().BeFalse();
        theirs.HasEffectiveKeyword("Melee").Should().BeTrue();
    }

    // ── Tifa, Martial Artist ────────────────────────────────────────────

    [Theory] // CR 505.1a, 506.1 — once per turn there is one more combat phase.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [Validates(Tifa, 2)]
    public async Task Tifa_ASevenPowerHit_UntapsYourCreatures_AndAddsOneCombat(Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        table.Put(Tifa);
        var giant = Giant(g, you, 7);
        var idle = Ready(g, you, Bears);
        idle.Tap();
        var theirs = Ready(g, foe, Bears);
        theirs.Tap();
        var combats = 0;
        for (var i = 0; i < 3; i++)
        {
            g.Script(you).QueueAttackers(_ =>
            {
                combats++;
                return new CombatPlan([new(giant, foe)]);
            });
        }

        bool? theirsTapped = null;
        At(g, you, StepStateType.End, () => theirsTapped = theirs.IsTapped);

        await g.RunTurnAsync(you);

        combats.Should().Be(2, "the second combat phase is not the first, so it adds none");
        foe.LifeTotal.Should().Be(20 - 14);
        idle.IsTapped.Should().BeFalse("all creatures you control untap, attacker or not");
        theirsTapped.Should().BeTrue("you don't control it");
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact]
    [Validates(Tifa, 2)]
    public async Task Tifa_ASixPowerHit_DoesNothing()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        Ready(g, you, Tifa);
        var giant = Giant(g, you, 6);
        var combats = 0;
        for (var i = 0; i < 2; i++)
        {
            g.Script(you).QueueAttackers(_ =>
            {
                combats++;
                return new CombatPlan([new(giant, foe)]);
            });
        }

        await g.RunTurnAsync(you);

        combats.Should().Be(1);
        giant.IsTapped.Should().BeTrue();
        foe.LifeTotal.Should().Be(14);
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 603.2c, 510.2 — a planeswalker is no player.
    [Validates(Tifa, 2)]
    public async Task Tifa_DamageToAPlaneswalker_DoesNothing()
    {
        using var g = Two();
        var you = g.Alice;
        Ready(g, you, Tifa);
        var giant = Giant(g, you, 7);
        var walker = Walker(g, g.Bob);
        var combats = 0;
        for (var i = 0; i < 2; i++)
        {
            g.Script(you).QueueAttackers(_ =>
            {
                combats++;
                return new CombatPlan([new(giant, walker)]);
            });
        }

        await g.RunTurnAsync(you);

        combats.Should().Be(1);
        giant.IsTapped.Should().BeTrue();
    }

    [Fact] // CR 603.2c — one trigger for each player damaged, and each adds its combat in the first combat phase.
    [Validates(Tifa, 2)]
    public async Task Tifa_TwoPlayersHit_TriggersForEach()
    {
        using var g = Three();
        var (you, bob, carol) = (g.Alice, g.Bob, g.Carol);
        var tifa = Ready(g, you, Tifa);
        var first = Giant(g, you, 7);
        var second = Giant(g, you, 7);
        var fired = 0;
        g.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(e =>
        {
            if (ReferenceEquals(e.Ability.Source, tifa) && e.Ability is TriggeredAbility { KeywordName: not "Melee" }) fired++;
        });
        var combats = 0;
        g.Script(you).QueueAttackers(_ =>
        {
            combats++;
            return new CombatPlan([new(first, bob), new(second, carol)]);
        });
        for (var i = 0; i < 3; i++)
        {
            g.Script(you).QueueAttackers(_ =>
            {
                combats++;
                return CombatPlan.None;
            });
        }

        await g.RunTurnAsync(you);

        fired.Should().Be(2);
        combats.Should().Be(3, "both abilities resolve in the first combat phase");
    }

    [Fact] // CR 113.7a — the trigger does not need Tifa to resolve.
    [Validates(Tifa, 2)]
    public async Task Tifa_GoneWithItsTriggerOnTheStack_StillUntapsAndAddsTheCombat()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var tifa = Ready(g, you, Tifa);
        var giant = Giant(g, you, 7);
        var combats = 0;
        for (var i = 0; i < 2; i++)
        {
            g.Script(you).QueueAttackers(_ =>
            {
                combats++;
                return new CombatPlan([new(giant, foe)]);
            });
        }

        At(g, you, StepStateType.CombatDamage, () => ScenarioKit.Leave(g, tifa));

        await g.RunTurnAsync(you);

        tifa.Zone.Should().Be(ZoneType.Graveyard);
        combats.Should().Be(2);
        foe.LifeTotal.Should().Be(6);
    }

    // ── "Creatures you control have melee" ──────────────────────────────

    [Theory] // CR 109.5, 702.121b — your other creatures get it, under whoever controls the source.
    [InlineData(Titania, Variant.Plain)]
    [InlineData(Titania, Variant.ControlChange)]
    [InlineData(Titania, Variant.Copy)]
    [InlineData(Adriana, Variant.Plain)]
    [InlineData(Adriana, Variant.ControlChange)]
    [InlineData(Adriana, Variant.Copy)]
    [Validates(Titania, 3)]
    [Validates(Adriana, 2)]
    public async Task OtherCreaturesYouControlHaveMelee(string name, Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        var source = (Creature)table.Put(name);
        var bears = Ready(g, you, Bears);
        var theirs = Ready(g, foe, Bears);
        var fired = new List<TriggeredAbility>();
        g.Services.EventBus.Subscribe<Majik.Core.Domain.DomainEvents.TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility { KeywordName: "Melee" } trigger) fired.Add(trigger);
        });
        (int, int)? seen = null;
        theirs.HasEffectiveKeyword("Melee").Should().BeFalse();
        Attack(g, you, (bears, foe), (source, foe));
        At(g, you, StepStateType.DeclareBlockers, () => seen = Size(bears));

        await g.RunTurnAsync(you);

        seen.Should().Be((3, 3));
        fired.Count(t => ReferenceEquals(t.Source, source)).Should().Be(1, "it grants melee to other creatures only");
        fired.Count(t => ReferenceEquals(t.Source, bears)).Should().Be(1);

        ScenarioKit.Leave(g, source);
        g.Services.Effects.SyncAbilityGrants();
        bears.HasEffectiveKeyword("Melee").Should().BeFalse();
    }

    [Fact] // CR 702.121b — each instance triggers.
    [Validates(Titania, 3)]
    [Validates(Adriana, 2)]
    public async Task TitaniaAndAdriana_GiveEachOtherASecondMelee()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var titania = Ready(g, you, Titania);
        var adriana = Ready(g, you, Adriana);
        (int, int)? first = null, second = null;
        Attack(g, you, (titania, foe), (adriana, foe));
        At(g, you, StepStateType.DeclareBlockers, () => (first, second) = (Size(titania), Size(adriana)));

        await g.RunTurnAsync(you);

        first.Should().Be((5, 5));
        second.Should().Be((6, 6));
    }

    // ── Skyhunter Strike Force ──────────────────────────────────────────

    private const string Commander = "Isamaru, Hound of Konda";

    private static TestGame CommanderGame() => new(
        new TestSeat(Deck: ScenarioKit.Library, Commanders: [Commander]),
        new TestSeat(Deck: ScenarioKit.Library, Commanders: [Commander]),
        format: Majik.Core.Rules.GameFormat.Commander);

    private static async Task<Permanent> CastCommander(TestGame g, Player player)
    {
        var card = g.CommandersOf(player).Single();
        g.AddMana(player, "W");
        (await g.CastAsync(player, card)).Should().BeTrue();
        await g.ResolveAsync();
        return (Permanent)card;
    }

    [Fact] // CR 903.3 — a Lieutenant counts your own commander under your own control.
    [Validates(Skyhunter, 3)]
    public async Task SkyhunterStrikeForce_WithYourCommander_GivesOtherCreaturesMelee()
    {
        using var g = CommanderGame();
        var you = g.Alice;
        var force = (Permanent)g.Place(you, Skyhunter);
        var bears = Ready(g, you, Bears);
        bears.HasEffectiveKeyword("Melee").Should().BeFalse("no commander yet");

        var commander = await CastCommander(g, you);

        bears.HasEffectiveKeyword("Melee").Should().BeTrue();
        commander.HasEffectiveKeyword("Melee").Should().BeTrue();
        force.EffectiveAbilities.OfType<TriggeredAbility>().Count(a => a.KeywordName == "Melee")
            .Should().Be(1, "only its own: it grants to other creatures");

        g.Services.Effects.Register(ControlEffects.Gain(commander, g.Bob));
        g.Services.Effects.SyncAbilityGrants();
        bears.HasEffectiveKeyword("Melee").Should().BeFalse("you no longer control your commander");
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 903.3d — an opponent's commander is not yours, though you control it.
    [Validates(Skyhunter, 3)]
    public async Task SkyhunterStrikeForce_WithAnOpponentsCommander_GivesNothing()
    {
        using var g = CommanderGame();
        var (you, foe) = (g.Alice, g.Bob);
        g.Place(you, Skyhunter);
        var bears = Ready(g, you, Bears);
        g.SetTurn(foe);
        var commander = await CastCommander(g, foe);
        g.Services.Effects.Register(ControlEffects.Gain(commander, you));
        g.Services.Effects.SyncAbilityGrants();

        commander.Controller.Should().BeSameAs(you);
        bears.HasEffectiveKeyword("Melee").Should().BeFalse();
    }

    // ── Custodi Soulcaller ──────────────────────────────────────────────

    [Theory] // CR 508.6, 601.2c — X is the number of players you attacked, read as the target is chosen.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [Validates(Custodi, 2)]
    public async Task CustodiSoulcaller_AttackingOnePlayer_ReturnsAOneDrop(Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        var custodi = (Creature)table.Put(Custodi);
        var lions = g.Place(you, "Savannah Lions", ZoneType.Graveyard);
        var bears = g.Place(you, Bears, ZoneType.Graveyard);
        var ring = g.Place(you, "Sol Ring", ZoneType.Graveyard);
        var theirs = g.Place(foe, "Savannah Lions", ZoneType.Graveyard);
        g.Script(you).QueueTargets([lions]);
        Attack(g, you, (custodi, foe));

        await g.RunTurnAsync(you);

        g.Script(you).TargetRequestsSeen.Last().LegalCandidates.Should().Contain(lions)
            .And.NotContain(bears, "its mana value is 2 and X is 1")
            .And.NotContain(ring, "it is no creature card")
            .And.NotContain(theirs, "it is not in your graveyard");
        lions.Zone.Should().Be(ZoneType.Battlefield);
        ((Permanent)lions).Controller.Should().BeSameAs(you);
    }

    [Fact] // CR 508.6 — two opponents attacked, X is 2.
    [Validates(Custodi, 2)]
    public async Task CustodiSoulcaller_AttackingTwoPlayers_ReturnsATwoDrop_EvenIfItDiesFirst()
    {
        using var g = Three();
        var (you, bob, carol) = (g.Alice, g.Bob, g.Carol);
        var custodi = Ready(g, you, Custodi);
        var other = Ready(g, you, Bears);
        var bears = g.Place(you, Bears, ZoneType.Graveyard);
        var giant = g.Place(you, "Hill Giant", ZoneType.Graveyard);
        g.Script(you).QueueTargets([bears]);
        Attack(g, you, (custodi, bob), (other, carol));
        At(g, you, StepStateType.DeclareAttackers, () => ScenarioKit.Leave(g, custodi));

        await g.RunTurnAsync(you);

        g.Script(you).TargetRequestsSeen.Last().LegalCandidates.Should().Contain(bears).And.NotContain(giant);
        bears.Zone.Should().Be(ZoneType.Battlefield, "the ability resolves without its source (CR 113.7a)");
        giant.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact] // CR 508.6 — a planeswalker attacked is no player attacked: X is 0.
    [Validates(Custodi, 2)]
    public async Task CustodiSoulcaller_AttackingOnlyAPlaneswalker_ReturnsOnlyManaValueZero()
    {
        using var g = Two();
        var you = g.Alice;
        var custodi = Ready(g, you, Custodi);
        var walker = Walker(g, g.Bob);
        var thopter = g.Place(you, "Ornithopter", ZoneType.Graveyard);
        var lions = g.Place(you, "Savannah Lions", ZoneType.Graveyard);
        g.Script(you).QueueTargets([thopter]);
        Attack(g, you, (custodi, walker));

        await g.RunTurnAsync(you);

        g.Script(you).TargetRequestsSeen.Last().LegalCandidates.Should().Contain(thopter).And.NotContain(lions);
        thopter.Zone.Should().Be(ZoneType.Battlefield);
    }

    // ── Drogskol Reinforcements ─────────────────────────────────────────

    private const string Spirit = "Selfless Spirit"; // 2/1 flying Spirit

    [Theory] // CR 109.5 — your other Spirits have melee.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [Validates(Drogskol, 2)]
    public async Task DrogskolReinforcements_OtherSpiritsYouControlHaveMelee(Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        table.Put(Drogskol);
        var spirit = Ready(g, you, Spirit);
        var bears = Ready(g, you, Bears);
        var theirs = Ready(g, foe, Spirit);
        (int, int)? seen = null, plain = null;
        theirs.HasEffectiveKeyword("Melee").Should().BeFalse();
        Attack(g, you, (spirit, foe), (bears, foe));
        At(g, you, StepStateType.DeclareBlockers, () => (seen, plain) = (Size(spirit), Size(bears)));

        await g.RunTurnAsync(you);

        seen.Should().Be((3, 2));
        plain.Should().Be((2, 2), "a Bear is no Spirit");
    }

    [Theory] // CR 615.1 — noncombat damage to your Spirits is prevented; other damage is dealt.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [Validates(Drogskol, 3)]
    public async Task DrogskolReinforcements_PreventsNoncombatDamageToYourSpirits(Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        var drogskol = (Creature)table.Put(Drogskol);
        var spirit = Ready(g, you, Spirit);
        var bears = Ready(g, you, Bears);
        var theirs = Ready(g, foe, Spirit);

        foreach (var target in new[] { spirit, drogskol, bears, theirs })
        {
            await ScenarioKit.Cast(g, foe, "Lightning Bolt", "R", target);
            await g.ResolveAsync();
        }

        spirit.Zone.Should().Be(ZoneType.Battlefield);
        spirit.Damage.Should().Be(0);
        drogskol.Zone.Should().Be(ZoneType.Battlefield, "it is a Spirit you control itself");
        drogskol.Damage.Should().Be(0);
        bears.Zone.Should().Be(ZoneType.Graveyard);
        theirs.Zone.Should().Be(ZoneType.Graveyard, "you don't control it");
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 615.12 — damage that can't be prevented is dealt.
    [Validates(Drogskol, 3)]
    public async Task DrogskolReinforcements_DoesNotPreventDamageThatCantBePrevented()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        Ready(g, you, Drogskol);
        var spirit = Ready(g, you, Spirit);
        await ScenarioKit.Cast(g, foe, "Skullcrack", "1R", foe);
        await g.ResolveAsync();

        await ScenarioKit.Cast(g, foe, "Lightning Bolt", "R", spirit);
        await g.ResolveAsync();

        spirit.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Fact] // CR 510.2 — combat damage is not noncombat damage.
    [Validates(Drogskol, 3)]
    public async Task DrogskolReinforcements_DoesNotPreventCombatDamage()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        Ready(g, you, Drogskol);
        var spirit = Ready(g, you, Spirit);
        var blocker = Ready(g, foe, "Giant Spider");
        Attack(g, you, (spirit, foe));
        g.Script(foe).QueueBlockers(new BlockPlan([new(blocker, spirit)]));

        await g.RunTurnAsync(you);

        spirit.Zone.Should().Be(ZoneType.Graveyard);
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // CR 613.1f — without its abilities it prevents nothing.
    [Validates(Drogskol, 3)]
    public async Task DrogskolReinforcements_WithNoAbilities_PreventsNothing()
    {
        using var g = Two();
        var drogskol = Ready(g, g.Alice, Drogskol);
        var spirit = Ready(g, g.Alice, Spirit);
        g.Services.Effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(drogskol));
        g.Services.Effects.SyncAbilityGrants();

        await ScenarioKit.Cast(g, g.Bob, "Lightning Bolt", "R", spirit);
        await g.ResolveAsync();

        spirit.Zone.Should().Be(ZoneType.Graveyard);
    }

    // ── Fang of the Pack ────────────────────────────────────────────────

    [Theory] // CR 507.1, 603.2b — at your combat, another creature of yours gains melee until end of turn.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.Copy)]
    [Validates(Fang, 2)]
    public async Task FangOfThePack_AtYourCombat_AnotherCreatureOfYoursGainsMelee(Variant variant)
    {
        using var g = Table.New(variant, ScenarioKit.Library);
        var table = Table.Of(g);
        var (you, foe) = (table.You, table.Foe);
        var fang = (Creature)table.Put(Fang);
        var bears = Ready(g, you, Bears);
        var theirs = Ready(g, foe, Bears);
        (int, int)? seen = null;
        g.Script(you).QueueTargets([bears]);
        Attack(g, you, (bears, foe));
        At(g, you, StepStateType.DeclareBlockers, () => seen = Size(bears));

        await g.RunTurnAsync(you);

        g.Script(you).TargetRequestsSeen.Last().LegalCandidates.Should().Contain(bears)
            .And.NotContain(fang, "\"another\"")
            .And.NotContain(theirs, "you don't control it");
        seen.Should().Be((3, 3));
        bears.HasEffectiveKeyword("Melee").Should().BeFalse("until end of turn (CR 514.2)");
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // "your turn" — nothing at an opponent's combat.
    [Validates(Fang, 2)]
    public async Task FangOfThePack_DoesNothingAtAnOpponentsCombat()
    {
        using var g = Two();
        Ready(g, g.Alice, Fang);
        Ready(g, g.Alice, Bears);

        await g.RunTurnAsync(g.Bob);

        g.Script(g.Alice).TargetRequestsSeen.Should().BeEmpty();
    }

    // ── Grenzo's Ruffians ───────────────────────────────────────────────

    [Theory] // CR 102.3, 702.121a — the other opponents take what the one hit took.
    [InlineData(Variant.Plain)]
    [InlineData(Variant.ControlChange)]
    [InlineData(Variant.ThreeSeats)]
    [Validates(Ruffians, 2)]
    public async Task GrenzosRuffians_DealsThatMuchToEachOtherOpponent(Variant variant)
    {
        using var g = Three();
        var (you, hit, other) = variant == Variant.ThreeSeats
            ? (g.Carol, g.Alice, g.Bob)
            : (g.Alice, g.Bob, g.Carol);
        var ruffians = variant == Variant.ControlChange
            ? (Creature)ScenarioKit.Steal(g, g.Bob, you, Ruffians)
            : (Creature)g.Place(you, Ruffians);
        ruffians.ClearSummoningSickness();
        g.SetTurn(you);
        Attack(g, you, (ruffians, hit));

        await g.RunTurnAsync(you);

        hit.LifeTotal.Should().Be(17, "2 power and melee for one opponent");
        other.LifeTotal.Should().Be(17);
        you.LifeTotal.Should().Be(20);
    }

    [Fact] // CR 608.2h — the damage is dealt though the Ruffians are gone.
    [Validates(Ruffians, 2)]
    public async Task GrenzosRuffians_GoneWithItsTriggerOnTheStack_StillDealsIt()
    {
        using var g = Three();
        var (you, bob, carol) = (g.Alice, g.Bob, g.Carol);
        var ruffians = Ready(g, you, Ruffians);
        Attack(g, you, (ruffians, bob));
        At(g, you, StepStateType.CombatDamage, () => ScenarioKit.Leave(g, ruffians));

        await g.RunTurnAsync(you);

        ruffians.Zone.Should().Be(ZoneType.Graveyard);
        carol.LifeTotal.Should().Be(17);
        bob.LifeTotal.Should().Be(17);
    }

    // Regression guard: a "nothing happens" case, which also holds without the line.
    [Fact] // A planeswalker's controller was dealt nothing.
    [Validates(Ruffians, 2)]
    public async Task GrenzosRuffians_HittingAPlaneswalker_DoesNothing()
    {
        using var g = Three();
        var ruffians = Ready(g, g.Alice, Ruffians);
        var walker = Walker(g, g.Bob);
        Attack(g, g.Alice, (ruffians, walker));

        await g.RunTurnAsync(g.Alice);

        g.Bob.LifeTotal.Should().Be(20);
        g.Carol.LifeTotal.Should().Be(20);
    }

    // ── Vivien's Stampede ───────────────────────────────────────────────

    private static void CastAt(TestGame g, Player player, StepStateType step, ICard card) =>
        g.Script(player).QueuePriorityAt(step, _ =>
        {
            g.AddMana(player, "4GG");
            return new PriorityAction.CastSpell(card, []);
        });

    [Fact]
    [Validates(Stampede, 1)]
    public async Task ViviensStampede_CreaturesYouControlGainVigilanceTrampleAndMelee()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var bears = Ready(g, you, Bears);
        var theirs = Ready(g, foe, Bears);
        var card = g.Place(you, Stampede, ZoneType.Hand);
        CastAt(g, you, StepStateType.PreCombatMain, card);
        Attack(g, you, (bears, foe));
        (int, int)? seen = null;
        At(g, you, StepStateType.DeclareBlockers, () =>
        {
            seen = Size(bears);
            bears.IsTapped.Should().BeFalse("vigilance");
            bears.HasEffectiveKeyword("Trample").Should().BeTrue();
            theirs.HasEffectiveKeyword("Melee").Should().BeFalse();
        });

        await g.RunTurnAsync(you);

        seen.Should().Be((3, 3));
        bears.HasEffectiveKeyword("Melee").Should().BeFalse("until end of turn");
        bears.HasEffectiveKeyword("Vigilance").Should().BeFalse();
    }

    [Fact] // CR 505.1a, 603.7 — drawn at the next main phase, counting each player dealt combat damage.
    [Validates(Stampede, 2)]
    public async Task ViviensStampede_DrawsForEachPlayerDealtCombatDamage_AtTheNextMainPhase()
    {
        using var g = Three();
        var (you, bob, carol) = (g.Alice, g.Bob, g.Carol);
        var first = Ready(g, you, Bears);
        var second = Ready(g, you, Bears);
        var card = g.Place(you, Stampede, ZoneType.Hand);
        CastAt(g, you, StepStateType.PreCombatMain, card);
        Attack(g, you, (first, bob), (second, carol));
        int? atBlockers = null;
        At(g, you, StepStateType.DeclareBlockers, () => atBlockers = you.Zones.Hand.GetCards().Count());

        await g.RunTurnAsync(you);

        atBlockers.Should().Be(1, "the turn's draw; nothing yet");
        you.Zones.Hand.GetCards().Should().HaveCount(3);
    }

    [Fact] // CR 603.7b — cast in the last main phase, there is no next one this turn, and none on a later turn.
    [Validates(Stampede, 2)]
    public async Task ViviensStampede_CastAfterCombat_DrawsNothing()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var bears = Ready(g, you, Bears);
        var card = g.Place(you, Stampede, ZoneType.Hand);
        Attack(g, you, (bears, foe));
        CastAt(g, you, StepStateType.PostCombatMain, card);

        await g.RunTurnAsync(you);
        await g.RunTurnAsync(you, turn: 4);

        foe.LifeTotal.Should().Be(18);
        you.Zones.Hand.GetCards().Should().HaveCount(2, "the two turns' own draws");
    }

    [Fact] // CR 707.10 — a copy of the spell sets up its own draw.
    [Validates(Stampede, 2)]
    public async Task ViviensStampede_Copied_DrawsTwice()
    {
        using var g = Two();
        var (you, foe) = (g.Alice, g.Bob);
        var bears = Ready(g, you, Bears);
        var card = g.Place(you, Stampede, ZoneType.Hand);
        var reverberate = g.Place(you, ScenarioKit.SpellCopier, ZoneType.Hand);
        CastAt(g, you, StepStateType.PreCombatMain, card);
        g.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            g.AddMana(you, "RR");
            g.Script(you).QueueTargets([g.Services.Stack.GetAll().Single()]);
            return new PriorityAction.CastSpell(reverberate, []);
        });
        Attack(g, you, (bears, foe));

        await g.RunTurnAsync(you);

        you.Zones.Hand.GetCards().Should().HaveCount(3, "the turn's draw and one card from each");
    }
}

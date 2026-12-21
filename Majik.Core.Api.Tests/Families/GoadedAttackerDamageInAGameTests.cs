using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardData.Defined.Generated;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Combat.Declarations;
using Majik.Core.Game;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class GoadedAttackerDamageInAGameTests
{
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = GoadedAttackerDamagePartition.Name;

    private static TriggeredAbilityDef PrintedFrame()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(VengefulAncestor.CardName)!;
        var reading = Assert.IsType<LineReading>(new TriggeredLineFamily().Read(card, PrintedLines.Of(card).Single(line => line.Number == 3)));
        return Assert.IsType<TriggeredAbilityDef>(TriggeredLineFamily.Frame(reading));
    }

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task ThePrintedLineAndItsHostileMutations(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutation in runner.Mutations(reading).Cast<LineReading>())
            Assert.True(await runner.Kills(reading, mutation), mutation.Parameters);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task EachGoadedAttackerDealsOneDamageToItsControllerWhoeverGoadedIt()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        Observer(game, game.Alice);
        var toAlice = Creature(game, game.Bob, "Toward the observer");
        var toCarol = Creature(game, game.Bob, "Toward the third seat");
        var plain = Creature(game, game.Bob, "Not goaded");
        Assert.True(game.Game.Goad(game.Carol, toAlice));
        Assert.True(game.Game.Goad(game.Alice, toCarol));
        Assert.True(game.Game.Goad(game.Carol, toCarol));
        var hits = game.Record<DamageDealtEvent>();
        var life = game.Players.ToDictionary(player => player, player => player.LifeTotal);

        await Declare(game, game.Bob, (toAlice, game.Alice), (toCarol, game.Alice),
            (plain, game.Carol));
        await Announce(game, game.Bob);
        Assert.Equal(2, game.Services.Stack.GetAll().OfType<TriggeredAbility>().Count());
        Assert.All(game.Services.Stack.GetAll().OfType<TriggeredAbility>(), firing => Assert.Same(game.Alice, firing.Controller));
        await game.ResolveAsync();

        AssertDealt(hits, game.Bob, toAlice, toCarol);
        Assert.Equal(life[game.Bob] - 2, game.Bob.LifeTotal);
        Assert.Equal(life[game.Alice], game.Alice.LifeTotal);
        Assert.Equal(life[game.Carol], game.Carol.LifeTotal);
    }

    [Fact]
    public async Task TheObserversOwnCreaturesAndTheObserverItselfCount()
    {
        using var game = new TestGame();
        var observer = Observer(game, game.Alice);
        var own = Creature(game, game.Alice, "Own creature");
        Assert.True(game.Game.Goad(game.Bob, observer));
        Assert.True(game.Game.Goad(game.Bob, own));
        var hits = game.Record<DamageDealtEvent>();

        await Declare(game, game.Alice, (observer, game.Bob), (own, game.Bob));
        await Announce(game, game.Alice);
        await game.ResolveAsync();

        AssertDealt(hits, game.Alice, observer, own);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDesignationIsReadAsTheAttackIsDeclared(bool goadedAfterwards)
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        if (!goadedAfterwards) Assert.True(game.Game.Goad(game.Alice, attacker));
        var hits = game.Record<DamageDealtEvent>();

        await Declare(game, game.Bob, (attacker, game.Alice));
        if (goadedAfterwards) Assert.True(game.Game.Goad(game.Alice, attacker));
        else Assert.True(game.Game.RemoveResolvedGoads(attacker));
        await Announce(game, game.Bob);
        await game.ResolveAsync();

        if (goadedAfterwards) Assert.Empty(hits);
        else AssertDealt(hits, game.Bob, attacker);
    }

    [Fact]
    public async Task AStaticGoadCounts()
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        StaticGoad(game, game.Alice);
        var hits = game.Record<DamageDealtEvent>();

        await Declare(game, game.Bob, (attacker, game.Alice));
        await Announce(game, game.Bob);
        await game.ResolveAsync();

        Assert.Contains(hits, hit => ReferenceEquals(hit.SourceCard, attacker));
    }

    [Fact]
    public async Task ACreaturePutOntoTheBattlefieldAttackingWasNotDeclared()
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        var attacker = game.Place(game.Alice, new Creature("Entrant", "", 1, 1), ZoneType.Hand);
        var other = Creature(game, game.Alice, "Declared earlier");
        LiveAttack.Declare(game.Alice, game.Bob, other);
        StaticGoad(game, game.Alice);
        using (game.Game.EnterScope())
            await EntersAttacking.PutAsync(ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice),
                    chosenTargets: null), attacker,
                () => game.Services.Zones.MoveCard(attacker, ZoneType.Hand, ZoneType.Battlefield, game.Alice), defender: game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        await Announce(game, game.Alice);
        await game.ResolveAsync();
        Assert.Empty(hits);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task TheDamageIsDealtToTheAttackersControllerAtResolutionAndTheFiringStaysTheObservers()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var observer = Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        Assert.True(game.Game.Goad(game.Alice, attacker));
        var hits = game.Record<DamageDealtEvent>();

        await Declare(game, game.Bob, (attacker, game.Carol));
        await Announce(game, game.Bob);
        game.Services.Effects.Register(ControlEffects.Gain(observer, game.Bob));
        game.Leave(observer, ZoneType.Exile);
        game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(game.Services.Stack.GetAll()));
        Assert.Same(game.Alice, firing.Controller);
        await game.ResolveAsync();

        AssertDealt(hits, game.Carol, attacker);
    }

    [Theory]
    [InlineData("stolen then blinked")]
    [InlineData("died")]
    [InlineData("token")]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ADepartedAttackerDealsToWhoeverControlledItLast(string departure)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        if (departure == "token")
        {
            using (game.Game.EnterScope())
                attacker = Assert.Single(TokenFactory.CreateCopies(attacker, game.Bob, 1, game.Services.Zones));
            attacker.ClearSummoningSickness();
        }

        Assert.True(game.Game.Goad(game.Alice, attacker));
        var declared = attacker.Ref;
        var hits = game.Record<DamageDealtEvent>();
        await Declare(game, game.Bob, (attacker, game.Carol));
        await Announce(game, game.Bob);
        var recipient = game.Bob;
        if (departure == "stolen then blinked")
        {
            game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
            recipient = game.Carol;
            game.Leave(attacker, ZoneType.Exile);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(attacker, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }
        else game.Leave(attacker, ZoneType.Graveyard);
        await game.ResolveAsync();

        var hit = Assert.Single(hits);
        Assert.Same(recipient, hit.TargetPlayer);
        Assert.Equal(declared, hit.ExplicitSource?.Object);
        Assert.Equal(1, hit.Amount);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyOfTheObserverFiresForItsOwnController()
    {
        using var game = new TestGame();
        var observer = Observer(game, game.Alice);
        using (game.Game.EnterScope()) TokenFactory.CreateCopies(observer, game.Bob, 1, game.Services.Zones);
        var first = Creature(game, game.Bob, "First");
        var second = Creature(game, game.Bob, "Second");
        Assert.True(game.Game.Goad(game.Alice, first));
        Assert.True(game.Game.Goad(game.Alice, second));
        var hits = game.Record<DamageDealtEvent>();

        await Declare(game, game.Bob, (first, game.Alice), (second, game.Alice));
        await Announce(game, game.Bob);
        var firings = game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToList();
        Assert.Equal(2, firings.Count(firing => ReferenceEquals(firing.Controller, game.Alice)));
        Assert.Equal(2, firings.Count(firing => ReferenceEquals(firing.Controller, game.Bob)));
        await game.ResolveAsync();

        Assert.Equal(4, hits.Count);
        Assert.All(hits, hit => Assert.Same(game.Bob, hit.TargetPlayer));
    }

    [Theory]
    [InlineData("prevented once")]
    [InlineData("lifelink")]
    [InlineData("infect")]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task TheDamageIsOrdinaryDamageFromTheAttacker(string kind)
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        var definition = CardDefinition.Creature("Keyword attacker", "", 2, 2);
        if (kind == "lifelink") definition.WithKeyword("Lifelink");
        if (kind == "infect") definition.WithKeyword("Infect");
        var first = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(definition.Build(), game.Bob));
        first.ClearSummoningSickness();
        var second = Creature(game, game.Bob, "Second");
        Assert.True(game.Game.Goad(game.Alice, first));
        Assert.True(game.Game.Goad(game.Alice, second));
        if (kind == "prevented once")
        {
            game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
                (intent, _) => ReferenceEquals(intent.TargetPlayer, game.Bob),
                (_, _) => null, oneShot: true));
        }

        var life = game.Bob.LifeTotal;
        await Declare(game, game.Bob, (first, game.Alice), (second, game.Alice));
        await Announce(game, game.Bob);
        await game.ResolveAsync();

        // Two hits of 1: one is prevented, offset by lifelink or dealt as poison, the other costs 1 life.
        Assert.Equal(life - 1, game.Bob.LifeTotal);
        Assert.Equal(kind == "infect" ? 1 : 0, game.Bob.PoisonCounters);
    }

    // CR 616.1, 616.1f: the damaged player orders the doubling and the halving of each hit, and the attacker stays the source.
    [Fact]
    public async Task ItsControllerOrdersTheReplacementsOfEachHit()
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        game.Place(game.Alice, "Furnace of Rath");
        game.Place(game.Bob, "Gisela, Blade of Goldnight");
        var first = Creature(game, game.Bob, "First");
        var second = Creature(game, game.Bob, "Second");
        Assert.True(game.Game.Goad(game.Alice, first));
        Assert.True(game.Game.Goad(game.Alice, second));
        game.Script(game.Bob).QueueReplacementOrder(0);
        game.Script(game.Bob).QueueReplacementOrder(1);
        var hits = game.Record<DamageDealtEvent>();
        var life = game.Bob.LifeTotal;

        await Declare(game, game.Bob, (first, game.Alice), (second, game.Alice));
        await Announce(game, game.Bob);
        await game.ResolveAsync();

        // 1 doubled then halved is 1. 1 halved, rounded up in the prevention, is 0 and there is nothing left to double.
        Assert.Equal(2, game.Script(game.Bob).ReplacementOrdersAsked.Count);
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
        var hit = Assert.Single(hits);
        Assert.Equal(1, hit.Amount);
        Assert.Same(game.Bob, hit.TargetPlayer);
        Assert.Contains(hit.SourceCard, new[] { first, second });
        Assert.Equal(life - 1, game.Bob.LifeTotal);
    }

    // CR 500.8, 508.3a: each declaration is its own event, with the goad read again for each.
    [Fact]
    public async Task EachCombatPhaseOfATurnReadsItsOwnDeclaration()
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Mountain", 5).ToArray());
        using var game = new TestGame(seat, seat, seat);
        Observer(game, game.Alice);
        var always = Vigilant("Goaded for both");
        var later = Vigilant("Goaded for the second");
        var earlier = Vigilant("Goaded for the first");
        Assert.True(game.Game.Goad(game.Alice, always));
        Assert.True(game.Game.Goad(game.Alice, earlier));
        var hits = game.Record<DamageDealtEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var plan = new CombatPlan([new(always, game.Carol), new(later, game.Carol), new(earlier, game.Carol)]);
        game.Script(game.Bob).QueueAttackers(plan);
        game.Script(game.Bob).QueueAttackers(plan);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            AdditionalCombatRegistryProvider.Current.EnqueueAdditional();
            Assert.True(game.Game.Goad(game.Alice, later));
            Assert.True(game.Game.RemoveResolvedGoads(earlier));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(6, attacks.Count);
        var own = hits.Where(hit => hit.DamageType == DamageType.Ability).ToList();
        Assert.All(own, hit => Assert.Same(game.Bob, hit.TargetPlayer));
        Assert.Equal(2, own.Count(hit => ReferenceEquals(hit.SourceCard, always)));
        Assert.Single(own, hit => ReferenceEquals(hit.SourceCard, later));
        Assert.Single(own, hit => ReferenceEquals(hit.SourceCard, earlier));

        Permanent Vigilant(string name)
        {
            var creature = game.Place(game.Bob, (Permanent)DefinitionBuild.Build(
                CardDefinition.Creature(name, "", 1, 1).WithKeyword("Vigilance").Build(), game.Bob));
            creature.ClearSummoningSickness();
            return creature;
        }
    }

    // CR 800.4a, 800.4m: the goad outlives the goader, and the observer's waiting ability leaves with its controller.
    [Theory]
    [InlineData("goader")]
    [InlineData("observer")]
    public async Task APlayerWhoLeavesTakesOnlyTheirOwnAbilities(string leaver)
    {
        using var game = new TestGame(carol: new(), dave: new());
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        Assert.True(game.Game.Goad(game.Carol, attacker));
        var hits = game.Record<DamageDealtEvent>();
        if (leaver == "goader") game.Game.Leave(game.Carol, LeaveReason.Conceded);
        await Declare(game, game.Bob, (attacker, game.Alice));
        await Announce(game, game.Bob);
        Assert.Single(game.Services.Stack.GetAll());
        if (leaver == "observer") game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        if (leaver == "observer") Assert.Empty(hits);
        else AssertDealt(hits, game.Bob, attacker);
    }

    [Fact]
    public async Task ARecipientWhoLeftTheGameIsDealtNothing()
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        Assert.True(game.Game.Goad(game.Alice, attacker));
        var hits = game.Record<DamageDealtEvent>();
        await Declare(game, game.Bob, (attacker, game.Carol));
        await Announce(game, game.Bob);
        game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringResolvesIndependentlyInANestedFork(bool stacked)
    {
        using var game = new TestGame();
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        Assert.True(game.Game.Goad(game.Alice, attacker));
        await Declare(game, game.Bob, (attacker, game.Alice));
        if (stacked) await Announce(game, game.Bob);

        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        var life = game.Bob.LifeTotal;
        foreach (var sandbox in new[] { child, parent })
        {
            Assert.True(sandbox.State.IsComplete);
            var clone = Assert.IsAssignableFrom<Permanent>(sandbox.Game.TryGet(attacker.Ref));
            var controller = clone.Controller!;
            using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(life - 1, controller.LifeTotal);
            Assert.Equal(life, game.Bob.LifeTotal);
        }

        await game.ResolveAsync();
        Assert.Equal(life - 1, game.Bob.LifeTotal);
    }

    // CR 400.7, 608.2h: a copy taken after the attacker changed hands, or left and returned, keeps the same recipient.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ANestedForkKeepsTheRecipientAfterAControlChangeOrABlink(bool blinked, bool stacked)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        Observer(game, game.Alice);
        var attacker = Creature(game, game.Bob, "Attacker");
        Assert.True(game.Game.Goad(game.Alice, attacker));
        var declared = attacker.Ref;
        await Declare(game, game.Bob, (attacker, game.Carol));
        if (stacked) await Announce(game, game.Bob);
        game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
        Assert.Same(game.Carol, attacker.Controller);
        if (blinked)
        {
            game.Leave(attacker, ZoneType.Exile);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(attacker, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
            Assert.Same(game.Bob, attacker.Controller);
        }

        var before = game.Players.Select(player => player.LifeTotal).ToArray();
        var after = game.Players.Select(player => player.LifeTotal - (ReferenceEquals(player, game.Carol) ? 1 : 0)).ToArray();
        var parent = Fork(game.Game);
        var child = Fork(parent.Game);
        foreach (var sandbox in new[] { child, parent })
        {
            Assert.True(sandbox.State.IsComplete);
            var hits = new List<DamageDealtEvent>();
            sandbox.Game.Services.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            using (sandbox.UncheckedDriver.Open()) await sandbox.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(after, sandbox.Game.Players.Select(player => player.LifeTotal));
            Assert.Equal(declared, Assert.Single(hits).ExplicitSource?.Object);
            Assert.Equal(before, game.Players.Select(player => player.LifeTotal));
        }

        await game.ResolveAsync();
        Assert.Equal(after, game.Players.Select(player => player.LifeTotal));
    }

    private static SandboxGame Fork(Majik.Core.Game.Game from) => SandboxGame.From(from.Players, new GameRandom(7),
        _ => new ScriptedAgent { PlainAnswers = true }, from.Services.Stack, from.Services.TurnState,
        EmbeddedCardRepository.Shared);

    private static void StaticGoad(TestGame game, Player goader)
    {
        var definition = CardDefinition.Enchantment("Static goad", "")
            .WithAbility(RuleEffects.StaticGoad(Selector.Permanents(ObjectFilter.Is(CardType.Creature)))).Build();
        game.Place(goader, (Permanent)DefinitionBuild.Build(definition, goader));
    }

    private static Permanent Observer(TestGame game, Player controller)
    {
        var definition = CardDefinition.Creature("Observer", "{R}", 3, 3).WithAbility(PrintedFrame());
        var observer = game.Place(controller, (Permanent)DefinitionBuild.Build(definition.Build(), controller));
        observer.ClearSummoningSickness();
        return observer;
    }

    private static Permanent Creature(TestGame game, Player controller, string name)
    {
        var creature = game.Place(controller, new Creature(name, "", 2, 2));
        creature.ClearSummoningSickness();
        return creature;
    }

    private static void AssertDealt(List<DamageDealtEvent> hits, Player recipient, params Permanent[] sources)
    {
        Assert.Equal(sources.Length, hits.Count);
        foreach (var source in sources)
        {
            var hit = Assert.Single(hits, damage => ReferenceEquals(damage.SourceCard, source));
            Assert.Same(recipient, hit.TargetPlayer);
            Assert.Equal(source.Ref, hit.ExplicitSource?.Object);
            Assert.Equal(DamageType.Ability, hit.DamageType);
            Assert.Equal(1, hit.Amount);
        }
    }

    private static async Task Declare(TestGame game, Player controller, params (Permanent Attacker, Player Defender)[] attacks)
    {
        using var scope = game.Game.EnterScope();
        var script = game.Script(controller);
        var plan = new CombatPlan([.. attacks.Select(attack => new AttackerDeclaration(attack.Attacker, attack.Defender))]);
        script.QueueAttackers(plan);
        var request = new AttackRequest(controller, [.. attacks.Select(attack => attack.Attacker)], game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);
        var context = new DeclarationContext(controller, script, game.Context(controller),
            game.Services.Effects, game.Services.EventBus);
        var proposal = await AttackDeclaring.RunAsync(request, context, default);
        AttackDeclaring.Commit(proposal, game.Game.BeginCombat(controller), context);
    }

    private static async Task Announce(TestGame game, Player active)
    {
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(active,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context(active));
    }

    private static async Task Verify(TestGame game, Player you, Player foe, Permanent observer)
    {
        var third = game.Players.FirstOrDefault(player => !ReferenceEquals(player, you) && !ReferenceEquals(player, foe));
        var goaded = Creature(game, foe, "Goaded");
        var also = Creature(game, foe, "Also goaded");
        var plain = Creature(game, foe, "Not goaded");
        Assert.True(game.Game.Goad(you, goaded));
        Assert.True(game.Game.Goad(you, also));
        var hits = game.Record<DamageDealtEvent>();
        var defender = third ?? you;
        var life = foe.LifeTotal;
        await Declare(game, foe, (goaded, defender), (also, defender), (plain, you));
        await Announce(game, foe);
        Assert.Equal(life, foe.LifeTotal);
        await game.ResolveAsync();

        AssertDealt(hits, foe, goaded, also);
        Assert.Equal(life - 2, foe.LifeTotal);
    }

    private sealed class PartitionGame : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, TriggeredAbilityDef? frame)
        {
            var definition = CardDefinition.Creature("Fixture observer", "{R}", 3, 3);
            if (frame is not null) definition.WithAbility(frame);
            var observer = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition.Build(), game.Alice));
            return Verify(game, game.Alice, game.Bob, observer);
        }

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            Verify(game, table.You, table.Foe, table.Put(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Replace("a goaded creature", "a creature", StringComparison.Ordinal);
            yield return line.Replace("a goaded creature", "a goaded creature you control", StringComparison.Ordinal);
            yield return line.Replace("a goaded creature attacks", "one or more goaded creatures attack", StringComparison.Ordinal);
            yield return line.Replace("attacks", "blocks", StringComparison.Ordinal);
            yield return line.Replace("1 damage", "2 damage", StringComparison.Ordinal);
            yield return line.Replace("it deals", "you may have it deal", StringComparison.Ordinal);
            yield return line.Replace("its controller", "that player", StringComparison.Ordinal);
            yield return line.Replace("controller.", "controller, then draw a card.", StringComparison.Ordinal);
        }
    }
}

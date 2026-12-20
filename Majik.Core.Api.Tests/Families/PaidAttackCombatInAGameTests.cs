using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Hellkite Charger pays on each actual declaration, using the firing's controller and the attackers
/// still in combat when it resolves. Copies, forks and replay retain independent firings.</summary>
[PlaysFamily(PaidAttackCombatFamily.FamilyName)]
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class PaidAttackCombatInAGameTests
{
    private const string Charger = "Hellkite Charger";
    private static readonly TestSeat Seat = new(Deck: Enumerable.Repeat("Mountain", 12).ToArray());

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) => card.Name == Charger;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Charger, 1)]
    [Validates(Charger, 2)]
    public async Task TheCastDragonPaysWithLandsAndUntapsOnlyTheCurrentAttackers(int seats)
    {
        var seat = Seat with { Commanders = ["Lathliss, Dragon Queen"] };
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var you = game.Players[^1];
        var defender = game.Alice;
        var dragon = (Creature)game.Place(you, Charger, ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "4RR");
        Assert.True(await game.CastAsync(you, dragon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        Assert.Equal(5, dragon.GetEffectivePower());
        Assert.Equal(5, dragon.GetEffectiveToughness());
        Assert.Contains(CardSubtype.Dragon, dragon.GetEffectiveSubtypes());
        Assert.True(dragon.HasEffectiveKeyword("Flying"));
        Assert.True(CombatAbilities.HasHaste(dragon));
        Assert.True(BlockLegality.CanAttack(dragon, out _));

        var lands = Mountains(game, you, 7);
        var other = game.Place(you, new Creature("Other attacker", "", 1, 2));
        var stunned = game.Place(you, new Creature("Stunned attacker", "", 1, 2));
        var removed = game.Place(you, new Creature("Removed attacker", "", 1, 2));
        var idle = game.Place(you, new Creature("Idle creature", "", 1, 2));
        var groundBlocker = game.Place(defender, new Creature("Ground blocker", "", 6, 6));
        var offers = ObservePayments(game);
        var steps = game.Record<StepStartedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(dragon, defender), new(other, defender), new(stunned, defender), new(removed, defender)]));
        script.QueueAttackers(new CombatPlan([new(dragon, defender)]));
        script.QueueYesNo(true);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Empty(offers);
            Assert.Single(Firings(game));
            Assert.False(BlockLegality.CanBlock(groundBlocker, dragon, out var reason));
            Assert.Contains("flying", reason, StringComparison.OrdinalIgnoreCase);
            stunned.Counters.Add(CounterType.Stun);
            removed.RemoveFromCombat();
            idle.Tap();
            groundBlocker.Tap();
            return PriorityAction.Pass;
        });
        var sawSecond = false;
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType != StepStateType.BeginningOfCombat || game.Services.TurnState.CombatPhasesThisTurn != 2) return;
            sawSecond = true;
            Assert.False(dragon.IsTapped);
            Assert.False(other.IsTapped);
            Assert.True(stunned.IsTapped);
            Assert.Equal(0, stunned.Counters.Count(CounterType.Stun));
            Assert.True(removed.IsTapped);
            Assert.True(idle.IsTapped);
            Assert.True(groundBlocker.IsTapped);
        });

        await game.RunTurnAsync(you);

        Assert.True(sawSecond);
        Assert.Equal(2, attacks.Count(attack => ReferenceEquals(attack.Attacker, dragon)));
        Assert.All(lands, land => Assert.True(land.IsTapped));
        var offer = Assert.Single(offers);
        Assert.Same(you, offer.Payer);
        Assert.Same(dragon, offer.Source);
        Assert.Equal("{5}{R}{R}", offer.Mana.ToBraceString());
        AssertCombatSchedule(steps, 2);
    }

    [Theory]
    [InlineData("5RR", true)]
    [InlineData("5R", false)]
    [InlineData("6RU", false)]
    public async Task DecliningOrBeingUnableToPayLeavesTheAttackerTapped(string mana, bool offered)
    {
        using var game = new TestGame(Seat, Seat);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, Charger);
        var offers = ObservePayments(game);
        var script = game.Script(you);
        var steps = game.Record<StepStartedEvent>();
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        if (offered) script.QueueYesNo(false);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            Assert.Single(Firings(game));
            game.AddMana(you, mana);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(offered ? 1 : 0, offers.Count);
        Assert.True(dragon.IsTapped);
        AssertCombatSchedule(steps, 1);
    }

    [Fact]
    public async Task EachOfTwoPaidDeclarationsAddsItsOwnCombat()
    {
        using var game = new TestGame(Seat, Seat);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, Charger);
        var lands = Mountains(game, you, 14);
        var offers = ObservePayments(game);
        var steps = game.Record<StepStartedEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        var script = game.Script(you);
        for (var combat = 0; combat < 3; combat++)
            script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        script.QueueYesNo(true);
        script.QueueYesNo(true);

        await game.RunTurnAsync(you);

        Assert.Equal(2, offers.Count);
        Assert.All(offers, offer => Assert.Same(dragon, offer.Source));
        Assert.Equal(3, attacks.Count);
        Assert.True(dragon.IsTapped);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        AssertCombatSchedule(steps, 3);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task TwoCopiedPermanentFiringsMakeIndependentPayments(bool first, bool second)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var you = game.Carol;
        var dragon = (Creature)game.Place(you, Charger);
        var copy = (Creature)Assert.Single(TokenFactory.CreateCopies(dragon, you, zones: game.Services.Zones));
        var lands = Mountains(game, you, 14);
        var offers = ObservePayments(game);
        var steps = game.Record<StepStartedEvent>();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Alice), new(copy, game.Bob)]));
        script.QueueYesNo(first);
        script.QueueYesNo(second);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firings = Firings(game);
            Assert.Equal(2, firings.Length);
            Assert.Contains(firings, firing => ReferenceEquals(firing.Source, dragon) && firing.SourceObject == dragon.Ref);
            Assert.Contains(firings, firing => ReferenceEquals(firing.Source, copy) && firing.SourceObject == copy.Ref);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Equal(2, offers.Count);
        Assert.Contains(offers, offer => ReferenceEquals(offer.Source, dragon));
        Assert.Contains(offers, offer => ReferenceEquals(offer.Source, copy));
        Assert.All(offers, offer => Assert.Same(you, offer.Payer));
        var paid = (first ? 1 : 0) + (second ? 1 : 0);
        Assert.Equal(7 * paid, lands.Count(land => land.IsTapped));
        AssertCombatSchedule(steps, 1 + paid);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheFiringControllerCanPayAfterTheStolenDragonDeparts(bool returns)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var owner = game.Alice;
        var you = game.Carol;
        var dragon = (Creature)game.Place(owner, Charger);
        var ally = game.Place(you, new Creature("Other attacker", "", 1, 2));
        var lands = Mountains(game, you, 7);
        game.Services.Effects.Register(ControlEffects.Gain(dragon, you));
        var original = dragon.Ref;
        var offers = ObservePayments(game);
        var steps = game.Record<StepStartedEvent>();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob), new(ally, game.Bob)]));
        script.QueueYesNo(true);
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            var firing = Assert.Single(Firings(game));
            Assert.Equal(original, firing.SourceObject);
            Assert.Same(you, firing.Controller);
            game.Leave(dragon, ZoneType.Exile);
            if (returns)
            {
                game.Services.Zones.MoveCard(dragon, ZoneType.Exile, ZoneType.Battlefield, owner);
                Assert.NotEqual(original, dragon.Ref);
                Assert.Same(owner, dragon.Controller);
                dragon.Tap();
            }
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Same(you, Assert.Single(offers).Payer);
        Assert.All(lands, land => Assert.True(land.IsTapped));
        Assert.False(ally.IsTapped);
        if (returns) Assert.True(dragon.IsTapped);
        AssertCombatSchedule(steps, 2);
    }

    [Fact]
    public async Task ACreaturePutOntoTheBattlefieldAttackingDoesNotOfferPayment()
    {
        using var game = new TestGame(Seat, Seat);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, Charger, ZoneType.Hand);
        var ally = game.Place(you, new Creature("Declared attacker", "", 1, 2));
        var lands = Mountains(game, you, 7);
        var offers = ObservePayments(game);
        var steps = game.Record<StepStartedEvent>();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(ally, game.Bob)]));
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            game.Services.Zones.MoveCard(dragon, ZoneType.Hand, ZoneType.Battlefield, you);
            game.Game.Combat!.PutAttacking(dragon, AttackTarget.Player(game.Bob));
            Assert.True(dragon.IsAttacking());
            Assert.Empty(Firings(game));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.Empty(offers);
        Assert.All(lands, land => Assert.False(land.IsTapped));
        AssertCombatSchedule(steps, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOrStackedFiringCanPayAndUntapOnlyInItsNestedFork(bool stacked)
    {
        using var game = new TestGame(Seat, Seat, Seat);
        var you = game.Alice;
        var dragon = (Creature)game.Place(you, Charger);
        var lands = Mountains(game, you, 7);
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new(dragon, game.Bob)]));
        script.QueueYesNo(false);
        SandboxGame? fork = null;
        if (stacked)
        {
            script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
            {
                fork = CopyPosition(game.Game);
                return PriorityAction.Pass;
            });
        }
        else
            game.Services.EventBus.Subscribe<AttackersDeclaredEvent>(_ => fork ??= CopyPosition(game.Game));
        var steps = game.Record<StepStartedEvent>();

        await game.RunTurnAsync(you);
        AssertCombatSchedule(steps, 1);
        Assert.True(dragon.IsTapped);
        Assert.All(lands, land => Assert.False(land.IsTapped));

        Assert.NotNull(fork);
        var child = CopyPosition(fork.Game);
        Assert.True(child.State.IsComplete);
        var copiedDragon = (Permanent)child.State.CardMap[dragon.InstanceId];
        var firing = Assert.Single(stacked
            ? child.Game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            : child.Game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>());
        Assert.Equal(dragon.Ref, firing.SourceObject);
        Assert.Same(copiedDragon, firing.Source);
        Assert.Same(child.Game.Players[0], firing.Controller);
        Assert.True(copiedDragon.IsTapped);
        using (child.UncheckedDriver.Open())
        {
            await child.UncheckedDriver.PriorityRoundAsync();
            Assert.Equal(1, AdditionalCombatRegistryProvider.Current.Pending);
        }

        Assert.False(copiedDragon.IsTapped);
        Assert.All(lands, land => Assert.True(((Permanent)child.State.CardMap[land.InstanceId]).IsTapped));
        Assert.True(((Permanent)fork.State.CardMap[dragon.InstanceId]).IsTapped);
        Assert.Equal(stacked ? 1 : 0, fork.Game.Services.Stack.Count);
        Assert.Equal(stacked ? 0 : 1, fork.Game.Services.Triggers.PendingCount);
    }

    [Theory]
    [InlineData("Whenever this creature attacks", "Whenever you attack")]
    [InlineData("{5}{R}{R}", "{X}{R}{R}")]
    [InlineData("all attacking creatures", "all creatures you control")]
    [InlineData("additional combat phase", "additional main phase")]
    public void TheReaderRefusesUnprovedVariants(string expected, string replacement)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Charger)!;
        var printed = PrintedLines.Of(card)[^1].RecordText;
        var text = printed.Replace(expected, replacement, StringComparison.Ordinal);
        Assert.NotEqual(printed, text);
        var family = new PaidAttackCombatFamily();
        var variant = new CardEntity { Name = "Attack fixture", TypeLine = "Creature — Dragon", OracleText = text };
        Assert.Null(family.Read(card, text));
        Assert.Null(family.Read(variant, text));
    }

    [Fact]
    public void TheWriterRequiresTheOrdinaryOwnedFrame()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Charger)!;
        var printed = PrintedLines.Of(card)[^1].RecordText;
        var family = new PaidAttackCombatFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, printed));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!));
        var writer = (IAbilitySourceWriter)family;
        Assert.Equal(printed, writer.TryPrintAbility(frame));
        Assert.NotNull(writer.TryWriteAbility(frame, Charger));
        Assert.Null(writer.TryWriteAbility(frame with { Optional = true }, Charger));
        Assert.Null(writer.TryWriteAbility(new TriggeredAbilityDef(new TriggerDef.FirstAttacksSelf(), frame.Effect), Charger));
        var granted = new CardEntity
        {
            Name = "Granted fixture",
            TypeLine = "Creature — Dragon",
            OracleText = $"Enchanted creature has “Flying\n{printed}\nHaste.”",
        };
        Assert.Null(family.Read(granted, printed));
    }

    private static Permanent[] Mountains(TestGame game, Player player, int count) =>
        Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(player, "Mountain")).ToArray();

    private static TriggeredAbility[] Firings(TestGame game) =>
        game.Services.Stack.GetAll().OfType<TriggeredAbility>().ToArray();

    private static List<PaymentOffer> ObservePayments(TestGame game)
    {
        var offers = new List<PaymentOffer>();
        game.Services.Decisions.Decided += answer =>
        {
            if (answer.Decision is YesNo { Offer: { } offer }) offers.Add(offer);
        };
        return offers;
    }

    private static void AssertCombatSchedule(IEnumerable<StepStartedEvent> steps, int combats)
    {
        var phases = steps.Where(step => step.StepType is StepStateType.BeginningOfCombat or StepStateType.PostCombatMain);
        Assert.Equal(Enumerable.Repeat(StepStateType.BeginningOfCombat, combats).Append(StepStateType.PostCombatMain),
            phases.Select(step => step.StepType));
    }

    private static SandboxGame CopyPosition(Game.Game source) =>
        SandboxGame.From(source.Players, new GameRandom(1), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueYesNo(true);
            return agent;
        }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
}

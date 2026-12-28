using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
[PlaysFamily(ReturnCostCardActivationFamily.FamilyName)]
public sealed partial class ReturnCostCardInAGameTests
{
    internal const string Guardian = "The Guardian of Forever";
    private const string Family = "line." + ReturnCostCardActivationFamily.FamilyName;
    private const string Bears = "Grizzly Bears";
    private const string Visionary = "Elvish Visionary";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    public static bool Selects(CardEntity card) =>
        NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces
            .SelectMany(face => face.Abilities).OfType<ActivatedAbilityDef>()
            .Any(frame => frame.Effect is EffectDef.ReturnCostCard) == true;

    public static IPlaysLine LineGame { get; } = new CardLineGame(async (name, _) =>
    {
        foreach (var seats in new[] { 2, 4 }) await PlayWhole(name, seats);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Baseline)]
    [Validates(Guardian, 1)]
    [Validates(Guardian, 2)]
    public Task CastDefenderAndReturnThePaidCreature(int seats) => PlayWhole(Guardian, seats);

    private static async Task PlayWhole(string name, int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)await ScenarioKit.Cast(game, game.Alice, name, "CCC");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.True(source.HasType(CardType.Artifact));
        Assert.True(source.HasType(CardType.Creature));
        Assert.True(source.HasSupertype(CardSupertype.Legendary));
        Assert.Equal((0, 6), (source.GetEffectivePower(), source.GetEffectiveToughness()));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        source.ClearSummoningSickness();
        Assert.True(BlockLegality.DefenderStopsAttack(source));

        var creature = (Permanent)game.Place(game.Alice, Visionary);
        var twin = game.Place(game.Alice, Visionary, ZoneType.Graveyard);
        var draw = game.Alice.Zones.Library.CardsView[0];
        var before = creature.Ref;
        using (game.Game.EnterScope()) CountersService.Add(creature, CounterType.PlusOnePlusOne, 1);
        game.AddMana(game.Alice, "CCC");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(source)));
        game.AddMana(game.Alice, "C");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source)));
        Assert.Equal(0, game.Alice.ManaPool.Total);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        Assert.IsType<StackActivation>(game.Services.Stack.Top);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);

        await End(game);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.NotEqual(before, creature.Ref);
        Assert.Equal(0, creature.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(ZoneType.Graveyard, twin.Zone);
        Assert.Equal(ZoneType.Hand, draw.Zone);

        var offered = false;
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            offered = true;
            Assert.Contains(creature, eligible);
            Assert.DoesNotContain(source, eligible);
            return CombatPlan.None;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(offered);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NoSelfNoTokenAndNoCreatureControlledByAnOpponent(int seats)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var opponent = (Permanent)game.Place(game.Bob, Bears);
        var token = Assert.Single(TokenFactory.CreateCopies(opponent, game.Alice, 1, game.Services.Zones));
        game.AddMana(game.Alice, "CCCC");
        Assert.False(await game.ActivateAsync(game.Alice, Ability(source)));
        Assert.Equal(4, game.Alice.ManaPool.Total);
        Assert.Equal(ZoneType.Battlefield, token.Zone);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(ZoneType.Battlefield, opponent.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(3)]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    [ProvesFamily(Family, Scenario.ControlChange)]
    public async Task SourceCanLeaveAndBorrowedCreatureReturnsToItsOwner(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Bob, Guardian);
        var creature = (Permanent)game.Place(game.Bob, Bears);
        using (game.Game.EnterScope())
        {
            source.ChangeController(game.Alice);
            creature.ChangeController(game.Alice);
        }
        await Pay(game, source);
        Assert.Contains(creature, game.Bob.Zones.Graveyard.CardsView);
        await ScenarioKit.Cast(game, game.Bob, "Disenchant", "1W", source);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Same(game.Bob, creature.Controller);
    }

    [Theory]
    [InlineData(2, ZoneType.Exile)]
    [InlineData(2, ZoneType.Hand)]
    [InlineData(2, ZoneType.Library)]
    [InlineData(4, ZoneType.Exile)]
    [InlineData(4, ZoneType.Hand)]
    [InlineData(4, ZoneType.Library)]
    [ProvesFamily(Family, Scenario.Replacement)]
    [SecondEffectCase]
    public async Task OnlyAPublicCostMoveCanBeFollowed(int seats, ZoneType destination)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == creature && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = destination }));
        await Pay(game, source);
        Assert.Equal(destination, creature.Zone);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(destination == ZoneType.Exile ? ZoneType.Battlefield : destination, creature.Zone);
    }

    [Theory]
    [InlineData(2, 0, ZoneType.Exile)]
    [InlineData(2, 1, ZoneType.Hand)]
    [InlineData(4, 0, ZoneType.Exile)]
    [InlineData(4, 1, ZoneType.Hand)]
    public async Task ThePayerOrdersCompetingReplacementsBeforeTheAbilityIsAnnounced(int seats, int order, ZoneType expected)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        foreach (var zone in new[] { ZoneType.Exile, ZoneType.Hand })
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => move.Card == creature && move.ToZone == ZoneType.Graveyard,
                (move, _) =>
                {
                    Assert.True(game.Services.Stack.IsEmpty);
                    Assert.Equal(ZoneType.Battlefield, creature.Zone);
                    return move with { ToZone = zone };
                }));
        game.Script(game.Alice).QueueReplacementOrder(order);

        await Pay(game, source);
        Assert.Equal(expected, creature.Zone);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(expected == ZoneType.Exile ? ZoneType.Battlefield : expected, creature.Zone);
    }

    // CR 903.9b: the commander's owner decides, not the player who pays.
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public async Task ARedirectedCommandersOwnerIsAskedDuringThePayment(bool borrowed, bool command)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = Table(4, GameFormat.Commander, seat);
        var source = game.Place(game.Alice, Guardian);
        var owner = borrowed ? game.Bob : game.Alice;
        var commander = (Permanent)game.CommandersOf(owner)[0];
        game.Place(owner, commander);
        if (borrowed)
            using (game.Game.EnterScope()) commander.ChangeController(game.Alice);
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == commander && move.ToZone == ZoneType.Graveyard,
            (move, _) => move with { ToZone = ZoneType.Hand }));
        game.Script(owner).QueueYesNo(command);

        await Pay(game, source);
        Assert.Equal(command ? ZoneType.Command : ZoneType.Hand, commander.Zone);
        await game.ResolveAsync();
        await End(game);
        // CR 400.7j: the command zone is public, a hand is not.
        Assert.Equal(command ? ZoneType.Battlefield : ZoneType.Hand, commander.Zone);
        if (command) Assert.Same(owner, commander.Controller);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    public async Task LaterMoveBreaksTheReference(int seats, bool diesAgain)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        await Pay(game, source);
        await game.ResolveAsync();
        if (diesAgain)
        {
            game.MoveOntoBattlefield(game.Alice, creature);
            game.Leave(creature, ZoneType.Graveyard);
        }
        else await ScenarioKit.Cast(game, game.Bob, "Cremate", "B", creature);
        await game.ResolveAsync();

        await End(game);
        Assert.Equal(diesAgain ? ZoneType.Graveyard : ZoneType.Exile, creature.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task CommanderChoiceCanRemoveTheSacrificedObject(int seats, bool command)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains"], Commanders: ["Isamaru, Hound of Konda"]);
        using var game = Table(seats, GameFormat.Commander, seat);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.CommandersOf(game.Alice)[0];
        game.Place(game.Alice, creature);
        game.Script(game.Alice).QueueYesNo(command);
        await Pay(game, source);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(command ? ZoneType.Command : ZoneType.Battlefield, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CounteringTheActivationKeepsThePaymentAndCreatesNoTrigger(int seats)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        await Pay(game, source);
        await ScenarioKit.Cast(game, game.Bob, "Stifle", "U", game.Services.Stack.Top!);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PaidDuringTheEndStepWaitsForTheFollowingTurn(int seats)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        await game.BeginStepAsync(StepStateType.End);
        await Pay(game, source);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        await game.RunTurnAsync(game.Bob);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task CopiesShareTheOriginalPaymentAndTwoPaymentsKeepSeparateObjects(int seats, bool copy)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var first = game.Place(game.Alice, Bears);
        await Pay(game, source);
        var second = game.Place(game.Alice, "Hill Giant");
        if (copy)
        {
            using var scope = game.Game.EnterScope();
            OntoTheStack.CopyActivation(game.Services.Stack,
                Assert.IsType<StackActivation>(game.Services.Stack.Top), game.Bob, game.Services.EventBus);
        }
        else await Pay(game, source);
        await game.ResolveAsync();
        var entries = game.Record<CardMovedEvent>();
        if (!copy) game.Script(game.Alice).QueueTriggerOrder(abilities => abilities.Reverse().ToArray());
        var triggers = game.Record<TriggeredAbilityTriggeredEvent>();
        await End(game);
        Assert.Equal(2, triggers.Count(t => t.Ability is DelayedTriggeredAbility));
        Assert.Equal(copy ? 1 : 2, entries.Count(e => e.ToZone == ZoneType.Battlefield));
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Same(game.Alice, first.Controller);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task AReturnedCardHasItsFrontFaceUp(int seats, bool faceDown)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, Guardian);
        var card = (Permanent)game.Place(game.Alice, "Delver of Secrets // Insectile Aberration",
            faceDown ? ZoneType.Library : ZoneType.Battlefield);
        using (game.Game.EnterScope())
        {
            if (faceDown)
            {
                game.Alice.Zones.Library.RemoveCard(card);
                ManifestEffect.ManifestCard(game.Alice, card, game.Services.Zones);
            }
            else card.MdfcState!.Transform();
        }
        await Pay(game, source);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(ZoneType.Battlefield, card.Zone);
        Assert.False(card.MdfcState!.IsBackFace);
        Assert.Contains(card, game.Alice.Zones.Battlefield.CardsView);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PlayerDepartureBeforeEndStep(bool controllerLeaves)
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, Guardian);
        var creature = (Permanent)game.Place(game.Bob, Bears);
        using (game.Game.EnterScope()) creature.ChangeController(game.Alice);
        await Pay(game, source);
        await game.ResolveAsync();
        var concession = game.Game.ConcedeWhenNextChecked(controllerLeaves ? game.Alice : game.Bob);
        game.CheckStateBasedActions();
        await concession.WaitAsync(HangGuard.Bound);
        await End(game);
        Assert.Empty(game.Bob.Zones.Battlefield.CardsView);
        if (controllerLeaves) Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForkOwnsItsCopyOfBothThePaidActivationAndTheWaitingReturn(bool activationResolved)
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, Guardian);
        var creature = game.Place(game.Alice, Bears);
        await Pay(game, source);
        if (activationResolved) await game.ResolveAsync();
        var fork = SandboxGame.From(game.Players, new GameRandom(2), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.Empty(fork.State.StackCopyIssues);
        var forked = fork.State.PlayerFor(game.Alice);
        using (fork.Driver.Open())
            await fork.ResumeAsync(PhaseStateType.PostCombatMain, forked, turnNumber: 1, maxTurns: 1);

        Assert.Contains(forked.Zones.Battlefield.CardsView, card => card.Name == Bears);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        await game.ResolveAsync();
        await End(game);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
    }

    [Fact]
    public async Task AnImmediateReturnUsesTheNamedController()
    {
        using var game = Table(2);
        var price = new CostDef.Sacrifice(Majik.Core.Targeting.ObjectFilter.Is(CardType.Creature)
            & Majik.Core.Targeting.ObjectFilter.Other, 1, "another creature");
        var frame = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{4}"), price), default,
            new EffectDef.ReturnCostCard(ReturnTime.Now, ReturnedUnder.You), TimingDef.AnyTime);
        var definition = CardDefinition.Creature("Return fixture", "{3}", 0, 6).WithAbility(frame).Build();
        var source = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice));
        var creature = ScenarioKit.Steal(game, game.Bob, game.Alice, Bears);

        await Pay(game, source);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Same(game.Alice, creature.Controller);
    }

    private static ActivatedAbility Ability(ICard source) => Assert.Single(source.Abilities.OfType<ActivatedAbility>());

    private static async Task Pay(TestGame game, ICard source)
    {
        game.AddMana(game.Alice, "CCCC");
        Assert.True(await game.ActivateAsync(game.Alice, Ability(source)));
    }

    private static async Task End(TestGame game)
    {
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
    }

    private static TestGame Table(int seats, GameFormat format = GameFormat.Modern, TestSeat? seat = null)
    {
        seat ??= new(Deck: ["Forest", "Forest"]);
        return new(alice: seat, bob: seat, carol: seats > 2 ? seat : null, dave: seats > 3 ? seat : null, format: format);
    }
}

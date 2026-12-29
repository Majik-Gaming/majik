using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class EachCombatDoubleInAGameTests
{
    internal const string Growth = "Unnatural Growth";
    private const string Zopandrel = "Zopandrel, Hunger Dominus";
    private const string Family = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = TriggeredLineFamily.EachCombatDouble;
    private const string Printed = "At the beginning of each combat, double the power and toughness of each creature you control until end of turn.";

    internal static Task Baseline(TestGame game, TriggeredAbilityDef? frame)
    {
        var definition = CardDefinition.Creature("Double fixture", "", 2, 5);
        if (frame is not null) definition.WithAbility(frame);
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition.Build(), game.Alice));
        return Verify(game, source, game.Alice, game.Bob);
    }

    internal static async Task Verify(TestGame game, Permanent source, Player controller, Player active)
    {
        var teammate = Body(game, controller, "Team", 3, 2);
        var opponents = game.Players.Where(p => p != controller)
            .Select(p => Body(game, p, "Opponent", 1, 4)).ToArray();
        var land = (Permanent)game.Place(controller, "Forest");
        var creatureSource = source.IsEffectivelyCreature();
        var printed = Stats(source);
        await ObserveCombat(game, controller, active, source, () => Stats(teammate).Should().Be((3, 2)), () =>
        {
            Stats(teammate).Should().Be((6, 4));
            foreach (var other in opponents) Stats(other).Should().Be((1, 4));
            land.IsEffectivelyCreature().Should().BeFalse();
            if (creatureSource) Stats(source).Should().Be((printed.Power * 2, printed.Toughness * 2));
        });
        Stats(teammate).Should().Be((3, 2));
        if (creatureSource) Stats(source).Should().Be(printed);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task GrowthCastsAndDoublesCombatDamageInStrictPlayersGames(int seats)
    {
        var repo = EmbeddedCardRepository.Shared;
        CardPlayability.RefusedIn([Growth, Zopandrel], repo, seats).Select(card => card.Name).Should().Equal(Zopandrel);
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var growth = (Permanent)game.Place(caster, Growth, ZoneType.Hand);
        var attacker = Body(game, caster, "Attacker", 3, 2);
        game.AddMana(caster, "1GGGG");
        (await game.CastAsync(caster, growth)).Should().BeTrue();
        await game.ResolveAsync();
        growth.Zone.Should().Be(ZoneType.Battlefield);
        CurrentCharacteristics.HasType(growth, CardType.Enchantment).Should().BeTrue();
        game.Script(caster).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        await ObserveCombat(game, caster, caster, growth, () => Stats(attacker).Should().Be((3, 2)),
            () => Stats(attacker).Should().Be((6, 4)));
        game.Alice.LifeTotal.Should().Be(14);
        Stats(attacker).Should().Be((3, 2));
    }

    [Fact]
    [Validates(Zopandrel, 2)]
    public async Task ZopandrelsSharedLineIncludesItselfInAnOpponentsCombat()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Zopandrel);
        await Verify(game, source, game.Alice, game.Bob);
    }

    [Theory]
    [InlineData(Growth)]
    [InlineData(Zopandrel)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public async Task ResolutionUsesTheFiringsControllerAndPicksCurrentCreatures(string name)
    {
        using var game = Table.New(Variant.ControlChange, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var leaving = Body(game, table.You, "Leaving team", 2, 5);
        var joining = Body(game, table.Foe, "Joining team", 2, 5);
        await ObserveCombat(game, table.You, table.Foe, source, () =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, table.Owner));
            game.Services.Effects.Register(ControlEffects.Gain(leaving, table.Foe));
            game.Services.Effects.Register(ControlEffects.Gain(joining, table.You));
        }, () =>
        {
            Stats(joining).Should().Be((4, 10));
            Stats(leaving).Should().Be((2, 5));
            if (source.IsEffectivelyCreature()) Stats(source).Should().Be((4, 6));
        });
    }

    [Theory]
    [InlineData(Growth)]
    [InlineData(Zopandrel)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task TheThirdSeatsSourceFiresInEveryPlayersCombat(string name)
    {
        using var game = Table.New(Variant.ThreeSeats, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        var body = Body(game, table.You, "Third seat", 2, 3);
        var turn = 2;
        foreach (var active in game.Players)
        {
            await ObserveCombat(game, table.You, active, source, () => Stats(body).Should().Be((2, 3)),
                () => Stats(body).Should().Be((4, 6)), turn++);
            Stats(body).Should().Be((2, 3));
        }
    }

    [Theory]
    [InlineData(Growth)]
    [InlineData(Zopandrel)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public async Task ATokenCopyHasTheSameCombatTrigger(string name)
    {
        using var game = Table.New(Variant.Copy, ScenarioKit.Library);
        var table = Table.Of(game);
        var source = table.Put(name);
        source.IsToken.Should().BeTrue();
        await Verify(game, source, table.You, table.Foe);
    }

    [Theory]
    [InlineData(Growth)]
    [InlineData(Zopandrel)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task SourceDepartureDoesNotUndoTheFiringAndRecipientsKeepTheirIncarnations(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(name);
        var recipient = Body(game, game.Alice, "Recipient", 3, 5);
        var late = game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var oldRef = recipient.Ref;
        await ObserveCombat(game, game.Alice, game.Bob, source, () => game.Leave(source, ZoneType.Exile), () =>
        {
            Stats(recipient).Should().Be((6, 10));
            game.Services.Effects.Register(ControlEffects.Gain(recipient, game.Bob));
            Stats(recipient).Should().Be((6, 10));
            game.Services.Zones.MoveCard(late, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            Stats((Permanent)late).Should().Be((2, 2));

            game.Leave(recipient, ZoneType.Exile);
            game.Services.Zones.MoveCard(recipient, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            recipient.Ref.Should().NotBe(oldRef);
            Stats(recipient).Should().Be((3, 5));
        });
    }

    [Theory]
    [InlineData(Growth)]
    [InlineData(Zopandrel)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task ACounterReplacementDoesNotMultiplyTheStatModifier(string name)
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(name);
        var body = Body(game, game.Alice, "With a counter", 3, 2);
        using (game.Game.EnterScope()) body.Counters.Add(CounterType.PlusOnePlusOne);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await ObserveCombat(game, game.Alice, game.Bob, source, () => Stats(body).Should().Be((4, 3)), () =>
        {
            body.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
            Stats(body).Should().Be((8, 6));
        });
    }

    [Fact]
    public async Task EachRecipientUsesItsSignedEffectiveValuesOnceWhenTheAbilityResolves()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Growth);
        var reduced = Body(game, game.Alice, "Reduced", 2, 3);
        var raised = Body(game, game.Alice, "Raised", 4, 2);
        var other = Body(game, game.Bob, "Other", 1, 5);
        var animated = (Permanent)game.Place(game.Alice, "Forest");
        await ObserveCombat(game, game.Alice, game.Bob, source, () =>
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(reduced, -4, 0));
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(raised, 1, 2));
            TypeEffects.RegisterLandAnimation(game.Services.Effects, animated, null, 3, 4, grantsHaste: false, expiresAtEndOfTurn: true);
            Stats(reduced).Should().Be((-2, 3));
            Stats(raised).Should().Be((5, 4));
        }, () =>
        {
            Stats(reduced).Should().Be((-4, 6));
            Stats(raised).Should().Be((10, 8));
            Stats(animated).Should().Be((6, 8));
            Stats(other).Should().Be((1, 5));
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(raised, 1, 1));
            Stats(raised).Should().Be((11, 9));
        });
        Stats(reduced).Should().Be((2, 3));
        Stats(raised).Should().Be((4, 2));
        animated.IsEffectivelyCreature().Should().BeFalse();
    }

    [Fact]
    public async Task NegativeToughnessBetweenInstructionsIsDoubledBeforeStateBasedActions()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var group = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
        var effect = new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.ModifyPt(group, new QuantityDef.Fixed(0), new QuantityDef.Fixed(-4), DurationDef.UntilEndOfTurn),
            new EffectDef.DoublePowerAndToughness(group)));
        var definition = CardDefinition.Enchantment("Two instructions", "").WithAbility(
            new TriggeredAbilityDef(new TriggerDef.EachCombat(), effect)).Build();
        game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var body = Body(game, game.Alice, "Lethal toughness", 2, 3);
        var before = body.Ref;
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        body.Zone.Should().Be(ZoneType.Graveyard);
        var last = game.Game.LastKnown(before)!.Status;
        (last.Power, last.Toughness).Should().Be((4, -2));
    }

    [Fact]
    public async Task TwoCombatsInOneTurnUseTwoResolutionSnapshots()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        game.Place(game.Alice, Growth);
        var body = Body(game, game.Alice, "Two combats", 2, 3);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Stats(body).Should().Be((4, 6));
        await game.BeginStepAsync(StepStateType.EndOfCombat);
        Stats(body).Should().Be((4, 6));
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        Stats(body).Should().Be((8, 12));
    }

    [Fact]
    public async Task AStackedFiringRebindsAndUsesTheForksOwnCurrentBoard()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var source = Table.Of(game).Put(Growth);
        var body = Body(game, game.Alice, "Fork body", 2, 4);
        SandboxGame? fork = null;
        await ObserveCombat(game, game.Alice, game.Bob, source, () => fork = Fork(game.Game),
            () => Stats(body).Should().Be((4, 8)));
        fork.Should().NotBeNull();
        var child = Fork(fork!.Game);
        child.State.IsComplete.Should().BeTrue();
        var local = child.Game.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Ref == body.Ref);
        using (child.UncheckedDriver.Open())
        {
            child.Game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(local, 1, 2));
            await child.UncheckedDriver.PriorityRoundAsync();
        }
        Stats(local).Should().Be((6, 12));
        Stats(body).Should().Be((2, 4));
        fork.Game.Services.Stack.GetAll().Should().ContainSingle();
    }

    [Fact]
    public async Task SaveAtBeginningOfCombatReplaysTheSameFiringAndCombatDamage()
    {
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(795));
        var prompt = await Next(prompts);
        while (game.CurrentPhase != StepStateType.BeginningOfCombat || game.LiveStack.Top is not TriggeredAbility)
        {
            await game.SubmitAsync(SnapshotReplayTests.NextCommand(game, prompt) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
        }

        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredPrompt = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredPrompt = newer;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        (restored.Id, restored.SourceObject, restored.Controller.Id).Should().Be((firing.Id, firing.SourceObject, firing.Controller.Id));

        await Finish(game, prompts, prompt);
        await Finish(replay, replayPrompts, restoredPrompt);
        game.Bob.LifeTotal.Should().Be(16);
        replay.Bob.LifeTotal.Should().Be(16);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(795));
            return LiveTable.Create(new Seat(Battlefield: [Growth, "Grizzly Bears"]), new Seat()).Facade;
        }

        static Task<PromptDto> Next(Channel<PromptDto> channel) => channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task Finish(GameFacade facade, Channel<PromptDto> offers, PromptDto next)
        {
            var attacker = facade.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == "Grizzly Bears");
            while (facade.CurrentPhase != StepStateType.PostCombatMain)
            {
                var command = next.AttackOptions is null ? SnapshotReplayTests.NextCommand(facade, next)
                    : new DeclareAttackersCommand([new(attacker.InstanceId, facade.Bob.Id)]);
                await facade.SubmitAsync(command with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
                next = await Next(offers);
            }
            Stats(attacker).Should().Be((4, 4));
        }
    }

    [Fact]
    public void TheWholeLineMatchesExactlyTwoPoolCards()
    {
        var family = new TriggeredLineFamily();
        var matches = FamilyCards.PoolLines().SelectMany(card => card.Lines
            .Where(line => line.RecordText == Printed && family.Read(card.Card, line.RecordText) is not null)
            .Select(_ => card.Card.Name));
        matches.Should().BeEquivalentTo([Growth, Zopandrel]);
        FamilyRegistry.Reader<TriggeredLineFamily>().All()
            .Where(claim => claim.Reading.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal))
            .Select(claim => claim.Card).Should().Equal(Growth);
        DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(Zopandrel)!).Card.Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n", "")]
    [InlineData("Equipped creature has “Flying\n", "\nTrample.”")]
    public void ScopedParagraphsDoNotInstallTheAbility(string prefix, string suffix)
    {
        var row = new CardEntity { Name = "Scoped fixture", TypeLine = "Artifact", OracleText = prefix + Printed + suffix };
        new TriggeredLineFamily().Read(row, Printed).Should().BeNull();
        using var game = new TestGame();
        var source = game.Place(game.Alice, new Land("Scoped trigger fixture", [CardSupertype.Basic], [CardSubtype.Forest]));
        OracleTriggeredAbilityBinder.Bind(source, row, game.Alice).Should().BeEmpty();
    }

    private static async Task ObserveCombat(TestGame game, Player controller, Player active, Permanent source,
        Action before, Action after, int turn = 2)
    {
        var atCombat = false;
        var afterFiring = false;
        game.Script(active).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            atCombat = true;
            var trigger = game.Services.Stack.GetAll().Should().ContainSingle().Which.Should().BeOfType<TriggeredAbility>().Which;
            trigger.Source.Should().BeSameAs(source);
            trigger.Controller.Should().BeSameAs(controller);
            trigger.Program.Should().BeOfType<TriggerProgram.FrameProgram>().Which.Frame.When.Should().BeOfType<TriggerDef.EachCombat>();
            before();
            return PriorityAction.Pass;
        });
        game.Script(active).QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            afterFiring = true;
            game.Services.Stack.IsEmpty.Should().BeTrue();
            after();
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(active, turn);
        atCombat.Should().BeTrue();
        afterFiring.Should().BeTrue();
    }

    private static (int Power, int Toughness) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());

    private static Permanent Body(TestGame game, Player owner, string name, int power, int toughness)
    {
        var definition = CardDefinition.Creature(name, "", power, toughness).Build();
        var body = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition, owner));
        body.ClearSummoningSickness();
        return body;
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(795), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}

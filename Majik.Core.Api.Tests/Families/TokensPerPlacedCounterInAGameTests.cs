using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TokensPerPlacedCounterInAGameTests
{
    internal const string Heart = "Aligned Heart";
    internal const string Legion = "Assemble the Legion";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondCastCountsEarlierSpellsAndProwessStartsWithTheNextCast(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        await Cast(game, game.Alice);
        using (game.Game.EnterScope())
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
        await game.ResolveAsync();
        var heart = Install(game, Heart);

        await Cast(game, game.Alice);
        await game.ResolveAsync();
        var first = Assert.Single(Tokens(game.Alice));
        Assert.Equal(1, heart.Counters.Count(CounterType.Rally));
        Assert.Equal(1, first.GetEffectivePower());
        Assert.True(CombatAbilities.HasKeyword(first, "Prowess"));

        await Cast(game, game.Alice);
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));
        Assert.Equal(2, first.GetEffectivePower());

        var (spell, _) = CastSpells.Of("Whenever you cast a spell");
        QueueCast(game.Bob);
        QueueCast(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            using var scope = game.Game.EnterScope();
            SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Alice);
            return PriorityAction.Pass;
        });
        QueueCast(game.Alice);

        await game.RunTurnAsync(game.Bob, turn: 2);

        Assert.Equal(2, heart.Counters.Count(CounterType.Rally));
        Assert.Equal(3, Tokens(game.Alice).Length);
        Assert.All(Tokens(game.Alice).Where(monk => monk != first), monk => Assert.Equal(1, monk.GetEffectivePower()));

        void QueueCast(Player player)
        {
            var card = CastSpells.Hold(game, player, spell!);
            game.Script(player).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                game.AddMana(player, card.ManaCost!);
                return new PriorityAction.CastSpell(card, []);
            });
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachOfYourUpkeepsMakesOneBatchOfHastyRedAndWhiteSoldiers(int seats)
    {
        using var game = NewGame(seats);
        var legion = Install(game, Legion);
        var batches = game.Record<CardsMovedTogetherEvent>();

        await Upkeep(game, game.Bob, turn: 1);
        Assert.Empty(Tokens(game.Alice));
        await Upkeep(game, game.Alice, turn: 2);
        Assert.Single(Tokens(game.Alice));
        await Upkeep(game, game.Alice, turn: 3);

        Assert.Equal(2, legion.Counters.Count(CounterType.Muster));
        Assert.Equal(new[] { 2 }, BatchSizes(batches, "Soldier Token"));
        Assert.All(Tokens(game.Alice), soldier =>
        {
            Assert.Equal("Soldier Token", soldier.Name);
            Assert.Equal(new[] { ManaColor.White, ManaColor.Red }, soldier.GetEffectiveColors().Order());
            Assert.Equal((1, 1), (soldier.GetEffectivePower(), soldier.GetEffectiveToughness()));
            Assert.True(CombatAbilities.HasKeyword(soldier, "Haste"));
        });
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Heart, 2, "Doubling Season", 3, 6)]
    [InlineData(Heart, 4, "Doubling Season", 3, 6)]
    [InlineData(Legion, 2, "Doubling Season", 3, 6)]
    [InlineData(Legion, 4, "Doubling Season", 3, 6)]
    [InlineData(Heart, 2, "Parallel Lives", 2, 4)]
    [InlineData(Legion, 4, "Parallel Lives", 2, 4)]
    [InlineData(Heart, 2, "Vorinclex, Monstrous Raider", 1, 1)]
    [InlineData(Legion, 4, "Vorinclex, Monstrous Raider", 1, 1)]
    [InlineData(Heart, 2, "Solemnity", 1, 1)]
    [InlineData(Legion, 4, "Solemnity", 1, 1)]
    [SecondEffectCase]
    public async Task ReplacementChangesTheCountBeforeOneTokenBatch(string name, int seats, string replacement,
        int counters, int tokens)
    {
        using var game = NewGame(seats);
        var source = Install(game, name);
        var counter = CounterOf(name);
        source.Counters.Add(counter);
        source.Counters.Add(CounterType.Page, 5);
        var controller = replacement == "Vorinclex, Monstrous Raider" ? game.Bob : game.Alice;
        await ScenarioKit.PutReplacement(game, controller, replacement);
        var batches = game.Record<CardsMovedTogetherEvent>();

        if (name == Heart)
        {
            game.SetTurn(game.Alice);
            await SecondCast(game);
            await game.ResolveAsync();
        }
        else
        {
            await Upkeep(game, game.Alice, turn: 2);
        }

        Assert.Equal(counters, source.Counters.Count(counter));
        Assert.Equal(5, source.Counters.Count(CounterType.Page));
        Assert.Equal(tokens, Tokens(game.Alice).Length);
        Assert.Equal(tokens < 2 ? Array.Empty<int>() : [tokens], BatchSizes(batches, name == Heart ? "Monk Token" : "Soldier Token"));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [SecondEffectCase]
    public async Task ADepartedHeartCountsTheOldObjectEvenIfTheCardReturns(int seats, bool returns)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var source = Install(game, Heart);
        source.Counters.Add(CounterType.Rally, 2);
        await SecondCast(game);

        var old = source.Ref;
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        await ScenarioKit.Cast(game, game.Bob, returns ? "Flicker of Fate" : "Disenchant", "1W", source);
        await game.ResolveAsync();

        Assert.Equal(2, Tokens(game.Alice).Length);
        Assert.NotEqual(old, source.Ref);
        Assert.Equal(returns ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        Assert.Equal(0, source.Counters.Count(CounterType.Rally));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Heart, 2)]
    [InlineData(Heart, 4)]
    [InlineData(Legion, 2)]
    [InlineData(Legion, 4)]
    public async Task TheftInResponseKeepsTheBatchWithTheTriggerController(string name, int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var source = Install(game, name);

        await RespondToTrigger(game, name, () => game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob)));

        Assert.Same(game.Bob, source.Controller);
        Assert.Equal(1, source.Counters.Count(CounterOf(name)));
        Assert.Single(Tokens(game.Alice));
        Assert.Empty(Tokens(game.Bob));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdditionalFiringRecountsTheSourceAfterEachPlacement(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var heart = Install(game, Heart);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Place(game.Alice, "Veyran, Voice of Duality");
        var batches = game.Record<CardsMovedTogetherEvent>();

        await SecondCast(game);
        await game.ResolveAsync();

        Assert.Equal(4, heart.Counters.Count(CounterType.Rally));
        Assert.Equal(new[] { 4, 8 }, BatchSizes(batches, "Monk Token"));
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Heart, 2)]
    [InlineData(Heart, 4)]
    [InlineData(Legion, 2)]
    [InlineData(Legion, 4)]
    [SecondEffectCase]
    public async Task ACopyCountsItsOwnPlacementAndCreatesForItsController(string name, int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        // Exercise the exact printed operation through the stack's announced-mode copy path (CR 707.10).
        var frame = TriggeredLineFamily.PrintedFrame(name, 1).Value;
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Place a counter and create tokens.", default, frame.Effect),
            new ModeDef("Gain 1 life.", default, new EffectDef.GainLife(QuantityDef.Of(1)))));
        var fixture = CardDefinition.Enchantment("Fixture modal enchantment", "")
            .WithAbility(frame with { Effect = modes }).Build();
        var source = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice));
        source.Counters.Add(CounterOf(name));
        game.Script(game.Alice).QueueMode(0);
        // CR 122.1: Vorinclex halves the copy's placement and doubles the original's.
        await ScenarioKit.PutReplacement(game, game.Alice, "Vorinclex, Monstrous Raider");

        await RespondToTrigger(game, name, () =>
        {
            var stack = game.Services.Stack;
            var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is TriggeredAbility);
            OntoTheStack.CopyTriggeredMode(stack, entry, game.Bob, game.Services.EventBus);
        });

        Assert.Equal(3, source.Counters.Count(CounterOf(name)));
        Assert.Single(Tokens(game.Bob));
        Assert.Equal(3, Tokens(game.Alice).Length);
    }

    [Theory]
    [InlineData(0, true, 0)]
    [InlineData(0, false, 1)]
    [InlineData(99, false, 100)]
    public async Task ZeroCreatesNothingAndLargeCountsStillCreateOneBatch(int before, bool prevented, int expected)
    {
        using var game = NewGame(4);
        var legion = Install(game, Legion);
        if (before > 0) legion.Counters.Add(CounterType.Muster, before);
        if (prevented) await ScenarioKit.PutReplacement(game, game.Alice, "Solemnity");
        var batches = game.Record<CardsMovedTogetherEvent>();

        await Upkeep(game, game.Alice, turn: 2);

        Assert.Equal(expected, Tokens(game.Alice).Length);
        Assert.Equal(expected < 2 ? Array.Empty<int>() : [expected], BatchSizes(batches, "Soldier Token"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksReadTheirOwnCountersWhileTheSecondCastAwaitsResolution(bool stacked)
    {
        using var game = NewGame(4);
        game.SetTurn(game.Alice);
        var heart = Install(game, Heart);
        heart.Counters.Add(CounterType.Rally, 1);
        await SecondCast(game);
        if (stacked)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }

        var fork = SandboxGame.From(game.Players, new GameRandom(64), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards!);
        Assert.True(fork.State.IsComplete);
        var controller = fork.Game.Players[0];
        var copied = controller.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Heart);
        using (fork.UncheckedDriver.Open())
        {
            copied.Counters.Add(CounterType.Rally, 2);
            await fork.UncheckedDriver.PriorityRoundAsync();
        }
        Assert.Equal(4, copied.Counters.Count(CounterType.Rally));
        Assert.Equal(4, Tokens(controller).Length);
        Assert.Equal(1, heart.Counters.Count(CounterType.Rally));
        Assert.Empty(Tokens(game.Alice));

        await game.ResolveAsync();
        Assert.Equal(2, heart.Counters.Count(CounterType.Rally));
        Assert.Equal(2, Tokens(game.Alice).Length);
    }

    [Fact]
    public async Task ASeatCanConcedeDuringTheCounterReplacementChoice()
    {
        using var game = NewGame(4);
        game.SetTurn(game.Alice);
        var heart = Install(game, Heart);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == heart, (intent, _) => intent with { Amount = intent.Amount + 1 }));
        var choices = 0;
        game.Services.Replacements.OrderChooser = (player, options) =>
        {
            Assert.Same(game.Alice, player);
            Assert.Equal(2, options.Count);
            choices++;
            game.Game.Leave(game.Players[3], LeaveReason.Conceded);
            return 0;
        };

        await SecondCast(game);
        await game.ResolveAsync();

        Assert.Equal(1, choices);
        var counters = heart.Counters.Count(CounterType.Rally);
        Assert.True(counters is 3 or 4);
        Assert.Equal(2 * counters, Tokens(game.Alice).Length);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Heart)]
    [InlineData(Legion)]
    public void OnlyTheCompleteOrderedWordingHasOneOwnerAndRoundTrips(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Number == 1);
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, line);
        Assert.NotNull(reading);
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.IsType<EffectDef.Instructions>(frame.Effect);
        var rendered = LineText.Bare(line.RecordText);
        Assert.Equal(rendered, family.TryRender(reading));
        Assert.Equal(frame, Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(rendered, card, out _));
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(card, line) is not null);

        var tokenStart = rendered.IndexOf("create ", StringComparison.Ordinal);
        var separator = rendered.IndexOf(", ", StringComparison.Ordinal);
        var badCount = rendered.Replace("counter on it", "counter on another enchantment", StringComparison.Ordinal)
            .Replace("for each muster", "for each page", StringComparison.Ordinal);
        var noPlacement = rendered[..(separator + 2)] + rendered[tokenStart..];
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(badCount, card, out _));
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(noPlacement, card, out _));
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(
            rendered.Replace(". Then create", ". Then you may create", StringComparison.Ordinal), card, out _));
    }

    private static Permanent Install(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static CounterType CounterOf(string name) => name == Heart ? CounterType.Rally : CounterType.Muster;

    private static TestGame NewGame(int seats) => new(alice: new(Deck: ScenarioKit.Library),
        bob: new(Deck: ScenarioKit.Library), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    private static Task<Card> Cast(TestGame game, Player player) =>
        ScenarioKit.Cast(game, player, "Shock", "R", player == game.Alice ? game.Bob : game.Alice);

    private static async Task SecondCast(TestGame game)
    {
        await Cast(game, game.Alice);
        await game.ResolveAsync();
        await Cast(game, game.Alice);
        Assert.Contains(game.Services.Triggers.WaitingOrDelayed, firing => firing is TriggeredAbility);
    }

    private static async Task RespondToTrigger(TestGame game, string name, Action response)
    {
        if (name == Legion)
        {
            game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
            {
                response();
                return PriorityAction.Pass;
            });
            await Upkeep(game, game.Alice, turn: 2);
            return;
        }

        await SecondCast(game);
        using (game.Game.EnterScope())
        {
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(seat => seat, seat => (IPlayerAgent)game.Script(seat)), game.Context());
            response();
        }
        await game.ResolveAsync();
    }

    private static async Task Upkeep(TestGame game, Player active, int turn)
    {
        game.SetTurn(active, StepStateType.Untap, turn);
        await game.BeginStepAsync(StepStateType.Upkeep);
        await game.ResolveAsync();
    }

    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];

    private static IEnumerable<int> BatchSizes(IEnumerable<CardsMovedTogetherEvent> batches, string token) =>
        batches.Where(batch => batch.Moves.Moves.Any(move => move.Card.Name == token))
            .Select(batch => batch.Moves.Moves.Count);
}

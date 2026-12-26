using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(EntersTargetPowerCountersFamily.FamilyName, GreatestPowerEndStepDrawFamily.FamilyName)]
public sealed class TargetPowerAndGreatestTieInAGameTests
{
    internal const string Thicket = "Thickest in the Thicket";
    private const string Entry = "When this enchantment enters, put X +1/+1 counters on target creature, where X is that creature's power.";
    private const string End = "At the beginning of your end step, draw two cards if you control the creature with the greatest power or tied for the greatest power.";

    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static bool Selects(CardEntity card) => card.Name == Thicket;

    [Fact]
    public void TheOwnedLinesReadTheTypedTargetAndAResolutionCondition()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Thicket)!;
        var entries = new EntersTargetPowerCountersFamily();
        var ending = new GreatestPowerEndStepDrawFamily();
        var entry = Read(entries, Entry);
        var end = Read(ending, End);

        entry.Targets.Should().Equal(Majik.Core.Targeting.TargetSpec.CreaturePermanent);
        Assert.IsType<QuantityDef.TargetPower>(Assert.IsType<EffectDef.PutCountedCounters>(entry.Effect).Count).Slot.Should().Be(0);
        end.Targets.Should().BeEmpty();
        end.If.Should().BeNull();
        Assert.Equal(new ConditionDef.YouControlGreatest(CardType.Creature, GreatestMeasure.Power),
            Assert.IsType<EffectDef.ConditionalDraw>(end.Effect).Condition);

        TriggeredAbilityDef Read(WholeLineFamily family, string text)
        {
            var result = family.Read(row, text);
            result.Should().NotBeNull();
            family.TryRender(result!).Should().Be(text);
            family.Uncite(family.Cite(result!), row).Should().Be(result);
            return Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(result!)!.Value));
        }
    }

    [Theory]
    [InlineData("Put X +1/+1 counters on target creature, where X is that creature's power.")]
    [InlineData("When this enchantment enters, put X +1/+1 counters on target creature you control, where X is that creature's power.")]
    [InlineData("When this enchantment enters, put X +1/+1 counters on target creature, where X is that creature's toughness.")]
    [InlineData("At the beginning of your end step, if you control the creature with the greatest power or tied for the greatest power, draw two cards.")]
    [InlineData("Station\n7+ | " + Entry + "\n" + End)]
    [InlineData("Station\n7+ | Flying\n" + Entry + "\n" + End)]
    [InlineData("Target enchantment gains “" + Entry + "\n" + End + "”")]
    [InlineData("Choose one —\n• " + Entry + "\n• " + End)]
    public void AdjacentVariantsAndScopedTextAreRefused(string oracle)
    {
        var row = new CardEntity { Name = "Fixture", TypeLine = "Enchantment", Layout = "normal", OracleText = oracle };
        var entries = new EntersTargetPowerCountersFamily();
        var ending = new GreatestPowerEndStepDrawFamily();

        entries.Read(row, Entry).Should().BeNull();
        ending.Read(row, End).Should().BeNull();
        foreach (var line in PrintedLines.Of(row))
        {
            entries.Read(row, line.RecordText).Should().BeNull();
            ending.Read(row, line.RecordText).Should().BeNull();
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BothAbilitiesPlayInAStrictCommanderGame(int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Centaur Courser", "Forest"], Commanders: ["Ghalta, Primal Hunger"]);
        var extra = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extra, dave: extra, format: GameFormat.Commander, playersGame: true);
        var caster = game.Players[^1];
        game.SetTurn(caster);
        var yours = (Permanent)game.Place(caster, "Centaur Courser");
        game.Place(game.Alice, "Spined Wurm");
        var cards = caster.Zones.Library.GetCards().Take(2).ToArray();
        var added = game.Record<CounterAddedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        game.Script(caster).QueueTargets([yours]);
        var source = await ScenarioKit.Cast(game, caster, Thicket, "3GG");
        await game.ResolveAsync();

        source.Zone.Should().Be(ZoneType.Battlefield);
        yours.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(3);
        Assert.Single(added).Amount.Should().Be(3);
        await EndStep(game, game.Alice);
        drawn.Should().BeEmpty();
        await EndStep(game, caster);
        drawn.Select(draw => (draw.Player, draw.Card)).Should().Equal(cards.Select(card => (caster, card)));
    }

    [Fact]
    public async Task ARespondingSpellChangesTheTargetsPowerBeforeOneCounterPlacement()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = game.Enter(game.Alice, Thicket);
        var growth = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueueTargets([target]);
        var attempts = new List<(int Count, Player? By)>();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => intent.Target == target && intent.Type == CounterType.PlusOnePlusOne,
            (intent, _) =>
            {
                attempts.Add((intent.Amount, intent.PutBy));
                return intent with { Amount = intent.Amount + 1 };
            }));

        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source.Should().BeSameAs(source);
            return new PriorityAction.CastSpell(growth, []);
        });
        var added = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();

        attempts.Should().Equal((5, game.Alice));
        Assert.Single(added).Amount.Should().Be(6);
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheSelectedTargetMustStillBeTheSameLegalCreature(bool returnToField)
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var fallback = (Permanent)game.Place(game.Bob, "Centaur Courser");
        game.Enter(game.Alice, Thicket);
        game.Script(game.Alice).QueueTargets([target]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Leave(target, ZoneType.Exile);
            if (returnToField) game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Battlefield);
            return PriorityAction.Pass;
        });
        var added = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();

        added.Should().BeEmpty();
        target.Zone.Should().Be(returnToField ? ZoneType.Battlefield : ZoneType.Exile);
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        fallback.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task NonpositiveEffectiveTargetPowerPutsNoCounters(int power)
    {
        using var game = new TestGame();
        var target = PutWithPower(game, game.Alice, power);
        game.Enter(game.Alice, Thicket);
        game.Script(game.Alice).QueueTargets([target]);
        var added = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();

        target.Zone.Should().Be(ZoneType.Battlefield);
        added.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, 0, false)]
    [InlineData(null, -2, false)]
    [InlineData(0, null, true)]
    [InlineData(-2, null, true)]
    [InlineData(0, 0, true)]
    [InlineData(-2, -2, true)]
    [InlineData(-2, -1, false)]
    [InlineData(2, 3, false)]
    public async Task TheEndStepComparesSignedPowersAndRequiresAControlledCreature(int? yours, int? theirs, bool draw)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat);
        var caster = game.Carol;
        var source = game.Place(caster, Thicket);
        if (yours is { } power) PutWithPower(game, caster, power);
        if (theirs is { } other) PutWithPower(game, game.Bob, other);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var drawn = game.Record<CardDrawnEvent>();

        await EndStep(game, caster);

        fired.Should().ContainSingle(e => e.Ability.Source == source);
        drawn.Select(e => e.Player).Should().Equal(Enumerable.Repeat(caster, draw ? 2 : 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheDrawChecksAFreshBoardAndKeepsTheTriggerController(bool startsAhead)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var caster = game.Carol;
        var opponent = game.Players[^1];
        var source = (Permanent)game.Place(game.Alice, Thicket);
        game.Services.Effects.Register(ControlEffects.Gain(source, caster));
        var yours = PutWithPower(game, caster, startsAhead ? 4 : 2);
        var rival = PutWithPower(game, opponent, 3);
        var drawn = game.Record<CardDrawnEvent>();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        await EndStep(game, game.Alice);
        fired.Should().BeEmpty();

        game.Script(caster).QueuePriorityAt(StepStateType.End, _ =>
        {
            var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            ability.Controller.Should().BeSameAs(caster);
            ability.Source.Should().BeSameAs(source);
            if (startsAhead)
            {
                game.Services.Effects.Register(ControlEffects.Gain(yours, opponent));
                game.Services.Effects.Register(ControlEffects.Gain(source, opponent));
            }
            else
            {
                game.Services.Effects.Register(ControlEffects.Gain(rival, caster));
                game.Leave(source, ZoneType.Graveyard);
            }
            return PriorityAction.Pass;
        });
        await EndStep(game, caster);

        drawn.Select(e => e.Player).Should().Equal(Enumerable.Repeat(caster, startsAhead ? 0 : 2));
    }

    [Fact]
    public async Task AStackedEntryInAForkMeasuresItsOwnTargetWithoutTouchingTheLiveCounters()
    {
        using var game = new TestGame();
        var target = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Enter(game.Alice, Thicket);
        game.Script(game.Alice).QueueTargets([target]);
        SandboxGame? staged = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            staged = Fork(game.Game);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        var fork = Assert.IsType<SandboxGame>(staged);
        fork.State.IsComplete.Should().BeTrue();
        var forkTarget = (Permanent)fork.State.CardMap[target.InstanceId];
        fork.Game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(forkTarget, 3, 0));
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        forkTarget.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(5);
        target.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(2);
    }

    [Fact]
    public async Task AWaitingEndStepTriggerDrawsOnlyInTheForkThatControlsALeader()
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        using var game = new TestGame(seat, seat);
        game.Place(game.Alice, Thicket);
        var opponent = PutWithPower(game, game.Bob, 3);
        SandboxGame? staged = null;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            staged = Fork(game.Game);
            return PriorityAction.Pass;
        });
        await EndStep(game, game.Alice);
        var fork = Assert.IsType<SandboxGame>(staged);
        var nested = Fork(fork.Game);
        foreach (var branch in new[] { nested, fork })
        {
            branch.State.IsComplete.Should().BeTrue();
            var caster = branch.Game.Players[0];
            var rival = (Permanent)branch.State.CardMap[opponent.InstanceId];
            branch.Game.Services.Effects.Register(ControlEffects.Gain(rival, caster));
            using (branch.UncheckedDriver.Open()) await branch.UncheckedDriver.PriorityRoundAsync();
            caster.Zones.Hand.Count.Should().Be(2);
            game.Alice.Zones.Hand.Count.Should().Be(0);
        }
    }

    private static Permanent PutWithPower(TestGame game, Player player, int power)
    {
        var bear = (Permanent)game.Place(player, "Grizzly Bears");
        if (power != 2) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(bear, power - 2, 0));
        return bear;
    }

    private static Task EndStep(TestGame game, Player player)
    {
        game.SetTurn(player, StepStateType.PostCombatMain);
        return game.BeginStepAsync(StepStateType.End);
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
}

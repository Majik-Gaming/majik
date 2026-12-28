using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class VariableBodyTokensInAGameTests
{
    internal const string Hellkite = "Manaform Hellkite";

    [Fact]
    public void ThePrintedLineHasOneOwnerAndRoundTrips()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Hellkite)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Number == 2);
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, line);
        Assert.NotNull(reading);
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.True((frame.Effect.EventAmountNeeds & TriggerOffer.CastManaSpent) != 0);
        var text = LineText.Bare(line.RecordText);
        Assert.Equal(text, family.TryRender(reading));
        Assert.Equal(frame, Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text, card, out _));
        Assert.Single(DefinitionGenerator.Readers, reader => reader.Read(card, line) is not null);
        var ownEnd = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text.Replace("the next end step", "your next end step"), card, out _);
        var sacrifice = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(text.Replace("Exile that token", "Sacrifice that token"), card, out _);
        Assert.Equal(TokenFateTiming.YourNextEndStep, Assert.IsType<EffectDef.CreateCreatureTokens>(ownEnd?.Effect).Fate?.Timing);
        Assert.Equal(TokenFateAction.Sacrifice, Assert.IsType<EffectDef.CreateCreatureTokens>(sacrifice?.Effect).Fate?.Action);
        foreach (var wrong in new[]
        {
            text.Replace("mana spent to cast that spell", "that spell's mana value"),
            text.Replace("Whenever you cast a noncreature spell", "At the beginning of your upkeep"),
        })
            Assert.Null(Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(wrong, card, out _));
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(4, 5)]
    public async Task ThePrintedTriggerCreatesOneBatchAndExilesItAtTheNextEndStep(int seats, int doublers)
    {
        using var game = CastWithTargetsInAGameTests.Table(seats);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Hellkite);
        Assert.True(CombatAbilities.HasKeyword(source, "Flying"));
        for (var i = 0; i < doublers; i++)
            await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var batches = game.Record<CardsMovedTogetherEvent>();
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();

        var tokens = Tokens(game.Alice);
        Assert.Equal(1 << doublers, tokens.Length);
        AssertBatch(ZoneType.Battlefield);
        Assert.All(tokens, token =>
        {
            Assert.Equal("Dragon Illusion Token", token.Name);
            Assert.Equal((3, 3), (token.GetEffectivePower(), token.GetEffectiveToughness()));
            Assert.Equal(ManaColor.Red, Assert.Single(token.GetEffectiveColors()));
            Assert.True(CombatAbilities.HasKeyword(token, "Flying"));
            Assert.True(CombatAbilities.HasKeyword(token, "Haste"));
        });

        var delayed = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.True(tokens.Select(token => token.Ref).ToHashSet().SetEquals(delayed.About.Named.Select(named => named.Ref)));
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(tokens.Length, moves.Count(move => move.ToZone == ZoneType.Exile && tokens.Any(token => token == move.Card)));
        AssertBatch(ZoneType.Exile);
        Assert.Empty(Tokens(game.Alice));

        void AssertBatch(ZoneType to)
        {
            var batch = Assert.Single(batches, batch => batch.Moves.Moves.Any(move =>
                move.ToZone == to && tokens.Any(token => token == move.Card)));
            Assert.Equal(tokens.Length, batch.Moves.Moves.Count);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SecondEffectCase]
    public async Task ZeroPaymentEntersAndDiesUnlessAnEntryCounterKeepsItAlive(bool withGlobe)
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        if (withGlobe) game.Place(game.Alice, "Dragonstorm Globe");
        var card = (Card)game.Place(game.Alice, "Divination", ZoneType.Exile);
        ExilePlayPermission.Grant(card, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var way = PlayPermissions.Casts(game.Alice, game.Players, game.Alice, 1).Single(offer => offer.Card == card).Cost;
        var moves = game.Record<CardMovedEvent>();
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [], AlternativeCost: way)));
        await game.ResolveAsync();

        var arrival = Assert.Single(moves, move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true });
        var token = Assert.IsAssignableFrom<Permanent>(arrival.Card);
        Assert.Equal((0, 0), token.PrintedPowerToughness);
        var died = moves.Any(move => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Graveyard
            && move.Card == token);
        Assert.Equal(!withGlobe, died);
        if (withGlobe)
        {
            Assert.Same(token, Assert.Single(Tokens(game.Alice)));
            Assert.Equal((1, 1), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        }
        else Assert.Empty(Tokens(game.Alice));

        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
        Assert.Equal(withGlobe, moves.Any(move => move.ToZone == ZoneType.Exile && move.Card == token));
    }

    [Fact]
    [SecondEffectCase]
    public async Task ACounteredDiscountedCastStillMakesItsPaidBody()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        game.Place(game.Alice, "Goblin Electromancer");
        await ScenarioKit.Cast(game, game.Alice, "Divination", "1U");
        var spell = (Majik.Core.Spells.Spell)game.Services.Stack.Top!;
        using (game.Game.EnterScope()) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", spell);
        await game.ResolveAsync();

        Assert.Equal((2, 2), Assert.Single(Tokens(game.Alice)).PrintedPowerToughness);
    }

    [Fact]
    public async Task ThePaidBodyIncludesXAndTheSpellsOtherMana()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        game.Script(game.Alice).QueueX(2);
        await ScenarioKit.Cast(game, game.Alice, "Blaze", "2R", game.Bob);
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Equal(2, spell.ChosenX);
        Assert.Equal(3, spell.ManaSpent.Total);
        await game.ResolveAsync();

        Assert.Equal(18, game.Bob.LifeTotal);
        Assert.Equal((3, 3), Assert.Single(Tokens(game.Alice)).PrintedPowerToughness);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Empty(Tokens(game.Alice));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [SecondEffectCase]
    public async Task AnEndStepCastWaitsForTheNextEndStepAndTheDelayedTriggerCanBeAnswered(bool copy)
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        await game.BeginStepAsync(StepStateType.End);
        await ScenarioKit.Cast(game, game.Alice, "Quick Study", "2U");
        await game.ResolveAsync();
        var token = Assert.Single(Tokens(game.Alice));
        var moves = game.Record<CardMovedEvent>();
        var offered = false;
        game.SetTurn(game.Bob, turn: 2);
        var counter = (Card)game.Place(game.Bob, "Stifle", ZoneType.Hand);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            offered = true;
            var stack = game.Services.Stack;
            var entry = Assert.Single(stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is DelayedTriggeredAbility);
            var delayed = Assert.IsType<DelayedTriggeredAbility>(entry.Object);
            Assert.Same(game.Alice, delayed.Controller);
            if (copy) OntoTheStack.CopyDelayed(stack, entry, game.Bob, game.Services.EventBus);
            game.AddMana(game.Bob, "U");
            game.Script(game.Bob).QueueTargets([delayed]);
            return new PriorityAction.CastSpell(counter, []);
        });

        await game.BeginStepAsync(StepStateType.End);
        Assert.True(offered);
        Assert.Equal(copy ? 1 : 0, moves.Count(move => move.ToZone == ZoneType.Exile && move.Card == token));
        game.SetTurn(game.Carol, turn: 3);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(copy ? 1 : 0, moves.Count(move => move.ToZone == ZoneType.Exile && move.Card == token));
    }

    [Fact]
    [SecondEffectCase]
    public async Task TheStolenEntrantIsExiledAndACopyKeepsTheCreatedSize()
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        game.Place(game.Alice, "Goblin Electromancer");
        await ScenarioKit.Cast(game, game.Alice, "Divination", "1U");
        await game.ResolveAsync();
        var original = Assert.Single(Tokens(game.Alice));
        var originalRef = original.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(original, game.Bob));
        await ScenarioKit.Cast(game, game.Bob, "Cackling Counterpart", "1UU", original);
        await game.ResolveAsync();
        var copied = Assert.Single(Tokens(game.Bob), token => token != original);
        Assert.Equal((2, 2), copied.PrintedPowerToughness);

        var exiles = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(originalRef, Assert.Single(exiles, move => move.ToZone == ZoneType.Exile
            && move.Card is Permanent { IsToken: true }).ObjectThatLeft);
        Assert.Same(copied, Assert.Single(Tokens(game.Bob)));
    }

    [Fact]
    public async Task ATokenThatLeftCannotBeFoundAtTheEndStep()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        await game.ResolveAsync();
        var token = Assert.Single(Tokens(game.Alice));
        var original = token.Ref;

        // CR 111.8, 400.7: Cloudshift cannot return a token that left the battlefield.
        var watcher = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Hellkite);
        game.Leave(watcher, ZoneType.Graveyard);
        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", token);
        await game.ResolveAsync();
        Assert.Empty(Tokens(game.Alice));

        var delayed = Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.Equal(original, Assert.Single(delayed.About.Named).Ref);
        Assert.Empty(delayed.About.StillThere);
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.DoesNotContain(moves, move => move.Card == token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APreventedEntryDoesNotBecomeATrackedObject(bool preventCreation)
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        var other = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        if (preventCreation)
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>((_, _) => true, (_, _) => null));
        else
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (intent, _) => intent.Card is Permanent { IsToken: true } && intent.ToZone == ZoneType.Battlefield,
                (intent, _) => intent with { ToZone = ZoneType.Exile }));

        await ScenarioKit.Cast(game, game.Alice, "Divination", "2U");
        await game.ResolveAsync();

        Assert.Empty(Tokens(game.Alice));
        Assert.Empty(Assert.Single(game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()).About.Named);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FixedBodiesUseTheSameLifetimeAcrossSpellTriggerAndActivation(int seats)
    {
        using var game = CastWithTargetsInAGameTests.Table(seats);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Daring Piracy");
        var guildmage = game.Place(game.Alice, "Rakdos Guildmage");
        var discard = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var bears = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var activations = guildmage.Abilities.OfType<ActivatedAbility>().ToArray();
        game.AddMana(game.Alice, "3B");
        game.Script(game.Alice).QueueFromHand(discard);
        game.Script(game.Alice).QueueTargets([bears]);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(activations[0], [])));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, bears.Zone);
        Assert.Equal(ZoneType.Graveyard, discard.Zone);

        game.AddMana(game.Alice, "3R");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateAbility(activations[1], [])));
        await game.ResolveAsync();
        var goblin = Assert.Single(Tokens(game.Alice));
        Assert.Equal(("Goblin Token", 2, 1), (goblin.Name, goblin.GetEffectivePower(), goblin.GetEffectiveToughness()));

        await ScenarioKit.Cast(game, game.Alice, "Feral Lightning", "3RRR");
        await game.ResolveAsync();
        await game.BeginStepAsync(StepStateType.BeginningOfCombat);
        var tokens = Tokens(game.Alice);
        Assert.Equal(5, tokens.Length);
        Assert.Equal(3, tokens.Count(token => token.Name == "Elemental Token" && token.GetEffectivePower() == 3
            && token.GetEffectiveToughness() == 1));
        var pirate = Assert.Single(tokens, token => token.Name == "Pirate Token");
        Assert.True(CombatAbilities.HasKeyword(pirate, "Menace"));
        Assert.All(tokens, token => Assert.True(CombatAbilities.HasKeyword(token, "Haste")));

        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(5, moves.Count(move => move.ToZone == ZoneType.Exile && tokens.Any(token => token == move.Card)));
        Assert.Empty(Tokens(game.Alice));
    }

    [Fact]
    public async Task BothBotPoliciesRankAPaidBodyAheadOfAZeroBody()
    {
        using var game = CastWithTargetsInAGameTests.Table(2);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Hellkite);
        await ScenarioKit.Cast(game, game.Alice, "Mishra's Bauble", "");
        await ScenarioKit.Cast(game, game.Alice, "Quick Study", "2U");
        var firings = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().ToArray();
        var paid = Assert.Single(firings, trigger => trigger.TriggeringCastManaSpent == 3);
        var free = Assert.Single(firings, trigger => trigger.TriggeringCastManaSpent == 0);
        Assert.True(Majik.Bot.Heuristic.TriggerOrderPolicy.ScoreTrigger(paid) > Majik.Bot.Heuristic.TriggerOrderPolicy.ScoreTrigger(free));
        Assert.Equal([paid, free], await new HeuristicBotAgent().OrderTriggersAsync(game.Context(), [free, paid]));
    }

    // CR 513.1-2: made after the attack, or on another turn with nothing to block, the tokens are gone before they can fight.
    [Theory]
    [InlineData("Feral Lightning", 2, 0, StepStateType.PreCombatMain, true)]
    [InlineData("Feral Lightning", 2, 0, StepStateType.PostCombatMain, false)]
    [InlineData("Rakdos Guildmage", 2, 0, StepStateType.PreCombatMain, true)]
    [InlineData("Rakdos Guildmage", 2, 0, StepStateType.PostCombatMain, false)]
    [InlineData("Rakdos Guildmage", 2, 0, StepStateType.End, false)]
    [InlineData("Rakdos Guildmage", 2, 1, StepStateType.Upkeep, false)]
    [InlineData("Rakdos Guildmage", 2, 1, StepStateType.PostCombatMain, false)]
    [InlineData("Rakdos Guildmage", 2, 1, StepStateType.End, true)]
    [InlineData("Rakdos Guildmage", 4, 1, StepStateType.End, false)]
    [InlineData("Rakdos Guildmage", 4, 3, StepStateType.End, true)]
    public async Task BothBotsMakeTheTokensOnlyWhenTheyCanFight(string card, int seats, int active, StepStateType step, bool makes)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = CastWithTargetsInAGameTests.Table(seats);
            for (var i = 0; i < 6; i++) game.Place(game.Alice, "Mountain");
            var source = game.Place(game.Alice, card, card == "Feral Lightning" ? ZoneType.Hand : ZoneType.Battlefield);
            game.SetTurn(game.Players[active], turn: 5);
            game.SetAgent(game.Alice, client ? Majik.Bot.BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent());
            if (!client && source.Zone == ZoneType.Battlefield)
            {
                // The engine's bot activates only from mana that is already in its pool: its judge is asked instead.
                var make = source.Abilities.OfType<ActivatedAbility>().Last();
                Assert.Equal(makes, TurnChangePolicy.WorthActivating(make, game.Context(game.Alice).AtStep(step)));
                continue;
            }

            var entries = game.Record<CardMovedEvent>();
            await game.BeginStepAsync(step);
            Assert.Equal(makes, entries.Any(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotMakesABlockerOnlyForAnAttackOnIt(bool attacked)
    {
        using var game = CastWithTargetsInAGameTests.Table(4);
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Rakdos Guildmage");
        var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.Script(game.Bob).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, attacked ? game.Alice : game.Carol)]));
        game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Midrange", seed: 1));
        var made = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }) made.Add(game.Context().CurrentPhase);
        });
        await game.RunTurnAsync(game.Bob, 5);
        Assert.Equal(attacked ? [StepStateType.DeclareAttackers] : [], made);
    }

    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken)];
}

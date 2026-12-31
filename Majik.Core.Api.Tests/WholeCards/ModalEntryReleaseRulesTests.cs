using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

[Trait("NotAGuard", "plays the modal cohort's printed rules in games")]
public sealed class ModalEntryReleaseRulesTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATriggerWithNoPossibleModeNeverReachesTheStack(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.Place(you, "Retreat to Valakut");
        var log = new DecisionLog();
        log.Attach(game.Game);
        await game.EnterAsync(you, "Forest");
        await CounterAbilityGame.PutPending(game, you);

        // Rules 603.3c and 700.2b: with no creature, neither mode can be chosen.
        Assert.Null(game.Services.Stack.Top);
        Assert.DoesNotContain(log.Entries, entry => entry.Decision.Context.Reason == DecisionReason.Modes);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLandModeDependsOnHowItEntered(int seats)
    {
        var names = ModalTriggersAndDamageBotGames.Names.Where(name =>
            EmbeddedCardRepository.Shared.GetByName(name)!.OracleText?.Contains("When this land enters untapped, ", StringComparison.Ordinal) == true).ToArray();
        Assert.NotEmpty(names);
        foreach (var name in names)
        foreach (var test in new (int Lands, bool Copy, string Rule)[] { (1, true, ""), (1, false, "Amulet of Vigor"),
                     (0, false, "Spelunking"), (2, false, ""), (2, false, "Archon of Emeria") })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            for (var i = 0; i < test.Lands; i++) game.Place(you, "Forest");
            if (test.Rule.Length > 0) game.Place(test.Rule == "Archon of Emeria" ? game.Bob : you, test.Rule);
            var first = (Permanent)game.Place(you, name, ZoneType.Hand);
            var entering = test.Copy ? new[] { first, (Permanent)game.Place(you, name, ZoneType.Hand) } : [first];
            var log = new DecisionLog();
            log.Attach(game.Game);
            game.Script(you).QueueMode(1);

            // Rules 614.12 and 603.6a: an entry replacement sees the other lands already present.
            using (game.Game.EnterScope())
                await ZoneService.PutOntoBattlefieldAsync([.. entering.Select(land => new ZoneMove(land, ZoneType.Battlefield, you))],
                    ResolutionContext.For(you, null, game.Context(you), chosenTargets: null), game.Services.Zones);
            var qualifies = test.Rule == "Spelunking" || test.Lands == 2 && test.Rule != "Archon of Emeria";
            Assert.All(entering, land => Assert.Equal(!qualifies, land.IsTapped));
            await game.ResolveAsync();

            Assert.Equal(qualifies ? 1 : 0, log.Entries.Count(entry => entry.Decision.Context.Reason == DecisionReason.Modes));
            if (test.Rule == "Amulet of Vigor") Assert.False(first.IsTapped);
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheLifeGainResolvesWithNoTargetButStopsWhenItsChosenTargetLeaves(int seats, bool chooseTarget)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var target = game.Place(game.Players[^1], "Grizzly Bears", ZoneType.Graveyard);
        var before = you.LifeTotal;
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets(chooseTarget ? [target] : []);
        var source = await game.EnterAsync(you, "Commander Raffi Musiker");
        await CounterAbilityGame.PutPending(game, you);
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(source, trigger.Source);
        // Rule 608.2b: a chosen target that has left is illegal. A target slot left empty needs no recheck.
        if (chooseTarget)
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Exile, target.Owner);
        }
        await game.ResolveAsync();
        Assert.Equal(before + (chooseTarget ? 0 : 2), you.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task FlashLetsTheEntryCounterWhileTheOtherObjectIsStillOnTheStack(int seats, bool ability)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe);
        object target;
        if (ability)
        {
            target = (await CounterAbilityGame.Draw(game, foe)).Entry;
        }
        else
        {
            await ScenarioKit.Cast(game, foe, "Grizzly Bears", "CG");
            target = game.Services.Stack.Top!;
        }
        var forest = game.Place(foe, "Forest");
        using (game.Game.EnterScope()) Assert.Single(forest.Abilities.OfType<IManaAbility>()).Activate();
        var before = foe.Zones.Hand.Count;
        var script = game.Script(you);
        script.QueueMode(ability ? 0 : 2);
        script.QueueTargets([target]);
        var source = await ScenarioKit.Cast(game, you, ability ? "Subcommander T'Pol" : "Fangkeeper's Familiar",
            ability ? "CCU" : "CBGU");
        await game.ResolveAsync();

        // Rules 115.5, 605.3b and 700.2c: the chosen mode names only its valid stack target.
        Assert.Same(StackEntry.Unwrap(target),
            StackEntry.Unwrap(Assert.Single(Assert.Single(script.TargetRequestsSeen).LegalCandidates)));
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(before, foe.Zones.Hand.Count);
        Assert.Empty(game.Services.Stack.TargetableOnStack());
        if (!ability) Assert.Contains(foe.Zones.Graveyard.CardsView, card => card.Name == "Grizzly Bears");
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheCastTriggerBlinksFromAnEndStepEvenIfItsUnderlyingSpellIsCountered(int seats, bool token)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe, StepStateType.End);
        await game.BeginStepAsync(StepStateType.End);
        var source = (Permanent)game.Place(you, "Kykar, Zephyr Awakener");
        var original = (Permanent)game.Place(foe, "Grizzly Bears");
        var target = original;
        if (token)
        {
            using var scope = game.Game.EnterScope();
            target = Assert.Single(TokenFactory.CreateCopies(original, foe, zones: game.Services.Zones));
        }
        var old = target.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(target, you));
        game.Script(you).QueueMode(0);
        game.Script(you).QueueTargets([target]);
        var spell = await ScenarioKit.Cast(game, you, "Opt", "U");
        var spellOnStack = game.Services.Stack.Top!;
        await CounterAbilityGame.PutPending(game, you);
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(source, trigger.Source);
        Assert.Same(target, Assert.Single(Assert.Single(game.Script(you).TargetRequestsSeen).LegalCandidates));
        await ScenarioKit.Cast(game, foe, "Counterspell", "UU", spellOnStack);
        await CounterAbilityGame.ResolveTop(game);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        game.Leave(source, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.False(target.IsPresentOnBattlefield);

        // Rules 111.8, 400.7 and 513.2: the delayed ability waits until the next turn.
        game.SetTurn(you, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        await game.ResolveAsync();
        Assert.Equal(!token, target.IsPresentOnBattlefield);
        if (!token)
        {
            Assert.Same(foe, target.Controller);
            Assert.NotEqual(old, target.Ref);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MatterweaverCreatesItsTokenEvenWhenTheCreatureSpellIsCountered(int seats)
    {
        foreach (var countered in new[] { false, true })
        {
            using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
            var you = game.Alice;
            var foe = game.Players[^1];
            var source = game.Place(you, "Oltec Matterweaver");
            game.Script(you).QueueMode(0);
            var creature = await ScenarioKit.Cast(game, you, "Grizzly Bears", "CG");
            var spell = game.Services.Stack.Top!;
            await CounterAbilityGame.PutPending(game, you);
            Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
            if (countered)
            {
                await ScenarioKit.Cast(game, foe, "Counterspell", "UU", spell);
                await CounterAbilityGame.ResolveTop(game);
            }

            // Rules 601.2i and 603.3: the cast has already happened and its trigger is independent of the spell.
            await CounterAbilityGame.ResolveTop(game);
            var token = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == "Gnome Token");
            Assert.True(token.HasType(CardType.Artifact));
            Assert.Equal(1, token.GetEffectivePower());
            Assert.Equal(1, token.GetEffectiveToughness());
            Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Stack, creature.Zone);
            await game.ResolveAsync();
            Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Battlefield, creature.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ATriggeredLandEntryStillLeavesTheLandPlayAndBuffsCreaturesAtResolution(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        var retreat = game.Place(you, "Retreat to Emeria");
        var source = (Permanent)game.Place(you, "Scaretiller");
        var drum = (Permanent)game.Place(you, "Springleaf Drum");
        var land = (Permanent)game.Place(you, "Forest", ZoneType.Hand);
        var laterLand = game.Place(you, "Island", ZoneType.Hand);
        var script = game.Script(you);
        script.QueueChoice(candidates => [Assert.Single(candidates, candidate => ReferenceEquals(candidate, source))]);
        script.QueueModes(0);
        script.QueueFromHand(land);
        var mana = drum.EffectiveAbilities.OfType<IManaAbility>().First();
        Assert.True(await game.ActAsync(you, new PriorityAction.ActivateManaAbility(drum, mana)));
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(source, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        await CounterAbilityGame.ResolveTop(game);
        Assert.True(land.IsTapped);

        script.QueueMode(1);
        await CounterAbilityGame.PutPending(game, you);
        Assert.Same(retreat, Assert.IsType<TriggeredAbility>(game.Services.Stack.Top).Source);
        var inTime = (Permanent)game.Place(you, "Grizzly Bears");
        await game.ResolveAsync();
        var tooLate = (Permanent)game.Place(you, "Grizzly Bears");
        // Rules 305.4 and 611.2c: the effect puts the land there and fixes the affected group on resolution.
        Assert.Equal(3, inTime.GetEffectivePower());
        Assert.Equal(2, tooLate.GetEffectivePower());
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(laterLand)));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeclaringScaretillerAsAnAttackerReturnsItsLandTappedOnce(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var source = (Permanent)game.Place(you, "Scaretiller");
        var land = (Permanent)game.Place(you, "Forest", ZoneType.Graveyard);
        var rivalLand = game.Place(foe, "Forest", ZoneType.Graveyard);
        var log = new DecisionLog();
        log.Attach(game.Game);
        source.ClearSummoningSickness();
        var script = game.Script(you);
        script.QueueMode(1);
        script.QueueTargets([land]);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        await game.RunTurnAsync(you);

        // Rules 508.1f and 603.2e: declaring the attacker taps it and triggers once.
        Assert.Single(log.Entries, entry => entry.Decision.Context.Reason == DecisionReason.Modes);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
        Assert.True(land.IsTapped);
        Assert.Equal(ZoneType.Graveyard, rivalLand.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task QuinjetCanChooseTheOptionalModeWithNoHeroAndChooseAgainWhenItAttacks(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var hero = game.Place(you, "Black Panther, Vanguard", ZoneType.Graveyard);
        var rivalHero = game.Place(foe, "Black Panther, Vanguard", ZoneType.Graveyard);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var script = game.Script(you);
        script.QueueMode(0);
        var source = (Permanent)await game.EnterAsync(you, "Avengers Quinjet");
        await game.ResolveAsync();
        var entry = Assert.Single(log.Entries.Select(row => row.Decision).OfType<ChooseOption>(),
            decision => decision.Context.Reason == DecisionReason.Modes);
        Assert.True(entry.Check([0]).IsLegal);
        Assert.Equal(ZoneType.Graveyard, hero.Zone);
        Assert.Empty(script.TargetRequestsSeen);

        game.Place(you, "Craw Wurm");
        source.ClearSummoningSickness();
        var crew = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ => new PriorityAction.ActivateAbility(crew, []));
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        script.QueueMode(1);
        script.QueueTargets([hero]);
        await game.RunTurnAsync(you);

        // Rule 700.2c: choosing the second mode has exactly the one legal target.
        Assert.Same(hero, Assert.Single(Assert.Single(script.TargetRequestsSeen).LegalCandidates));
        Assert.Equal(ZoneType.Hand, hero.Zone);
        Assert.Equal(ZoneType.Graveyard, rivalHero.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EntryAndSuccessiveAttacksChooseTheirModesIndependently(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var script = game.Script(you);
        script.QueueMode(1);
        var source = (Permanent)await game.EnterAsync(you, "Galadriel, Gift-Giver");
        await game.ResolveAsync();
        Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == PredefinedToken.Food.TokenName);

        var recipient = (Permanent)game.Place(you, "Grizzly Bears");
        source.ClearSummoningSickness();
        script.QueueMode(0);
        script.QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(source, request.LegalCandidates);
            Assert.Contains(recipient, request.LegalCandidates);
            return [recipient];
        });
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        await game.RunTurnAsync(you);
        Assert.Equal(3, recipient.GetEffectivePower());

        script.QueueMode(2);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, foe)]));
        await game.RunTurnAsync(you, turn: 3);
        Assert.Contains(you.Zones.Battlefield.CardsView, card => card.Name == PredefinedToken.Treasure.TokenName);
        Assert.Equal(3, recipient.GetEffectivePower());
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task TheStunModeTapsAnUntappedCreatureOrChoosesNothing(int seats, bool chooseTarget)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var giant = (Permanent)game.Place(foe, "Hill Giant");
        game.Script(you).QueueMode(1);
        game.Script(you).QueueTargets(chooseTarget ? [giant] : []);

        var source = (Permanent)await game.EnterAsync(you, "Subcommander T'Pol");
        await game.ResolveAsync();

        Assert.Equal(chooseTarget, giant.IsTapped);
        Assert.Equal(chooseTarget ? 1 : 0, giant.Counters.Count(CounterType.Stun));
        Assert.False(source.IsTapped);
        Assert.Equal(0, source.Counters.Count(CounterType.Stun));
        if (!chooseTarget) return;

        // CR 122.1d: the counter replaces the first untap only.
        await game.RunTurnAsync(foe, turn: 2);
        Assert.True(giant.IsTapped);
        Assert.Equal(0, giant.Counters.Count(CounterType.Stun));
        await game.RunTurnAsync(foe, turn: 3);
        Assert.False(giant.IsTapped);
    }
}

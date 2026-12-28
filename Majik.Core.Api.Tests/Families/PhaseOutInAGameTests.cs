using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PhaseOutInAGameTests
{
    private const string Defiant = "U.S.S. Defiant, Mirror Migrant";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Defiant, 1)]
    [Validates(Defiant, 2)]
    [Validates(Defiant, 3)]
    [Validates(Defiant, 4)]
    public async Task FlashAtTheEndOfAnOpponentsTurnPhasesTheShipAndCreatureTogether(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(game.Bob, StepStateType.End);
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var gear = (Permanent)game.Place(game.Bob, "Bonesplitter");
        gear.AttachTo(creature);
        var aura = (Permanent)game.Place(you, "Rancor");
        aura.AttachTo(creature);
        var departures = game.Record<PermanentPhasedOutEvent>();
        game.Script(you).QueueTargets([creature]);
        game.AddMana(you, "2");

        Assert.Null(CardImplementation.RefusalOf(Defiant));
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();

        Assert.True(ship.IsPhasedOut);
        Assert.True(creature.IsPhasedOut);
        Assert.True(gear.IsPhasedOut);
        Assert.True(aura.IsPhasedOut);
        Assert.Equal(4, Assert.Single(departures).Permanents.Count);
        await game.RunTurnAsync(you);
        Assert.True(ship.IsPresentOnBattlefield);
        Assert.True(creature.IsPresentOnBattlefield);
        Assert.Same(creature, gear.AttachedTo);
        Assert.Same(creature, aura.AttachedTo);

        game.SetTurn(you);
        var station = Assert.Single(ship.Abilities.OfType<ActivatedAbility>(),
            candidate => candidate.Definition is Definitions.ActivatedAbilityDef frame && Station.Is(frame));
        var pilot = (Permanent)game.Place(you, new Creature("Seven-power pilot", "", 7, 7));
        game.Script(you).QueueChoice(_ => [pilot]);
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.True(pilot.IsTapped);
        Assert.Equal(7, ship.Counters.Count(CounterType.Charge));
        Assert.False(ship.IsEffectivelyCreature());
        Assert.False(ship.HasEffectiveKeyword("Flying"));

        var elf = (Permanent)game.Place(you, "Llanowar Elves");
        game.Script(you).QueueChoice(_ => [elf]);
        Assert.True(await game.ActivateAsync(you, station));
        await game.ResolveAsync();
        Assert.True(elf.IsTapped);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.IsEffectivelyCreature());
        Assert.True(ship.HasEffectiveKeyword("Flying"));
        Assert.Equal((5, 5), (ship.GetEffectivePower(), ship.GetEffectiveToughness()));

        game.SetTurn(game.Players[^1], StepStateType.End);
        var guardian = game.Place(you, "Guardian of Faith", ZoneType.Hand);
        game.Script(you).QueueTargets([ship]);
        game.AddMana(you, "1WW");
        Assert.True(await game.CastAsync(you, guardian));
        await game.ResolveAsync();
        Assert.True(ship.IsPhasedOut);
        await game.RunTurnAsync(you);
        Assert.Equal(8, ship.Counters.Count(CounterType.Charge));
        Assert.True(ship.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(2, "none")]
    [InlineData(4, "none")]
    [InlineData(2, "target changes control")]
    [InlineData(4, "target changes control")]
    [InlineData(2, "source leaves")]
    [InlineData(4, "source leaves")]
    [InlineData(2, "source returns")]
    [InlineData(4, "source returns")]
    [InlineData(2, "target returns")]
    [InlineData(4, "target returns")]
    [InlineData(2, "source changes control")]
    [InlineData(4, "source changes control")]
    [InlineData(4, "target owner leaves")]
    public async Task TheAnnouncedTargetAndSourceAreCheckedSeparately(int seats, string change)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(game.Bob, StepStateType.End);
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        var owner = change == "target owner leaves" ? game.Players[2] : you;
        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        if (owner != you) creature.ChangeController(you);
        var stolen = (Permanent)game.Place(you, "Hill Giant");
        stolen.ChangeController(game.Bob);
        game.Script(you).OtherTargets = request =>
        {
            Assert.DoesNotContain(stolen, request.LegalCandidates);
            return change == "none" ? [] : [creature];
        };
        game.AddMana(you, "2");
        Assert.True(await game.CastAsync(you, ship));

        var acted = false;
        Task? concession = null;
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ => PriorityAction.Pass);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            Assert.IsAssignableFrom<TriggeredAbility>(game.Services.Stack.Top);
            acted = true;
            switch (change)
            {
                case "target changes control":
                    creature.ChangeController(game.Bob);
                    break;
                case "target returns":
                    game.Leave(creature, ZoneType.Exile);
                    game.Place(you, creature);
                    break;
                case "source changes control":
                    ship.ChangeController(game.Bob);
                    break;
                case "target owner leaves":
                    concession = game.Game.ConcedeWhenNextChecked(owner);
                    break;
                case "source leaves":
                    game.Leave(ship, ZoneType.Exile);
                    break;
                case "source returns":
                    game.Leave(ship, ZoneType.Exile);
                    game.Place(you, ship);
                    break;
            }
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();

        Assert.True(acted);
        Assert.Equal(change is "none" or "source changes control", ship.IsPhasedOut);
        Assert.Equal(change is "source leaves" or "source returns" or "source changes control", creature.IsPhasedOut);
        if (change == "source changes control") Assert.Equal(game.Bob.Id, ship.Phasing?.ReturnControllerId);
        if (concession is not null)
        {
            await concession.WaitAsync(HangGuard.Bound);
            Assert.True(owner.HasLost);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FlashInResponseSavesATokenFromRemovalAndTheCopiedTriggerSharesItsTarget(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(you);
        await ScenarioKit.Cast(game, you, "Raise the Alarm", "1W");
        await game.ResolveAsync();
        var tokens = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
        Assert.Equal(2, tokens.Length);
        var saved = tokens[0];
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", saved);
        game.Script(you).QueueTargets([saved]);
        game.AddMana(you, "2");
        Assert.True(await game.CastAsync(you, ship));

        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ => PriorityAction.Pass);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is TriggeredAbility);
            Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, original, you, game.Services.EventBus));
            return PriorityAction.Pass;
        });
        var departures = game.Record<PermanentPhasedOutEvent>();
        await game.ResolveAsync();

        Assert.Single(departures);
        Assert.True(saved.IsPhasedOut);
        Assert.True(ship.IsPhasedOut);
        Assert.True(tokens[1].IsPresentOnBattlefield);
        Assert.Equal(0, saved.MarkedDamage);
        await game.RunTurnAsync(you);
        Assert.True(saved.IsPresentOnBattlefield);
        Assert.True(saved.IsToken);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsLeaveTheirAttackerAloneAndFlashBeforeTheNextUntap(int seats, bool clientBot)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.SetTurn(you, StepStateType.PreCombatMain);
        game.AddMana(you, "2");
        Assert.True(CastJudge.WaitsForPhasingEntry(game.Context(you), ship));
        var precombat = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.IsNotType<PriorityAction.CastSpell>(precombat);

        game.SetTurn(game.Players[^1], StepStateType.End, turn: 2);
        if (you.ManaPool.Total == 0) game.AddMana(you, "2");
        var atEnd = await bot.ChoosePriorityActionAsync(game.Context(you));
        Assert.Same(ship, Assert.IsType<PriorityAction.CastSpell>(atEnd).Card);
        Assert.True(await game.ActAsync(you, atEnd));
        await game.ResolveAsync();
        Assert.True(ship.IsPhasedOut);
        Assert.True(creature.IsPresentOnBattlefield);
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(you);
        Assert.Contains(attacks, attack => attack.Attacker == creature);
        Assert.True(ship.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAnimatedShipCanTargetItselfAndPhasesOnce(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        var animator = (Permanent)game.Place(you, "Hill Giant");
        var artifacts = Selector.Permanents(ObjectFilter.Is(CardType.Artifact));
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(artifacts,
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])),
            new LayerPart.PtSet(PtFormula.Of(3, 3))), Layer.Type, animator));
        game.Script(you).OtherTargets = request =>
        {
            Assert.Same(ship, Assert.Single(request.LegalCandidates.Where(candidate => candidate == ship)));
            return [ship];
        };
        game.AddMana(you, "2");
        var departures = game.Record<PermanentPhasedOutEvent>();
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();
        Assert.Same(ship, Assert.Single(Assert.Single(departures).Permanents));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(2, 100)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    [InlineData(4, 100)]
    public async Task AnUnboundedSlotOffersEachEligibleCreatureOnceAndPhasesOneBatch(int seats, int count)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var guardian = (Permanent)game.Place(you, "Guardian of Faith", ZoneType.Hand);
        var eligible = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(you, "Grizzly Bears")).ToArray();
        var rival = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal(count, request.LegalCandidates.Count);
            Assert.All(eligible, permanent => Assert.Contains(permanent, request.LegalCandidates));
            Assert.DoesNotContain(guardian, request.LegalCandidates);
            Assert.DoesNotContain(rival, request.LegalCandidates);
            return request.LegalCandidates;
        };
        game.AddMana(you, "1WW");
        var departures = game.Record<PermanentPhasedOutEvent>();
        Assert.True(await game.CastAsync(you, guardian));
        await game.ResolveAsync();
        Assert.True(guardian.IsPresentOnBattlefield);
        Assert.True(rival.IsPresentOnBattlefield);
        Assert.All(eligible, permanent => Assert.True(permanent.IsPhasedOut));
        if (count == 0) Assert.Empty(departures);
        else Assert.Equal(count, Assert.Single(departures).Permanents.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADelayedExileIsSpentWhileTheTargetIsPhasedOut(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        game.SetTurn(game.Bob, StepStateType.PostCombatMain);
        var ship = (Permanent)game.Place(you, Defiant, ZoneType.Hand);
        var hidden = (Permanent)game.Place(you, "Grizzly Bears");
        var present = game.Place(you, "Hill Giant");
        var bearer = (Permanent)game.Place(you, "Sol Ring");
        var delayed = new TriggerProgram.NextEndStepExileProgram(LogicalClockScope.Current.NextTimestamp(), "Exile them");
        var operands = new DelayedObjectOperands(bearer, About.Objects(hidden, present), (bearer.Ref, null), ExpiresAtCleanup: false);
        game.Services.Triggers.RegisterDelayed(delayed.Build(operands, you, identity: null));

        game.Script(you).QueueTargets([hidden]);
        game.AddMana(you, "2");
        Assert.True(await game.CastAsync(you, ship));
        await game.ResolveAsync();
        Assert.True(hidden.IsPhasedOut);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Exile, present.Zone);
        Assert.True(hidden.IsPhasedOut);
        await game.RunTurnAsync(you);
        Assert.True(hidden.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ConvokeCanTapCreaturesThatWereAnnouncedToPhaseOutAlongsideAnArtifact(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var spell = game.Place(you, "Clever Concealment", ZoneType.Hand);
        var first = (Permanent)game.Place(you, "Grizzly Bears");
        var second = (Permanent)game.Place(you, "Hill Giant");
        var artifact = (Permanent)game.Place(you, "Bonesplitter");
        var excluded = (Permanent)game.Place(you, "Forest");
        game.Script(you).OtherTargets = request =>
        {
            Assert.DoesNotContain(excluded, request.LegalCandidates);
            Assert.Contains(artifact, request.LegalCandidates);
            return [first, second, artifact];
        };
        game.Script(you).QueueChoice(_ => [first, second]);
        game.AddMana(you, "WW");
        Assert.True(await game.CastAsync(you, spell));
        Assert.True(first.IsTapped);
        Assert.True(second.IsTapped);
        Assert.True(first.IsPresentOnBattlefield);
        var departures = game.Record<PermanentPhasedOutEvent>();
        await game.ResolveAsync();
        Assert.Equal(new[] { first, second, artifact }, Assert.Single(departures).Permanents);
        Assert.True(excluded.IsPresentOnBattlefield);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsFlashInResponseAndChooseTheCreatureThatWouldDie(int seats, bool clientBot)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var saved = (Permanent)game.Place(you, "Grizzly Bears");
        var healthy = (Permanent)game.Place(you, "Hill Giant");
        var ship = game.Place(you, Defiant, ZoneType.Hand);
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        game.SetTurn(game.Bob, StepStateType.PreCombatMain);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", saved);
        game.AddMana(you, "2");

        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        Assert.Same(ship, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.True(saved.IsPhasedOut);
        Assert.True(healthy.IsPresentOnBattlefield);
        Assert.Equal(0, saved.MarkedDamage);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, false, true)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsSaveTheirLosingAttackerAndKeepTheirOnlyBlocker(int seats, bool clientBot, bool attacking)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var rival = game.Bob;
        var creature = (Permanent)game.Place(you, "Grizzly Bears");
        var larger = (Permanent)game.Place(rival, "Hill Giant");
        var ship = game.Place(you, Defiant, ZoneType.Hand);
        game.Place(you, "Plains");
        game.Place(you, "Plains");
        var active = attacking ? you : rival;
        var attacker = attacking ? creature : larger;
        var blocker = attacking ? larger : creature;
        game.SetTurn(active, StepStateType.DeclareBlockers);
        var combat = game.Game.BeginCombat(active);
        combat.DeclareAttackers([new(attacker, attacking ? rival : you)]);
        combat.DeclareBlockers([new(blocker, attacker)]);
        game.AddMana(you, "2");

        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var action = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (attacking)
        {
            Assert.Same(ship, Assert.IsType<PriorityAction.CastSpell>(action).Card);
            Assert.True(await game.ActAsync(you, action));
            await game.ResolveAsync();
            Assert.True(creature.IsPhasedOut);
            Assert.False(combat.IsAttacking(creature));
        }
        else
        {
            Assert.IsNotType<PriorityAction.CastSpell>(action);
            Assert.True(combat.IsBlocking(creature));
        }
    }
}

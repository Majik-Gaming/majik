using Majik.Core.CardData;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Exercises the card in a full four-seat game with both bots.")]
public sealed class SacrificeOwnSourceInAGameTests
{
    private const string EndStep = "At the beginning of the end step";
    private const string Targeted = "When this creature becomes the target of a spell or ability";
    private const string NoIslands = "When you control no Islands";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndStepSacrificesOnAnotherPlayersTurn(int seats)
    {
        using var game = Table(seats);
        var source = PlaceFromPrint(game, "Ball Lightning", EndStep, "sacrifice this creature");
        game.SetTurn(game.Players[^1]);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task EnteringAfterAnEndStepBeginsWaitsForTheNextPlayersEndStep()
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, "Viashino Sandstalker", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            game.MoveOntoBattlefield(game.Alice, source);
            return PriorityAction.Pass;
        });
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        game.SetTurn(game.Bob, turn: 2);
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(ZoneType.Hand, source.Zone);
    }

    [Fact]
    public async Task TheEndStepReturnsTheCreatureOnEveryPlayersTurn()
    {
        using var game = Table(4);
        var source = game.Place(game.Alice, "Glitterfang", ZoneType.Hand);
        for (var i = 0; i < game.Players.Count; i++)
        {
            game.SetTurn(game.Players[i], turn: i + 1);
            game.MoveOntoBattlefield(game.Alice, source);
            await game.BeginStepAsync(StepStateType.End);
            Assert.Equal(ZoneType.Hand, source.Zone);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TargetingItTwiceInOneSpellStillTriggersOnce(int seats)
    {
        using var game = Table(seats);
        var source = PlaceFromPrint(game, "Phantasmal Bear", Targeted, "sacrifice it");
        var caster = game.Players[^1];
        var spell = SelfBecomesTargetEventGame.Hold(game, caster, twice: true);
        Assert.True(await game.CastAsync(caster, spell, source, source));
        Assert.Single(game.Services.Triggers.QueuedSince(0));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheLastIslandCanBeMissingOnlyDuringResolution(int seats)
    {
        using var game = Table(seats);
        var island = game.Place(game.Alice, "Island");
        var artifact = game.Place(game.Alice, "Sol Ring");
        var source = PlaceFromPrint(game, "Dandân", NoIslands, "sacrifice this creature");
        game.Script(game.Alice).QueueTargets([island, artifact]);
        await ScenarioKit.Cast(game, game.Alice, "Ghostly Flicker", "2U");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, island.Zone);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task LeavingTogetherDoesNotExposeAnIntermediateState(int seats)
    {
        using var game = Table(seats);
        var island = game.Place(game.Alice, "Island");
        var source = PlaceFromPrint(game, "Dandân", NoIslands, "sacrifice this creature");
        var original = source.Ref;
        game.Script(game.Alice).QueueTargets([island, source]);
        await ScenarioKit.Cast(game, game.Alice, "Ghostly Flicker", "2U");
        await game.ResolveAsync();
        Assert.NotEqual(original, source.Ref);
        Assert.Equal(ZoneType.Battlefield, island.Zone);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Fact]
    public async Task ChangingTheLastIslandsTypeTriggersTheSacrifice()
    {
        using var game = Table(4);
        var island = game.Place(game.Alice, "Island");
        var source = PlaceFromPrint(game, "Dandân", NoIslands, "sacrifice this creature");
        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Evil Presence", "B", island);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, island.Zone);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACounteredStateFiringCanTriggerAgain(int seats)
    {
        using var game = Table(seats);
        var source = PlaceFromPrint(game, "Dandân", NoIslands, "sacrifice this creature");
        game.Services.Triggers.EvaluateStateChangeTriggers();
        game.Services.Triggers.EvaluateStateChangeTriggers();
        var original = Assert.Single(game.Services.Triggers.QueuedSince(0));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        await ScenarioKit.Cast(game, game.Players[^1], "Stifle", "U", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task ACounteredTomeStillExilesItselfAndGainsLife()
    {
        using var game = Table(4);
        var tome = (Permanent)game.Place(game.Alice, "Mazemind Tome");
        tome.Counters.Add(CounterType.Page, 4);
        game.Services.Triggers.EvaluateStateChangeTriggers();
        var original = Assert.Single(game.Services.Triggers.QueuedSince(0));
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        await ScenarioKit.Cast(game, game.Players[^1], "Stifle", "U", original);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, tome.Zone);
        Assert.Equal(24, game.Alice.LifeTotal);
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task AProtectedSourceCannotKeepThePriorityLoopRunning()
    {
        using var game = Table(4);
        var source = PlaceFromPrint(game, "Dandân", NoIslands, "sacrifice this creature");
        game.Services.Effects.Register(Majik.Core.Effects.RuleEffects.CantBeSacrificed(source,
            Majik.Core.Targeting.Selector.Source));
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 12, stackDepthLimit: null);
        await game.BeginStepAsync(StepStateType.Upkeep);
        Assert.All(game.Players, player => Assert.True(player.HasLost));
    }

    [Theory]
    [InlineData(Targeted, "sacrifice it, then draw a card")]
    [InlineData(Targeted, "sacrifice it. You gain 2 life")]
    [InlineData(NoIslands, "sacrifice this creature and draw a card")]
    [InlineData(EndStep, "sacrifice it")]
    [InlineData(NoIslands, "you may sacrifice this creature")]
    [InlineData(NoIslands, "draw a card")]
    public void UnprovedWordsAreRefused(string head, string instruction) =>
        Assert.Null(TriggerProductGame.TryFrame(head, instruction));

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task ATargetedSourceThatBlinksOrChangesControllerStays(int seats, bool blink)
    {
        using var game = Table(seats);
        var source = PlaceFromPrint(game, "Phantasmal Bear", Targeted, "sacrifice it");
        var foe = game.Players[^1];
        var spell = SelfBecomesTargetEventGame.Hold(game, foe);
        Assert.True(await game.CastAsync(foe, spell, source));
        var firing = Assert.Single(game.Services.Triggers.QueuedSince(0));
        if (blink)
        {
            game.Leave(source, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Alice, source);
        }
        else source.ChangeController(foe);
        Assert.Same(game.Alice, firing.Controller);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
    }

    [Fact]
    public async Task TheAuraSacrificesItselfWhenAnOpponentsCreatureIsTargeted()
    {
        using var game = Table(4);
        var host = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var aura = (Permanent)game.Place(game.Alice, "Illusionary Armor");
        aura.AttachTo(host);
        var caster = game.Players[^1];
        var spell = SelfBecomesTargetEventGame.Hold(game, caster);
        Assert.True(await game.CastAsync(caster, spell, host));
        Assert.Same(game.Alice, Assert.IsType<TriggeredAbility>(
            Assert.Single(game.Services.Triggers.QueuedSince(0))).Controller);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, host.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, true, false)]
    [InlineData(4, false, true)]
    public async Task TheEndStepConditionIsCheckedAtTriggerAndResolution(int seats, bool alreadyControls, bool responds)
    {
        using var game = Table(seats);
        var source = game.Place(game.Alice, "Glimmervoid");
        if (alreadyControls) game.Place(game.Alice, "Ornithopter");
        if (responds)
        {
            var artifact = CardDefinition.Artifact("Fixture Flash Artifact", "{0}").WithKeyword("Flash").Build();
            var spell = game.Place(game.Alice, (Card)DefinitionBuild.Build(artifact, game.Alice), ZoneType.Hand);
            game.Script(game.Alice).QueuePriorityAt(StepStateType.End, _ => new PriorityAction.CastSpell(spell, []));
        }
        game.SetTurn(game.Players[^1]);
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        await game.BeginStepAsync(StepStateType.End);
        Assert.Equal(alreadyControls || responds ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
        Assert.Equal(alreadyControls || responds ? 0 : 1, sacrifices.Count);
    }

    [Theory]
    [InlineData(false, 61)]
    [InlineData(true, 93)]
    public async Task BothBotsUseTheHastyCreatureBeforeTheEndStep(bool client, int seed)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: Seat(), bob: Seat(), carol: Seat(), dave: Seat());
        var you = game.Alice;
        var ball = game.Place(you, "Ball Lightning", ZoneType.Hand);
        var dandan = game.Place(you, "Dandân", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();
        for (var i = 0; i < 3; i++) game.Place(you, "Mountain");
        for (var i = 0; i < 2; i++) game.Place(you, "Adarkar Wastes");
        game.SetAgent(you, Bot(you, client, seed));
        using var limit = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);
        await game.RunTurnAsync(you);
        Assert.Contains(attacks, attack => attack.Attacker == ball);
        Assert.Equal(ZoneType.Graveyard, ball.Zone);
        Assert.Equal(ZoneType.Hand, dandan.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsCanUseAPumpSpellToRemoveAnOpponentsPhantasm(bool client)
    {
        using var game = Table(4);
        var mine = game.Place(game.Alice, "Phantasmal Bear");
        var theirs = game.Place(game.Players[^1], "Phantasmal Bear");
        var trick = game.Place(game.Alice, "Giant Growth", ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, client, seed: 71));
        game.AddMana(game.Alice, "G");
        Assert.True(await game.CastAsync(game.Alice, trick));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsLeaveEquipmentUnattachedWhenItWouldKillTheirPhantasm(bool client)
    {
        using var game = Table(4);
        var bear = game.Place(game.Alice, "Phantasmal Bear");
        var equipment = (Permanent)game.Place(game.Alice, "Short Sword");
        game.SetAgent(game.Alice, Bot(game.Alice, client, seed: 78));
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        game.AddMana(game.Alice, "1");
        await game.ResolveAsync();
        Assert.Null(equipment.AttachedTo);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
    }

    [Fact]
    public async Task ASpellOnlyTriggerIgnoresEquipAndStillSacrificesWhenASpellTargetsIt()
    {
        using var game = Table(4);
        var guardian = game.Place(game.Alice, "Labyrinth Guardian");
        var equipment = (Permanent)game.Place(game.Alice, "Short Sword");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(equipment.Abilities.OfType<IActivatedAbility>()), guardian));
        await game.ResolveAsync();
        Assert.Same(guardian, equipment.AttachedTo);
        Assert.Equal(ZoneType.Battlefield, guardian.Zone);

        var spell = SelfBecomesTargetEventGame.Hold(game, game.Bob);
        Assert.True(await game.CastAsync(game.Bob, spell, guardian));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, guardian.Zone);
    }

    [Theory]
    [InlineData("Arc Runner", 23)]
    [InlineData("Dandân", 31)]
    [InlineData("Frost Walker", 48)]
    public async Task NewCardsResolveTheirStateOrEventInASeededFourSeatBotGame(string name, int seed)
    {
        var seat = new TestSeat(Deck: ["Wastes"], Life: 8);
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, Bot(player, client: (seed + i) % 2 != 0, seed + i));
        }
        var source = game.Place(game.Alice, name);
        if (name == "Frost Walker")
        {
            for (var i = 0; i < 3; i++) game.Place(game.Bob, "Swamp");
            game.Place(game.Bob, "Murder", ZoneType.Hand);
        }
        var attacks = game.Record<CreatureAttacksEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        using var faults = EngineDiagnostics.Collect();

        var result = await game.PlayOnAsync(game.Alice, turn: 3, lastTurn: 14).WaitAsync(HangGuard.Bound);

        Assert.Empty(faults.Faults);
        Assert.Contains(sacrifices, sacrifice => sacrifice.SacrificedCard == source);
        if (name == "Arc Runner") Assert.Contains(attacks, attack => attack.Attacker == source);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }

    [Theory]
    [InlineData(false, "Murder", "1BB")]
    [InlineData(true, "Murder", "1BB")]
    [InlineData(false, "Lightning Bolt", "R")]
    [InlineData(true, "Lightning Bolt", "R")]
    [InlineData(false, "Giant Growth", "G")]
    [InlineData(true, "Giant Growth", "G")]
    public async Task BotsCompareFragileTargetsWithTheSpellsUsualTargets(bool client, string name, string mana)
    {
        using var game = new TestGame(bob: new TestSeat(Life: 3));
        var fragile = game.Place(game.Bob, "Phantasmal Bear");
        var large = game.Place(game.Bob, "Colossal Dreadmaw");
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetAgent(game.Alice, Bot(game.Alice, client, seed: 77));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, fragile.Zone);
        if (name == "Murder") Assert.Equal(ZoneType.Graveyard, large.Zone);
        else if (name == "Lightning Bolt") Assert.True(game.Bob.HasLost);
        else Assert.Equal(5, ally.GetEffectivePower());
    }

    [Theory]
    [InlineData(false, "City of Traitors")]
    [InlineData(true, "City of Traitors")]
    [InlineData(false, "Glimmervoid")]
    [InlineData(true, "Glimmervoid")]
    [InlineData(false, "Thran Quarry")]
    [InlineData(true, "Thran Quarry")]
    public async Task BotsHoldTransientLandForAUseAndPlayItWhenItHasOne(bool client, string name)
    {
        TestSeat Seat() => new(Deck: ["Wastes", "Wastes", "Wastes"]);
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var you = game.Alice;
        var replaces = name == "City of Traitors";
        var city = replaces ? game.Place(you, name) : null;
        var land = game.Place(you, replaces ? "Mountain" : name, ZoneType.Hand);
        game.SetAgent(you, Bot(you, client, seed: 82));

        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Hand, land.Zone);
        if (city is not null) Assert.Equal(ZoneType.Battlefield, city.Zone);

        var spell = game.Place(you, replaces ? "Raging Goblin" : "Llanowar Elves", ZoneType.Hand);
        await game.RunTurnAsync(you, turn: 3);
        Assert.Equal(ZoneType.Battlefield, spell.Zone);
        Assert.Equal(name == "Glimmervoid" ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        if (city is not null) Assert.Equal(ZoneType.Graveyard, city.Zone);
    }

    [Theory]
    [InlineData(false, "Glimmervoid", "Ornithopter")]
    [InlineData(true, "Glimmervoid", "Ornithopter")]
    [InlineData(false, "Thran Quarry", "Grizzly Bears")]
    [InlineData(true, "Thran Quarry", "Grizzly Bears")]
    public async Task BotsPlayLandThatTheBoardKeepsThroughTheEndStep(bool client, string name, string support)
    {
        TestSeat Seat() => new(Deck: ["Wastes", "Wastes"]);
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var you = game.Alice;
        var land = game.Place(you, name, ZoneType.Hand);
        game.Place(you, support);
        game.SetAgent(you, Bot(you, client, seed: 82));
        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Battlefield, land.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsAttackWithABouncingHastyCreatureAndHoldItAfterCombat(bool client)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var you = game.Alice;
        var source = game.Place(you, "Viashino Sandstalker", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();
        for (var i = 0; i < 3; i++) game.Place(you, "Mountain");
        game.SetAgent(you, Bot(you, client, seed: 87));

        game.SetTurn(you, StepStateType.PostCombatMain);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Hand, source.Zone);
        await game.RunTurnAsync(you);
        Assert.Contains(attacks, attack => attack.Attacker == source);
        Assert.Equal(ZoneType.Hand, source.Zone);
    }

    [Theory]
    [InlineData("Hellspark Elemental", "1R", false)]
    [InlineData("Hellspark Elemental", "1R", true)]
    [InlineData("Hell's Thunder", "1RR", false)]
    [InlineData("Hell's Thunder", "4R", true)]
    public async Task UnearthChangesWhereTheEndStepSacrificeGoes(string name, string mana, bool unearth)
    {
        using var game = Table(4);
        var you = game.Alice;
        var source = game.Place(you, name, unearth ? ZoneType.Graveyard : ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, mana);
        if (unearth)
            Assert.True(await game.ActivateAsync(you, Assert.Single(source.Abilities.OfType<IActivatedAbility>())));
        else
            Assert.True(await game.CastAsync(you, source));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        var moves = game.Record<CardMovedEvent>();
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var firings = game.Record<StackObjectAddedEvent>();
        if (unearth)
            game.Script(you).QueueTriggerOrder(items => items.OrderBy(ability => ability is TriggeredAbility
                { Definition.Effect: EffectDef.SacrificeSource }).ToArray());

        await game.BeginStepAsync(StepStateType.End);

        var destination = unearth ? ZoneType.Exile : ZoneType.Graveyard;
        Assert.Equal(unearth ? 2 : 1, firings.Count(added =>
            added.StackObject is TriggeredAbility trigger && trigger.Source == source));
        Assert.Equal(destination, source.Zone);
        Assert.Equal(destination, Assert.Single(moves, move => move.Card == source && move.FromZone == ZoneType.Battlefield).ToZone);
        Assert.Single(sacrifices, sacrifice => sacrifice.SacrificedCard == source);
    }

    [Fact]
    public async Task TheLossOfATemporaryArtifactPutsTheStateTriggerOnTheStackInCleanup()
    {
        var seat = new TestSeat(Deck: ["Wastes", "Wastes"]);
        using var game = new TestGame(seat, seat, seat, dave: seat);
        var bears = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(TypeEffects.AddType(bears, CardType.Artifact, untilEndOfTurn: true));
        var dragon = game.Place(game.Alice, "Covetous Dragon");
        Assert.Empty(game.Services.Triggers.QueuedSince(0));
        var steps = new List<StepStateType?>();
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (added.StackObject is TriggeredAbility trigger && trigger.Source == dragon)
                steps.Add(game.Context().CurrentPhase);
        });
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(StepStateType.Cleanup, Assert.Single(steps));
        Assert.Equal(ZoneType.Graveyard, dragon.Zone);
    }

    [Fact]
    public async Task TheControllerOfAnEndOfCombatTriggerCannotSacrificeAStolenSource()
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: Seat(), bob: Seat());
        var source = (Permanent)game.Place(game.Alice, "Fog Elemental");
        var sacrifices = game.Record<PermanentSacrificedEvent>();
        var firings = game.Record<StackObjectAddedEvent>();
        source.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            source.ChangeController(game.Bob);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Contains(firings, added => added.StackObject is DelayedTriggeredAbility trigger
            && trigger.Source == source && trigger.Controller == game.Alice);
        Assert.Same(game.Bob, source.Controller);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Empty(sacrifices);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task BotsAccountForSacrificeBeforeCommittingACast(bool client, bool worthwhile)
    {
        await Play("Stenchskipper", "3B", worthwhile ? "Raging Goblin" : null);
        await Play("Reclusive Wight", "3B", worthwhile ? null : "Ornithopter");
        await Play(worthwhile ? "Murder" : "Opt", worthwhile ? "1BB" : "U",
            "Illusory Demon", worthwhile ? "Colossal Dreadmaw" : null);
        await Play(worthwhile ? "Colossal Dreadmaw" : "Grizzly Bears", worthwhile ? "4GG" : "1G", "Endangered Armodon");
        await Play("Fixture Dwarf", worthwhile ? "4R" : "R", "Goblins of the Flarg");

        async Task Play(string name, string mana, string? friendly, string? enemy = null)
        {
            using var game = new TestGame(alice: new TestSeat(Deck: ScenarioKit.Library));
            var you = game.Alice;
            var ours = friendly is null ? null : game.Place(you, friendly);
            var theirs = enemy is null ? null : game.Place(game.Bob, enemy);
            var card = name == "Fixture Dwarf"
                ? game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Creature(name, worthwhile ? "{4}{R}" : "{R}",
                    worthwhile ? 4 : 1, worthwhile ? 4 : 1)
                    .WithSubtype(CardSubtype.Dwarf).Build(), you), ZoneType.Hand)
                : game.Place(you, name, ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, mana);
            game.SetAgent(you, Bot(you, client, seed: 84));
            await game.ResolveAsync();
            Assert.True(worthwhile ? card.Zone != ZoneType.Hand : card.Zone == ZoneType.Hand,
                $"{name} ended in {card.Zone}");
            if (theirs is not null) Assert.Equal(ZoneType.Graveyard, theirs.Zone);
            if (ours is not null && worthwhile && (theirs is not null || name == "Fixture Dwarf"))
                Assert.Equal(ZoneType.Graveyard, ours.Zone);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsBuildPastCityOfTraitorsToReachSixMana(bool client)
    {
        var deck = Enumerable.Repeat("Forest", 24).Concat(Enumerable.Repeat("Colossal Dreadmaw", 8)).ToArray();
        using var game = new TestGame(alice: new TestSeat(Deck: deck), bob: new TestSeat(Deck: deck));
        var you = game.Alice;
        var city = game.Place(you, "City of Traitors");
        for (var i = 0; i < 2; i++) game.Place(you, "Forest");
        for (var i = 0; i < 3; i++) game.Place(you, "Forest", ZoneType.Hand);
        var big = game.Place(you, "Colossal Dreadmaw", ZoneType.Hand);
        game.SetAgent(you, Bot(you, client, seed: 82));
        for (var turn = 2; turn <= 7 && big.Zone == ZoneType.Hand; turn++)
        {
            await game.RunTurnAsync(you, turn: turn * 2);
            await game.RunTurnAsync(game.Bob, turn: turn * 2 + 1);
        }
        Assert.Equal(ZoneType.Graveyard, city.Zone);
        Assert.Equal(ZoneType.Battlefield, big.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AResponseToTheBotsSpellStillTargetsAsAnAbility(bool client)
    {
        using var game = Table(2);
        var you = game.Alice;
        var guardian = game.Place(game.Bob, "Labyrinth Guardian");
        var pending = SelfBecomesTargetEventGame.Hold(game, you);
        Assert.True(await game.CastAsync(you, pending, game.Bob));
        var pinger = game.Place(you, "Prodigal Pyromancer");
        var bot = Bot(you, client, seed: 90);
        var ability = Assert.Single(pinger.Abilities.OfType<ActivatedAbility>());
        var context = game.Context(you);
        var request = TargetCollection.PreviewActivation(Assert.Single(ability.TargetRequests), context, you, pinger, null, 0);
        Assert.False(request.SourceIsSpell);
        Assert.False(OwnSourceSacrificeTargets.Removes(context, request, guardian, TargetEffect.OfRequest(context, you, request),
            new(context, request)));

        game.SetAgent(you, bot);
        Assert.True(await game.ActivateAsync(you, ability));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, guardian.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) =>
        client ? Majik.Bot.BotSeat.Create(player, "Default", seed, "heuristic")
            : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe());

    private static TestGame Table(int seats) => seats == 2 ? new() : new(carol: new(), dave: new());

    private static Permanent PlaceFromPrint(TestGame game, string name, string head, string instruction)
    {
        var printed = EmbeddedCardRepository.Shared.GetByName(name);
        Assert.NotNull(printed);
        var line = $"{head}, {instruction}.";
        Assert.Contains(line, printed.OracleText);
        var frame = TriggerProductGame.Frame(head, instruction);
        var definition = CardDefinition.Creature("Fixture Source", "", 2, 4).WithAbility(frame).Build();
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
    }
}

using FluentAssertions;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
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
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TurnHexproofInAGameTests
{
    private const string Raider = "K'Vort-Class Raider";
    private const string RaiderLine = "During your turn, this Spacecraft and creatures you control have hexproof.";
    private const string Host = StaticBonusLinesInAGameTests.Host;

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [ProvesFamily(StaticBonusProofTests.F, Scenario.ThreeSeats, Partition = StaticBonusFamily.TurnHexproof)]
    public void UnstationedSpacecraftAndItsCreaturesHaveHexproofOnlyOnItsControllersTurn(int seats)
    {
        using var game = NewGame(seats);
        var raider = BuildSource(game, game.Alice, Raider, RaiderLine);
        var ally = (Permanent)game.Place(game.Alice, Host);
        var enemy = (Permanent)game.Place(game.Bob, Host);

        game.SetTurn(game.Alice);
        HasHexproof(raider, true);
        HasHexproof(ally, true);
        HasHexproof(enemy, false);
        using (game.Game.EnterScope())
        {
            foreach (var target in new[] { raider, ally })
            {
                Targetability.CanTarget(target, game.Bob, null).Should().BeFalse();
                Targetability.CanTarget(target, game.Alice, null).Should().BeTrue();
            }
            Targetability.CanTarget(game.Alice, game.Bob, null).Should().BeTrue();
        }
        game.SetTurn(game.Bob);
        HasHexproof(raider, false);
        HasHexproof(ally, false);
        if (seats > 2)
        {
            game.SetTurn(game.Carol);
            HasHexproof(raider, false);
        }
        game.SetTurn(game.Alice);
        HasHexproof(raider, true);
    }

    [Fact]
    public void AGrantOnYourTurnReadsTheOtherHistoricCreatures()
    {
        using var game = NewGame(2);
        const string line = "During your turn, other historic creatures you control have hexproof.";
        var row = new CardEntity { Name = "Historic protector", TypeLine = "Creature", Layout = "normal", OracleText = line };
        var source = BuildSource(game, game.Alice, row, line);
        var legend = (Permanent)game.Place(game.Alice, "Isamaru, Hound of Konda");
        var ordinary = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirArtifact = (Permanent)game.Place(game.Bob, "Ornithopter");
        var artifact = TypeEffects.AddType(ordinary, CardType.Artifact);

        game.SetTurn(game.Alice);
        HasHexproof(legend, true);
        HasHexproof(ordinary, false);
        HasHexproof(theirArtifact, false);
        game.Services.Effects.Register(artifact);
        HasHexproof(ordinary, true);
        game.Services.Effects.Register(TypeEffects.AddType(source, CardType.Artifact));
        HasHexproof(source, false);
        game.SetTurn(game.Bob);
        HasHexproof(legend, false);
        HasHexproof(ordinary, false);
    }

    [Fact]
    public void AControlledCreatureGroupAndAControlledSpacecraftGroupPickDifferentPermanents()
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        var yours = PutShip(game.Alice);
        var theirs = PutShip(game.Bob);
        var creature = (Permanent)game.Place(game.Alice, Host);
        var hemmer = BuildSource(game, game.Alice, "Hemmer, Fixing What Is Broken",
            "During your turn, Spacecraft you control have hexproof.");
        HasHexproof(yours, true);
        HasHexproof(theirs, false);
        HasHexproof(creature, false);
        HasHexproof(hemmer, false);

        game.Leave(hemmer, ZoneType.Exile);
        BuildSource(game, game.Alice, "Bedrock Tortoise", "During your turn, creatures you control have hexproof.");
        HasHexproof(yours, false);
        HasHexproof(theirs, false);
        HasHexproof(creature, true);

        Permanent PutShip(Player player) => game.Place(player, (Permanent)DefinitionBuild.Build(
            CardDefinition.Artifact("Fixture Spacecraft", "{1}").WithSubtypes(CardSubtype.Spacecraft).Build(), player));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(StaticBonusProofTests.F, Scenario.ControlChange, Partition = StaticBonusFamily.TurnHexproof)]
    [ProvesFamily(StaticBonusProofTests.F, Scenario.Copy, Partition = StaticBonusFamily.TurnHexproof)]
    public void CopyChangesControllerAndAnAnimatedAllyJoinsItsGroup(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Bob);
        var original = BuildSource(game, game.Alice, Raider, RaiderLine);
        var machine = (Permanent)game.Place(game.Bob, "Mox Sapphire");
        var ally = (Permanent)game.Place(game.Alice, Host);
        var copy = TokenFactory.CreateCopies(original, game.Bob, 1, game.Services.Zones).Single();
        HasHexproof(original, false);
        HasHexproof(copy, true);
        HasHexproof(machine, false);

        var animation = TypeEffects.AddType(machine, CardType.Creature);
        game.Services.Effects.Register(animation);
        HasHexproof(machine, true);
        game.Services.Effects.Unregister(animation);
        HasHexproof(machine, false);

        game.Services.Effects.Register(ControlEffects.Gain(copy, game.Alice));
        HasHexproof(copy, false);
        game.SetTurn(game.Alice);
        game.Leave(original, ZoneType.Exile);
        HasHexproof(copy, true);
        HasHexproof(ally, true);
        game.Leave(ally, ZoneType.Exile);
        HasHexproof(ally, false);
        game.Services.Zones.MoveCard(ally, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        HasHexproof(ally, true);
        game.Leave(copy, ZoneType.Exile);
        HasHexproof(ally, false);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(StaticBonusProofTests.F, Scenario.LastKnownInformation, Partition = StaticBonusFamily.TurnHexproof)]
    public async Task ATargetChosenBeforeTheGrantIsRecheckedAtResolution(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, Host);
        await ScenarioKit.Cast(game, game.Bob, "Lightning Bolt", "R", ally);
        var source = BuildSource(game, game.Alice, Raider, RaiderLine);

        var copy = GameStateCloner.Clone(game.Players, game.Services.Stack);
        var branch = GameStateCloner.Clone(copy.Players, copy.Stack);
        copy.StackCopyIssues.Should().BeEmpty();
        branch.StackCopyIssues.Should().BeEmpty();
        using (var scope = branch.Players[0].Game!.EnterScope())
        {
            var services = branch.Players[0].Game!.Services;
            var ship = branch.CardMap[source.InstanceId];
            services.Zones.MoveCard(ship, ZoneType.Battlefield, ZoneType.Exile, branch.Players[0]);
            ((Spell)branch.Stack!.Top!).IsTargetLegal(0).Should().BeTrue();
        }
        using (copy.Players[0].Game!.EnterScope())
            ((Spell)copy.Stack!.Top!).IsTargetLegal(0).Should().BeFalse();

        await game.ResolveAsync();

        ally.MarkedDamage.Should().Be(0, "CR 608.2b rechecks the target with hexproof applied");
    }

    [Fact]
    public async Task AnExtraTurnKeepsTheGrantAndDepartureEndsIt()
    {
        using var game = NewGame(4);
        game.SetTurn(game.Alice);
        var source = BuildSource(game, game.Alice, Raider, RaiderLine);
        var ally = (Permanent)game.Place(game.Alice, Host);
        var extraTurn = new List<bool>();
        game.Services.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            if (e.TurnNumber == 2 && e.Player == game.Alice) extraTurn.Add(ally.HasEffectiveKeyword("Hexproof"));
        });
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 2);
        extraTurn.Should().Equal(true);

        var survivor = (Permanent)game.Place(game.Bob, Host);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        game.SetTurn(game.Bob);
        HasHexproof(survivor, true);
        var departing = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await departing.WaitAsync(HangGuard.Bound);
        source.Zone.Should().Be(ZoneType.None);
        HasHexproof(survivor, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotHoldsRemovalUntilTheCreatureCanBeTargeted(bool clientBot)
    {
        using var game = NewGame(2);
        var foe = (Permanent)game.Place(game.Alice, Host);
        BuildSource(game, game.Alice, Raider, RaiderLine);
        var removal = game.Place(game.Bob, "Doom Blade", ZoneType.Hand);
        game.Place(game.Bob, "Swamp");
        game.Place(game.Bob, "Wastes");
        IPlayerAgent bot = clientBot
            ? new BotPlayerAgent(game.Bob, new BotConfig(ArchetypeName: "Midrange", Strategy: "heuristic"))
            : new HeuristicBotAgent();
        game.SetAgent(game.Bob, bot);

        game.SetTurn(game.Alice, StepStateType.End);
        (await bot.ChoosePriorityActionAsync(game.Context(game.Bob))).Should().BeOfType<PriorityAction.PassAction>();
        removal.Zone.Should().Be(ZoneType.Hand);
        foe.Zone.Should().Be(ZoneType.Battlefield);
        game.SetTurn(game.Bob, turn: 2);
        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Bob));
        action.Should().BeOfType<PriorityAction.CastSpell>();
        (await game.ActAsync(game.Bob, action)).Should().BeTrue();
        await game.ResolveAsync();
        foe.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovingTheStaticAbilityStopsItsGrantAtEitherTimestamp(bool removalFirst)
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, Host);
        ContinuousEffect? silence = null;
        if (removalFirst) silence = Silence(game, ObjectFilter.Is(CardSubtype.Spacecraft));
        var raider = BuildSource(game, game.Alice, Raider, RaiderLine);
        if (!removalFirst) silence = Silence(game, ObjectFilter.Is(CardSubtype.Spacecraft));
        HasHexproof(raider, false);
        HasHexproof(ally, false);

        game.Services.Effects.Unregister(silence!);
        HasHexproof(raider, true);
        HasHexproof(ally, true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AGroupMemberThatLosesAllAbilitiesKeepsOnlyALaterGrant(bool removalFirst)
    {
        using var game = NewGame(2);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        if (removalFirst) Silence(game, ObjectFilter.Is(CardSubtype.Giant));
        BuildSource(game, game.Alice, Raider, RaiderLine);
        if (!removalFirst) Silence(game, ObjectFilter.Is(CardSubtype.Giant));

        HasHexproof(ally, removalFirst);
    }

    // CR 613.7a: a static ability's effect has its source's timestamp, so the source's entry orders the two.
    private static ContinuousEffect Silence(TestGame game, ObjectFilter affected)
    {
        var silencer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var silence = AbilityEffects.PermanentsLoseAll(silencer, affected);
        game.Services.Effects.Register(silence);
        return silence;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Raider, 3)]
    public async Task TheRaiderStationsIntoAnAttackingFiveThreeWithFlyingAndMenace(int seats)
    {
        using var game = NewGame(seats);
        game.SetTurn(game.Alice);
        var ship = (Permanent)game.Place(game.Alice, Raider, ZoneType.Hand);
        game.AddMana(game.Alice, "4");
        (await game.CastAsync(game.Alice, ship)).Should().BeTrue();
        await game.ResolveAsync();

        var pilot = (Permanent)game.Place(game.Alice, "Hill Giant");
        var station = ship.Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.Definition is ActivatedAbilityDef frame && Station.Is(frame));
        (await game.ActivateAsync(game.Alice, station)).Should().BeTrue();
        await game.ResolveAsync();
        pilot.IsTapped.Should().BeTrue();
        ship.Counters.Count(CounterType.Charge).Should().Be(3);
        ship.IsEffectivelyCreature().Should().BeFalse();
        StaticBonusProof.Keywords(ship).Should().Equal("hexproof", "station");

        var secondPilot = (Permanent)game.Enter(game.Alice, "Llanowar Elves");
        (await game.ActivateAsync(game.Alice, station)).Should().BeTrue();
        await game.ResolveAsync();
        secondPilot.IsTapped.Should().BeTrue();
        ship.Counters.Count(CounterType.Charge).Should().Be(4);
        ship.IsEffectivelyCreature().Should().BeTrue();
        ship.HasSummoningSickness.Should().BeTrue();
        using (game.Game.EnterScope())
            BlockLegality.CanAttack(ship, out _, game.Services.Effects).Should().BeTrue("haste lets it attack this turn");
        StaticBonusProof.Stats(ship).Should().Be((5, 3));
        StaticBonusProof.Keywords(ship).Should().Equal("flying", "haste", "hexproof", "menace", "station");
        game.Services.Effects.CountKeywordInstances(ship, "Hexproof").Should().Be(1);

        var ground = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var flyer = (Permanent)game.Place(game.Bob, "Suntail Hawk");
        var flying = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [ship], (ground, ship), (flyer, ship));
        flying.AcknowledgeFlyingRefusal(game.Bob, ground.Name, ship.Name);
        flying.Attacked(ship).Should().BeTrue();
        flying.Blocked(ground, ship).Should().BeFalse();
        flying.DealtBy(ship, game.Bob).Should().Be(5);

        var menace = await CombatKeywordLinesInAGameTests.Fight(game, game.Alice, [ship], (flyer, ship));
        menace.Refused.Should().ContainSingle().Which.Should().Contain("or more creatures");
        menace.AcknowledgeRefusal<Majik.Core.Decisions.DeclareBlockers>(game.Bob,
            $"{ship.Name} can't be blocked except by 2 or more creatures (CR 509.1b).");
        menace.DealtBy(ship, game.Bob).Should().Be(5);
    }

    private static TestGame NewGame(int seats) => new(
        alice: new(Deck: ScenarioKit.Library),
        bob: new(Deck: ScenarioKit.Library),
        carol: seats >= 3 ? new(Deck: ScenarioKit.Library) : null,
        dave: seats >= 4 ? new(Deck: ScenarioKit.Library) : null);

    private static Permanent BuildSource(TestGame game, Player player, string name, string line) =>
        BuildSource(game, player, EmbeddedCardRepository.Shared.GetByName(name)!, line);

    private static Permanent BuildSource(TestGame game, Player player, CardEntity row, string line)
    {
        var family = new StaticBonusFamily();
        var reading = family.Read(row, line);
        reading.Should().NotBeNull();
        var definition = LineText.IsA(row, "Creature")
            ? CardDefinition.Creature(row.Name, "{1}", 3, 5)
            : CardDefinition.Artifact(row.Name, "{1}").WithSubtypes(CardSubtype.Spacecraft);
        foreach (var ability in family.Define(reading!)!) definition.WithAbility(ability);
        return game.Place(player, (Permanent)DefinitionBuild.Build(definition.Build(), player));
    }

    private static void HasHexproof(Permanent permanent, bool expected) =>
        StaticBonusProof.Keywords(permanent).Contains("hexproof").Should().Be(expected, permanent.Name);
}

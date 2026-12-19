using FluentAssertions;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GroupKeywordGrantsInAGameTests
{
    private const string Ascendancy = "Temur Ascendancy";
    private const string Onslaught = "Berserkers' Onslaught";
    private const string Uprising = "Garruk's Uprising";
    private const string Bears = "Grizzly Bears";

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates(Ascendancy, 1)]
    public async Task ANewCreatureCanAttackWhileAscendancyGrantsHaste(int seats, bool keepSource)
    {
        using var game = Table(seats);
        var source = await ScenarioKit.Cast(game, game.Alice, Ascendancy, "{G}{U}{R}");
        await game.ResolveAsync();
        var bear = (Permanent)await ScenarioKit.Cast(game, game.Alice, Bears, "{1}{G}");
        await game.ResolveAsync();
        bear.HasSummoningSickness.Should().BeTrue();
        if (!keepSource) ScenarioKit.Leave(game, source);
        var offered = false;
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            offered = eligible.Contains(bear);
            return offered ? new CombatPlan([new AttackerDeclaration(bear, game.Bob)]) : CombatPlan.None;
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        offered.Should().Be(keepSource);
        game.Bob.LifeTotal.Should().Be(keepSource ? 18 : 20);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates(Ascendancy, 2)]
    public async Task AscendancyChecksEffectivePowerOnEntryAndOffersTheDrawOnResolution(int seats, bool takeDraw)
    {
        using var game = Table(seats);
        game.Place(game.Alice, Ascendancy);
        var anthem = PowerBonus(game);

        game.Enter(game.Bob, "Craw Wurm");
        game.Enter(game.Alice, Bears);
        game.Enter(game.Alice, "Forest");
        game.Services.Triggers.PendingCount.Should().Be(0);
        var giant = (Permanent)game.Enter(game.Alice, "Hill Giant");
        giant.GetEffectivePower().Should().Be(4);
        game.Services.Triggers.PendingCount.Should().Be(1);
        var script = game.Script(game.Alice);
        script.YesNoAsked.Should().BeEmpty();
        ScenarioKit.Leave(game, anthem);
        giant.GetEffectivePower().Should().Be(3);
        script.QueueYesNo(takeDraw);

        await game.ResolveAsync();

        script.YesNoAsked.Should().Equal($"{Ascendancy}: draw a card?");
        game.Alice.Zones.Hand.Count.Should().Be(takeDraw ? 1 : 0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Uprising, 3)]
    public async Task UprisingDrawsWhenACreatureOfTheRequiredEffectivePowerEnters(int seats)
    {
        using var game = Table(seats);
        game.Place(game.Alice, Uprising);
        var anthem = PowerBonus(game);
        game.Enter(game.Bob, "Craw Wurm");
        game.Enter(game.Alice, Bears);
        game.Enter(game.Alice, "Forest");
        game.Services.Triggers.PendingCount.Should().Be(0);

        var giant = (Permanent)game.Enter(game.Alice, "Hill Giant");
        giant.GetEffectivePower().Should().Be(4);
        game.Services.Triggers.PendingCount.Should().Be(1);
        ScenarioKit.Leave(game, anthem);
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(1);
        game.Bob.Zones.Hand.Count.Should().Be(0);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [Validates(Onslaught, 1)]
    public async Task OnslaughtGrantsDoubleStrikeDuringCombatAndReplaysBothSteps(int seats, bool removeBetweenHits)
    {
        LiveTable Position()
        {
            var mine = new Seat(Battlefield: [Onslaught, Bears, Bears]);
            var defending = removeBetweenHits
                ? new Seat(Hand: ["Disenchant"], Battlefield: ["Plains", "Plains"])
                : new Seat();
            var position = seats == 2 ? LiveTable.Create(mine, defending) : LiveTable.Create(mine, defending, new(), new());
            position.KeepOpeningHands = true;
            return position;
        }

        var table = Position();
        using var facade = table.Facade;
        var source = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Onslaught);
        var creatures = table.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
        var attacker = creatures[0];
        var stays = creatures[1];
        table.Attack.Add(attacker.InstanceId);
        table.PreferTargets.Add(source.InstanceId);
        var damage = new List<(bool First, int Amount)>();
        facade.EventBus.Subscribe<CombatDamageDealtEvent>(e => damage.Add((e.IsFirstStrike, e.Amount)));
        GameSnapshot? saved = null;
        var checkedFork = false;
        var removal = removeBetweenHits ? table.In(table.Bob, ZoneType.Hand, "Disenchant") : null;

        attacker.HasEffectiveKeyword("Double strike").Should().BeFalse();
        await table.RunAsync(_ =>
        {
            if (table.AliceTurn && damage.Count == 1 && !checkedFork)
            {
                attacker.HasEffectiveKeyword("Double strike").Should().BeTrue();
                stays.HasEffectiveKeyword("Double strike").Should().BeFalse();
                var fork = SandboxGame.From(facade.Seats, new GameRandom(15), _ => new ScriptedAgent { PlainAnswers = true },
                    facade.LiveStack, facade.Game.Services.TurnState, facade.Game.Services.Cards);
                var forkAttacker = (Permanent)fork.State.CopyOf(attacker);
                var forkSource = (Permanent)fork.State.CopyOf(source);
                using (fork.Driver.Open())
                {
                    forkAttacker.HasEffectiveKeyword("Double strike").Should().BeTrue();
                    fork.Game.Services.Zones.MoveCard(forkSource, ZoneType.Battlefield, ZoneType.Exile);
                    forkAttacker.HasEffectiveKeyword("Double strike").Should().BeFalse();
                }
                attacker.HasEffectiveKeyword("Double strike").Should().BeTrue();
                checkedFork = true;
            }
            if (table.AliceTurn && facade.CurrentPhase == StepStateType.PostCombatMain) saved ??= facade.SaveSnapshot();
            return null;
        }, _ => removal is { Zone: ZoneType.Hand } && damage.Count == 1 ? LiveTable.Cast(removal) : null, maxTurns: 1);

        table.Problems.Should().BeEmpty();
        checkedFork.Should().BeTrue();
        damage.Should().Equal(removeBetweenHits ? [(true, 2)] : [(true, 2), (false, 2)]);
        attacker.HasEffectiveKeyword("Double strike").Should().BeFalse();

        var replayDamage = new List<(bool First, int Amount)>();
        Assert.NotNull(saved);
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            f => f.EventBus.Subscribe<CombatDamageDealtEvent>(e => replayDamage.Add((e.IsFirstStrike, e.Amount))));
        replayDamage.Should().Equal(damage);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task ATransferredOrCopiedOnslaughtGrantsDoubleStrikeInItsNewControllersCombat(int seats, bool copy)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Players.Last(), Onslaught);
        var attacker = (Permanent)game.Place(game.Alice, Bears);
        attacker.ClearSummoningSickness();
        Permanent grant;
        if (copy) grant = TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones).Single();
        else
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Alice));
            grant = source;
        }
        grant.Controller.Should().BeSameAs(game.Alice);
        attacker.HasEffectiveKeyword("Double strike").Should().BeFalse();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        damage.Select(hit => (hit.IsFirstStrike, hit.Amount)).Should().Equal([(true, 2), (false, 2)]);
        attacker.HasEffectiveKeyword("Double strike").Should().BeFalse();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionAcceptsAndCastsBothCards(int seats)
    {
        CardPlayability.RefusedIn([Ascendancy, Onslaught], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        CardPlayability.RefusedIn([Uprising], EmbeddedCardRepository.Shared, seats).Should().ContainSingle()
            .Which.Summary.Should().Be("Not yet proved in a game");
        CardRecords.All[Uprising].Lines.Where(line => !line.IsProved).Select(line => line.Line).Should().Equal(1);
        using var game = Table(seats, playersGame: true);
        var haste = await ScenarioKit.Cast(game, game.Alice, Ascendancy, "{G}{U}{R}");
        await game.ResolveAsync();
        var doubleStrike = await ScenarioKit.Cast(game, game.Alice, Onslaught, "{3}{R}{R}");
        await game.ResolveAsync();
        haste.Zone.Should().Be(ZoneType.Battlefield);
        doubleStrike.Zone.Should().Be(ZoneType.Battlefield);
    }

    private static Permanent PowerBonus(TestGame game)
    {
        var bonus = CardDefinition.Enchantment("Fixture Anthem", "{1}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(
                Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl),
                new LayerPart.PtModify(PtFormula.Of(1, 0)))))
            .Build();
        return game.Place(game.Alice, (Permanent)DefinitionBuild.Build(bonus, game.Alice));
    }

    private static TestGame Table(int seats, bool playersGame = false) => new(alice: new(Deck: ScenarioKit.Library),
        bob: new(Deck: ScenarioKit.Library), carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null,
        playersGame: playersGame);
}

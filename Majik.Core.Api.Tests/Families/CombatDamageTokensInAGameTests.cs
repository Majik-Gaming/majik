using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
public sealed partial class CombatDamageTokensInAGameTests
{
    private const string Family = "line.triggered";
    private const string Partition = CombatDamageTokensPartition.Name;
    private const string Bandit = "Prosperous Bandit";
    private const string AntMan = "Ant-Man, Elusive Avenger";

    public static TheoryData<LineReading> Readings() => TriggeredPartitionGame.Readings(Partition);

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task EachReadingCreatesItsPrintedTokens(LineReading reading)
    {
        var runner = ProofRunner.For(new TriggeredLineProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
        foreach (var mutant in runner.Mutations(reading))
            Assert.True(await runner.Kills(reading, mutant));
    }

    [Fact]
    public Task ProsperousBanditCreatesTappedTreasures() => PlayPrintedLine(Bandit, damage: 2, tapped: true, firstStrike: true);

    [Fact]
    public Task AntManCreatesUntappedTreasures() => PlayPrintedLine(AntMan, damage: 1, tapped: false, firstStrike: false);

    private static async Task PlayPrintedLine(string name, int damage, bool tapped, bool firstStrike)
    {
        using var game = NewGame();
        var attacker = (Permanent)game.Place(game.Alice, name);
        var reading = PrintedTokenTrigger(name);
        var combatTrigger = Assert.Single(attacker.Abilities.OfType<TriggeredAbility>(), ability =>
            ability.Program is TriggerProgram.FrameProgram { Frame.When: TriggerDef.CombatDamageSelf });
        Assert.Equal(new TriggerProgram.FrameProgram(TriggeredLineFamily.Frame(reading)!),
            combatTrigger.Program);

        var hits = game.Record<CombatDamageDealtEvent>();
        await Attack(game, attacker, game.Bob);
        Assert.Equal((damage, firstStrike), (Assert.Single(hits).Amount, hits[0].IsFirstStrike));
        AssertTokens(game.Alice, damage, tapped);
        Assert.Equal(20 - damage, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void OnlyTheCardWithOpenLinesIsRefused(int seats)
    {
        CardPlayability.RefusedIn([Bandit, "Intrepid Rabbit", "Finch Formation", "Rust-Shield Rampager", AntMan],
                EmbeddedCardRepository.Shared, seats)
            .Select(refused => refused.Name).Should().Equal(AntMan);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement, Partition = Partition)]
    public async Task PreventionSetsTheCountAndDoublingAppliesOnceToTheWholeCreation()
    {
        using var game = NewGame();
        var attacker = (Permanent)game.Place(game.Alice, Bandit);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(attacker, 1, 0));
        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(1));
        var moves = game.Record<CardsMovedTogetherEvent>();
        await Attack(game, attacker, game.Bob);

        var creation = Assert.Single(moves.Select(e => e.Moves.Moves), batch => batch.Any(move =>
            move.ToZone == ZoneType.Battlefield && move.Card.Name == PredefinedToken.Treasure.TokenName));
        Assert.Equal(4, creation.Count);
        Assert.All(creation, move => Assert.Equal(PredefinedToken.Treasure.TokenName, move.Card.Name));
        Assert.Equal(18, game.Bob.LifeTotal);
        var tokens = AssertTokens(game.Alice, 4, tapped: true);
        var mana = tokens[0].Abilities.OfType<ManaAbility>().First();
        Assert.False(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tokens[0], mana)));

        await game.RunTurnAsync(game.Alice, turn: 3);
        AssertTokens(game.Alice, 4, tapped: false);
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tokens[0], mana)));
        AssertTokens(game.Alice, 3, tapped: false);
        Assert.Single(game.Alice.ManaPool.Units);
    }

    [Theory]
    [InlineData("fully prevented")]
    [InlineData("blocked")]
    [InlineData("noncombat")]
    public async Task OnlyActualCombatDamageToAPlayerCreatesTokens(string miss)
    {
        using var game = NewGame();
        var attacker = (Permanent)game.Place(game.Alice, Bandit);
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        if (miss == "noncombat")
        {
            using (game.Game.EnterScope()) Fx.DealDamageFrom(attacker, game.Bob, 2);
            Assert.Equal(18, game.Bob.LifeTotal);
            await game.ResolveAsync();
        }
        else
        {
            if (miss == "fully prevented")
                game.Services.Replacements.Register(new PreventAllCombatDamageShield());
            else
            {
                var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
                game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
            }
            await Attack(game, attacker, game.Bob);
            Assert.Equal(20, game.Bob.LifeTotal);
        }

        Assert.Empty(firings);
        AssertTokens(game.Alice, 0, tapped: true);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(16)]
    public async Task TheSameInstructionCreatesTheWholeCount(int damage)
    {
        using var game = NewGame();
        var attacker = (Permanent)game.Place(game.Alice, AntMan);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(attacker, damage - 1, 0));

        await Attack(game, attacker, game.Bob);

        AssertTokens(game.Alice, damage, tapped: false);
        Assert.Equal(20 - damage, game.Bob.LifeTotal);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public async Task DoubleStrikeAndSeparateOpponentsKeepIndependentDamageReceipts()
    {
        using var game = NewGame(threeSeats: true);
        var first = (Permanent)game.Place(game.Alice, Bandit);
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(first, "Double strike"));
        var second = (Permanent)game.Place(game.Alice, AntMan);
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(second, 2, 0));
        var receipts = new List<(ObjectRef? Source, Player? Recipient, int? Amount)>();
        game.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(e =>
        {
            if (e.Ability is TriggeredAbility firing)
                receipts.Add((firing.SourceObject, firing.TriggeringPlayer, firing.TriggeringAmount));
        });
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(first, 2, 0));
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(3, receipts.Count);
        Assert.Equal([(game.Bob, 2), (game.Bob, 4)], receipts.Where(receipt => receipt.Source == first.Ref)
            .Select(receipt => (receipt.Recipient, receipt.Amount)));
        var other = Assert.Single(receipts, receipt => receipt.Source == second.Ref);
        Assert.Equal((game.Carol, 3), (other.Recipient, other.Amount));
        game.Players.Select(player => player.LifeTotal).Should().Equal(20, 14, 17);
        var tokens = Treasures(game.Alice);
        Assert.Equal(6, tokens.Count(token => token.IsTapped));
        Assert.Equal(3, tokens.Count(token => !token.IsTapped));
        Assert.Empty(game.Players.Skip(1).SelectMany(Treasures));
    }

    [Theory]
    [InlineData("a player", 8)]
    [InlineData("an opponent", 2)]
    public async Task OpponentWordingUsesTheCurrentControllersTeam(string recipient, int count)
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 2).Add(2, 2).Add(3, 1));
        var card = TriggeredLineFamily.Host("this creature");
        var text = $"Whenever this creature deals combat damage to {recipient}, create that many Treasure tokens.";
        card.OracleText = text;
        var frame = Grammar.Engine.ReadLine<TriggeredAbilityDef>(text, card, out _);
        var source = Put(game, frame!);
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        using (game.Game.EnterScope())
        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(game.Alice, 2, source, combat: true);
            DamageFunnel.Deal(game.Bob, 3, source, combat: true);
            DamageFunnel.Deal(game.Carol, 3, source, combat: true);
        }

        await game.ResolveAsync();

        var recipients = firings.Select(e => ((TriggeredAbility)e.Ability).TriggeringPlayer).ToArray();
        if (count == 2) Assert.Equal([game.Alice], recipients);
        else recipients.Should().BeEquivalentTo([game.Alice, game.Bob, game.Carol]);
        AssertTokens(game.Bob, count, tapped: false);
        AssertTokens(game.Alice, 0, tapped: false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task TheOriginalControllerGetsTheTokensAfterTheSourceOrDamagedPlayerLeaves(bool defenderLeaves)
    {
        using var game = new TestGame(bob: new(Deck: ScenarioKit.Library), carol: new());
        var attacker = (Permanent)game.Place(game.Alice, Bandit);
        game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Bob));
        game.Script(game.Bob).QueuePriorityAt(StepStateType.CombatDamage, context =>
        {
            if (defenderLeaves) _ = game.Game.ConcedeWhenNextChecked(game.Carol);
            else game.Leave(attacker, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await Attack(game, attacker, game.Carol);

        AssertTokens(game.Bob, 2, tapped: true);
        AssertTokens(game.Alice, 0, tapped: true);
        if (defenderLeaves) Assert.True(game.Carol.HasLost);
        else Assert.Equal(ZoneType.Graveyard, attacker.Zone);
    }

    private static LineReading PrintedTokenTrigger(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new TriggeredLineFamily();
        return Assert.Single(PrintedLines.Of(row).Select(line => family.Read(row, line)).OfType<LineReading>(),
            read => read.Parameters.StartsWith(Partition + ";", StringComparison.Ordinal));
    }

    private sealed class Game : TriggeredPartitionGame
    {
        internal override string Id => Partition;

        internal override Task Play(TestGame game, LineReading printed, TriggeredAbilityDef? frame) =>
            PlayHit(game, Put(game, frame), printed);

        internal override Task PlayCard(TestGame game, Table table, string card) =>
            PlayHit(game, (Permanent)table.Put(card), PrintedTokenTrigger(card));

        internal override IEnumerable<string> Mutations(string line)
        {
            yield return line.Contains("tapped Treasure", StringComparison.Ordinal)
                ? line.Replace("tapped Treasure", "Treasure", StringComparison.Ordinal)
                : line.Replace("Treasure", "tapped Treasure", StringComparison.Ordinal);
        }

        private static async Task PlayHit(TestGame game, Permanent attacker, LineReading printed)
        {
            var defender = game.Players.First(seat => seat != attacker.Controller);
            var before = defender.LifeTotal;
            var power = attacker.GetEffectivePower();
            Assert.True(power > 0);
            await Attack(game, attacker, defender);
            Assert.Equal(before - power, defender.LifeTotal);
            AssertTokens(attacker.Controller!, power,
                TriggeredLineProof.Line(printed).Contains("tapped Treasure", StringComparison.Ordinal));
        }
    }

    private static TestGame NewGame(bool threeSeats = false) =>
        new(alice: new(Deck: ScenarioKit.Library), carol: threeSeats ? new() : null);

    private static Permanent Put(TestGame game, TriggeredAbilityDef? frame)
    {
        var builder = CardDefinition.Creature("Trigger bearer", "", 2, 3);
        if (frame is not null) builder.WithAbility(frame);
        return (Permanent)game.Place(game.Alice, DefinitionBuild.Build(builder.Build(), game.Alice));
    }

    private static Task Attack(TestGame game, Permanent attacker, Player defender)
    {
        var controller = attacker.Controller!;
        attacker.ClearSummoningSickness();
        game.Script(controller).QueueAttackers(new CombatPlan([new(attacker, defender)]));
        return game.RunTurnAsync(controller);
    }

    private static Permanent[] Treasures(Player player) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.IsToken && card.Name == PredefinedToken.Treasure.TokenName)];

    private static Permanent[] AssertTokens(Player player, int count, bool tapped)
    {
        var tokens = Treasures(player);
        Assert.Equal(count, tokens.Length);
        Assert.All(tokens, token =>
        {
            Assert.Equal(tapped, token.IsTapped);
            Assert.Same(player, token.Controller);
            Assert.Same(player, token.Owner);
        });
        return tokens;
    }
}

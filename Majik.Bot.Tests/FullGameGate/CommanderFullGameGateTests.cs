using System.Globalization;
using System.Reflection;
using FluentAssertions;
using Majik.Bot.Decks.Commander;
using Majik.Bot.Probes;
using Majik.Bot.Tests.Invariants;
using Majik.Core.Api;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>Plays strict Commander games through the same engine and bot as
/// the desktop client. Set MAJIK_COMMANDER_PRECON_FILE to a JSON array of four
/// objects with a Name and a List of DeckListEntry values (Name, Count, and
/// IsCommander) to run the stock deck milestone, majik.project#183.
/// MAJIK_COMMANDER_PRECON_SEEDS can supply comma-separated integer seeds.</summary>
[Collection(HandlerHookCollection.Name)]
[Trait("Category", "CommanderFullGameGate")]
[Trait("NotAGuard", "Commander acceptance plays whole games")]
public sealed class CommanderFullGameGateTests(ITestOutputHelper output)
{
    private static readonly CommanderGateDeck Aurelia = BuiltIn(CommanderAcceptanceEvidence.Aurelia);
    private static readonly CommanderGateDeck Tasigur = BuiltIn(CommanderAcceptanceEvidence.Tasigur);
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdmittedCommanderTableFinishes(int seats)
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        await CheckGameAsync(Table(Aurelia, seats), seed: 0);
    }

    [Fact]
    public async Task ADeckWithMultiplayerCyclingDamageAndDiscardFinishesAtFourSeats()
    {
        var deck = Tasigur with
        {
            List = Tasigur.List.Select(row => row.Name switch
            {
                "Opt" => row with { Name = "Howler's Heavy" },
                "Bake into a Pie" => row with { Name = "Runaway Boulder" },
                "Wary Watchdog" => row with { Name = "Rotting Rats" },
                _ => row,
            }).ToArray(),
        };

        CommanderAdmission.Problems(deck, Core.CardData.EmbeddedCardRepository.Shared, seats: 3).Should().BeEmpty();
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        await CheckGameAsync(Table(deck, seats: 4), seed: 0);
    }

    [Theory]
    [InlineData("Dáin of the Ancient Halls", 0)]
    [InlineData("Eivor, Battle-Ready", 0)]
    public async Task CountedDamageCommandersDealAbilityDamageInAFourSeatGame(string commander, int seed)
    {
        var deck = new CommanderGateDeck(commander, Aurelia.List.Select(row => row.Name switch
        {
            "Aurelia, the Warleader" => row with { Name = commander },
            "Volcanic Hammer" => row with { Name = "Bonesplitter" },
            "Searing Spear" => row with { Name = "Short Sword" },
            "Lava Spike" => row with { Name = "Sword of the Animist" },
            "Lightning Strike" => row with { Name = "Swiftfoot Boots" },
            _ => row,
        }).ToArray());

        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var amounts = new List<int>();
        var result = await FullGameGateRunner.RunDecksAsync(Table(deck, seats: 4), GameFormat.Commander,
            seed, CommanderAcceptanceEvidence.MaxTurns, HangGuard.Bound, configure: facade => facade.EventBus.SubscribeAll(e =>
            {
                if (e is DamageDealtEvent { DamageType: DamageType.Ability } damage && damage.SourceCard?.Name == commander)
                    amounts.Add(damage.Amount);
            }));

        result.Signatures.Should().BeEmpty();
        IsTerminal(result).Should().BeTrue($"{result.Game} must end with a winner or a rules draw");
        amounts.Should().NotBeEmpty().And.OnlyContain(amount => amount > 0);
    }

    [Fact]
    public async Task ReachingTheTurnCapDoesNotCountAsFinishing()
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var result = await FullGameGateRunner.RunCommanderAsync(Table(Aurelia, 4), seed: 0, maxTurns: 1, HangGuard.Bound);
        result.Signatures.Should().BeEmpty();
        result.Turns.Should().Be(1);
        result.Winner.Should().Be("draw");
        result.CommanderStanding.Should().HaveCount(4).And.OnlyContain(row => row.Left == null);
        IsTerminal(result).Should().BeFalse();
    }

    [Fact]
    public void AStandingWithSimultaneousLossesIsATerminalDraw()
    {
        var result = new GateGameResult(new GateGame(Aurelia.Name, Tasigur.Name, 0),
            new Dictionary<string, string>(), TimeSpan.Zero, Turns: 5)
        {
            Winner = "draw",
            CommanderStanding = [new("A", 1, LeaveReason.Lost, 5), new("B", 1, LeaveReason.Lost, 5)],
        };
        IsTerminal(result).Should().BeTrue();
    }

    [Fact]
    public async Task BotPropertiesDoNotReplaceTheLastPrompt()
    {
        using var game = new TestGame();
        var monitor = new InvariantMonitor(recordLastPrompt: true);
        var agent = monitor.Watch(new ScriptedAgent { PlainAnswers = true }, game.Alice);
        _ = agent.WantsSynthesizedTargetCandidates;
        monitor.LastPrompt.Should().BeNull();

        await agent.ChooseMulliganAsync(game.Context(), [], 0);
        _ = agent.RepromptsAfterReversal;
        monitor.LastPrompt.Should().Be((game.Alice.Name, nameof(IPlayerAgent.ChooseMulliganAsync)));
    }

    [Theory]
    [InlineData("Tramplesaurus Rex", 2)]
    [InlineData("Tramplesaurus Rex", 4)]
    [InlineData("Reign of Dragons", 2)]
    [InlineData("Reign of Dragons", 4)]
    [InlineData("Temur Roar", 2)]
    [InlineData("Temur Roar", 4)]
    [InlineData("Animated Army", 2)]
    [InlineData("Animated Army", 4)]
    public async Task AStockDeckFinishesAgainstBots(string deck, int seats)
    {
        if (await ReadStockAsync() is not { } stock) return;
        await CheckStockAsync(Table(stock.Lists.Decks.Single(precon => precon.Name == deck), seats), stock.Identity);
    }

    [Fact]
    public async Task AllFourStockDecksFinishAtOneTable()
    {
        if (await ReadStockAsync() is not { } stock) return;
        await CheckStockAsync(stock.Lists.Decks, stock.Identity);
    }

    [Fact]
    public async Task NamedDecksFinishAgainstFinishedDecks()
    {
        if (Environment.GetEnvironmentVariable(NamedCommanderAcceptance.DecksVariable) is not { } selected) return;
        var plan = await NamedCommanderAcceptance.ReadAsync(Required(CommanderAcceptanceEvidence.FixtureVariable), selected);
        var revision = CommanderAuditRevision.Require(Required(CommanderAcceptanceEvidence.RevisionVariable),
            typeof(CommanderFullGameGateTests).Assembly);
        var identity = plan.Identity(revision, Required(CommanderAcceptanceEvidence.RunVariable));
        plan.Admission(Core.CardData.EmbeddedCardRepository.Shared).Should().OnlyContain(row => row.Problems == 0);
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        var failures = new List<CommanderGameFailure>();
        foreach (var game in plan.Games)
        {
            var result = await PlayAsync(game.DeckOrder.Select(name => plan.Tables[name]).ToArray(), game.Seed);
            var observation = Observe(identity, result);
            output.WriteLine(CommanderAcceptanceEvidence.ObservationLine(observation));
            failures.AddRange(CommanderAcceptanceEvidence.Failures(observation));
        }
        failures.Should().BeEmpty("all required named games must finish without faults or fallbacks");

        static string Required(string name) => Environment.GetEnvironmentVariable(name)
            ?? throw new InvalidDataException("The named Commander evidence run requires its fixture, revision and run identifier.");
    }

    private static async Task<(StockCommanderLists Lists, CommanderEvidenceIdentity? Identity)?> ReadStockAsync()
    {
        var revision = Environment.GetEnvironmentVariable(CommanderAcceptanceEvidence.RevisionVariable);
        var run = Environment.GetEnvironmentVariable(CommanderAcceptanceEvidence.RunVariable);
        var required = revision is not null || run is not null;
        if (Environment.GetEnvironmentVariable(CommanderAcceptanceEvidence.FixtureVariable) is not { Length: > 0 } path)
        {
            if (required) throw new InvalidDataException("Required stock game evidence needs the explicit fixture.");
            return null;
        }

        if (required && (string.IsNullOrWhiteSpace(revision) || string.IsNullOrWhiteSpace(run)))
            throw new InvalidDataException("Required stock game evidence needs the expected revision and run identifier.");
        var lists = await StockCommanderLists.ReadAsync(path);
        if (!required) return (lists, null);

        var identity = new CommanderEvidenceIdentity(
            CommanderAuditRevision.Require(revision!, typeof(CommanderFullGameGateTests).Assembly), lists.ManifestSetId, run!);
        identity.RequireValid(lists);
        return (lists, identity);
    }

    private async Task CheckStockAsync(IReadOnlyList<CommanderGateDeck> table, CommanderEvidenceIdentity? identity)
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        if (identity is null)
        {
            foreach (var seed in PreconSeeds()) await CheckGameAsync(table, seed);
            return;
        }

        var failures = new List<CommanderGameFailure>();
        foreach (var seed in CommanderAcceptanceEvidence.Seeds)
        {
            var result = await PlayAsync(table, seed);
            var observation = Observe(identity, result);
            output.WriteLine(CommanderAcceptanceEvidence.ObservationLine(observation));
            failures.AddRange(CommanderAcceptanceEvidence.Failures(observation));
        }
        failures.Should().BeEmpty("both required stock games must finish without faults or fallbacks");
    }

    private static int[] PreconSeeds() => Environment.GetEnvironmentVariable("MAJIK_COMMANDER_PRECON_SEEDS")
        is { Length: > 0 } text
            ? text.Split(',', StringSplitOptions.TrimEntries).Select(seed => int.Parse(seed, CultureInfo.InvariantCulture)).ToArray()
            : [0, 1];

    private async Task CheckGameAsync(IReadOnlyList<CommanderGateDeck> table, int seed)
    {
        var result = await PlayAsync(table, seed);
        result.Signatures.Should().BeEmpty($"{result.Game} must finish without faults, refusals, fallbacks or timeouts");
        result.Starter.Should().Be(FullGameGateRunner.SeatLetter(GameFacade.FirstPlayerSlot(seed, table.Count)).ToString());
        result.LastPrompt.Should().NotBeNull();
        result.Turns.Should().BePositive();
        result.Events.Should().BePositive();
        result.CommanderStanding.Should().HaveCount(table.Count);
        result.CommanderStanding.Select(row => row.Seat).Should().BeEquivalentTo(
            Enumerable.Range(0, table.Count).Select(i => FullGameGateRunner.SeatLetter(i).ToString()));
        IsTerminal(result).Should().BeTrue($"{result.Game} must end with a winner or a rules draw");
    }

    private async Task<GateGameResult> PlayAsync(IReadOnlyList<CommanderGateDeck> table, int seed)
    {
        var result = await FullGameGateRunner.RunCommanderAsync(table, seed, CommanderAcceptanceEvidence.MaxTurns, HangGuard.Bound);
        var revision = typeof(GameFacade).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        output.WriteLine($"{revision} | {result.Game} | starter {result.Starter} | winner {result.Winner} | " +
            $"{result.Turns} turns | {result.Events} events | {result.Elapsed.TotalSeconds:F1}s");
        if (result.LastPrompt is { } prompt) output.WriteLine($"  Last prompt: {prompt.Seat} {prompt.Method}");
        foreach (var row in result.CommanderStanding)
            output.WriteLine($"  {row.Seat}: place {row.Place}, {row.Left?.ToString() ?? "still in"} {row.LeftOnTurn}");
        foreach (var (signature, detail) in result.Signatures)
            output.WriteLine($"  {signature}: {detail}");

        return result;
    }

    internal static CommanderGameObservation Observe(CommanderEvidenceIdentity identity, GateGameResult result)
    {
        string[] order = [result.Game.DeckA, result.Game.DeckB, .. result.Game.AdditionalDecks];
        CommanderGamePrompt? prompt = null;
        if (result.LastPrompt is { } last)
        {
            for (var i = 0; i < order.Length; i++)
            {
                var seat = CommanderAcceptanceEvidence.Seat(i);
                if (last.Seat != $"{order[i]}-{seat}") continue;
                prompt = new(seat, last.Method);
                break;
            }
        }
        return new(identity, order, result.Game.Seed, result.Starter, result.Winner, result.Turns, result.Events, prompt,
            Standings(result), result.Signatures.Keys.Select(Fault).Distinct().Order().ToArray());
    }

    private static CommanderGameFailure Fault(string key) => key.Split('|', 2)[0] switch
    {
        "Draw" when key.StartsWith("Draw|LoopSafetyNet|", StringComparison.Ordinal) => CommanderGameFailure.SafetyNet,
        "Timeout" => CommanderGameFailure.Timeout,
        "Fallback" => CommanderGameFailure.Fallback,
        "IllegalAnswer" => CommanderGameFailure.RejectedAnswer,
        "HandlerFault" => CommanderGameFailure.HandlerFault,
        "ContainedFault" => CommanderGameFailure.ContainedFault,
        "SetupFault" => CommanderGameFailure.SetupFault,
        "GameFault" => CommanderGameFailure.GameFault,
        _ => CommanderGameFailure.OtherFault,
    };

    private static CommanderGameStanding[] Standings(GateGameResult result) =>
        result.CommanderStanding.Select(row => new CommanderGameStanding(row.Seat, row.Place, row.Left, row.LeftOnTurn)).ToArray();

    private static bool IsTerminal(GateGameResult result) =>
        CommanderAcceptanceEvidence.IsTerminal(result.Winner, result.Turns, Standings(result));

    private static CommanderGateDeck[] Table(CommanderGateDeck first, int seats) => seats == 2
        ? [first, Tasigur]
        : [first, Tasigur, Aurelia, Tasigur];

    private static CommanderGateDeck BuiltIn(string name) => new(name, BotCommanderDeckCatalog.Get(name).List);
}

using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Majik.Bot.Decks.Commander;
using Majik.Bot.Tests.Invariants;
using Majik.Core.Api;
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
    private const int MaxTurns = 200;
    private static readonly CommanderGateDeck Aurelia = BuiltIn("AureliaAggro");
    private static readonly CommanderGateDeck Tasigur = BuiltIn("TasigurValue");
    // MTGJSON deck exports TramplesaurusRex_FDC, ReignOfDragons_FDC, TemurRoar_TDC and AnimatedArmy_BLC.
    // Each row of the UTF-8 manifest is card name, count, and commander flag (1 or 0), separated by tabs.
    // Sort by ordinal name, then flag, and end every row with LF.
    private static readonly IReadOnlyDictionary<string, string> StockManifests = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Tramplesaurus Rex"] = "CBB5201CC9EB7E828F13B9426BB6A3BB94527E2966203FEFDE7304F97940B5AB",
        ["Reign of Dragons"] = "0AC9FD4DEC5D311EA18FC34B245EA35F10963D87528AEADF6B0DA0576749561E",
        ["Temur Roar"] = "7A34B7EF6B2B6308ABE0ECD52B271430BBA2FB3A1392812ABD0C07EC25FE8CFC",
        ["Animated Army"] = "6A6F3CA355CF5207DFEDC95FBB1199E26D51F0C0E45AC4F3BD9B02E940A85016",
    };

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnAdmittedCommanderTableFinishes(int seats)
    {
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        await CheckGameAsync(Table(Aurelia, seats), seed: 0);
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

    [Fact]
    public void AnAdmittedControlCannotStandInForAStockDeck()
    {
        var mislabeled = Aurelia with { Name = "Tramplesaurus Rex" };
        Assert.Throws<InvalidDataException>(() => ConfirmStockList(mislabeled));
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
        if (Environment.GetEnvironmentVariable("MAJIK_COMMANDER_PRECON_FILE") is not { Length: > 0 } path) return;
        var precons = await ReadPreconsAsync(path);
        var table = Table(precons.Single(precon => precon.Name == deck), seats);
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        foreach (var seed in PreconSeeds()) await CheckGameAsync(table, seed);
    }

    [Fact]
    public async Task AllFourStockDecksFinishAtOneTable()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMMANDER_PRECON_FILE") is not { Length: > 0 } path) return;
        var precons = await ReadPreconsAsync(path);
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        foreach (var seed in PreconSeeds()) await CheckGameAsync(precons, seed);
    }

    private static int[] PreconSeeds() => Environment.GetEnvironmentVariable("MAJIK_COMMANDER_PRECON_SEEDS")
        is { Length: > 0 } text
            ? text.Split(',', StringSplitOptions.TrimEntries).Select(seed => int.Parse(seed, CultureInfo.InvariantCulture)).ToArray()
            : [0, 1];

    private static async Task<CommanderGateDeck[]> ReadPreconsAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        var decks = await JsonSerializer.DeserializeAsync<CommanderGateDeck[]>(stream)
            ?? throw new InvalidDataException("The Commander precon file contained no decks.");
        decks.Select(deck => deck.Name).Should().BeEquivalentTo(StockManifests.Keys);
        return decks.Select(ConfirmStockList).OrderBy(deck => deck.Name, StringComparer.Ordinal).ToArray();
    }

    private static CommanderGateDeck ConfirmStockList(CommanderGateDeck deck)
    {
        if (deck.List.Any(entry => entry.Count < 1 || string.IsNullOrWhiteSpace(entry.Name)
                || entry.Name.IndexOfAny(['\t', '\r', '\n']) >= 0))
            throw new InvalidDataException($"{deck.Name} has an invalid deck list entry.");

        var canonical = deck.List.GroupBy(entry => (entry.Name, entry.IsCommander))
            .Select(group => new DeckListEntry(group.Key.Name, group.Sum(entry => entry.Count), group.Key.IsCommander))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal).ThenBy(entry => entry.IsCommander).ToArray();
        var manifest = new StringBuilder();
        foreach (var entry in canonical)
            manifest.Append(entry.Name).Append('\t').Append(entry.Count.ToString(CultureInfo.InvariantCulture))
                .Append('\t').Append(entry.IsCommander ? '1' : '0').Append('\n');

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest.ToString())));
        if (!StockManifests.TryGetValue(deck.Name, out var expected) || hash != expected)
            throw new InvalidDataException($"{deck.Name} does not match the stock cards, counts and commander designations.");

        return deck with { List = canonical };
    }

    private async Task CheckGameAsync(IReadOnlyList<CommanderGateDeck> table, int seed)
    {
        var result = await FullGameGateRunner.RunCommanderAsync(table, seed, MaxTurns, HangGuard.Bound);
        var revision = typeof(GameFacade).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        output.WriteLine($"{revision} | {result.Game} | starter {result.Starter} | winner {result.Winner} | " +
            $"{result.Turns} turns | {result.Events} events | {result.Elapsed.TotalSeconds:F1}s");
        if (result.LastPrompt is { } prompt) output.WriteLine($"  Last prompt: {prompt.Seat} {prompt.Method}");
        foreach (var row in result.CommanderStanding)
            output.WriteLine($"  {row.Seat}: place {row.Place}, {row.Left?.ToString() ?? "still in"} {row.LeftOnTurn}");
        foreach (var (signature, detail) in result.Signatures)
            output.WriteLine($"  {signature}: {detail}");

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

    private static bool IsTerminal(GateGameResult result)
    {
        if (result.CommanderStanding.Count == 0 || result.CommanderStanding.Any(row => row.Left is not null && row.LeftOnTurn is null))
            return false;
        var remaining = result.CommanderStanding.Where(row => row.Left is null).ToArray();
        return remaining switch
        {
            [] => result.Winner == "draw",
            [{ Place: 1 } winner] => result.Winner == winner.Seat,
            _ => false,
        };
    }

    private static CommanderGateDeck[] Table(CommanderGateDeck first, int seats) => seats == 2
        ? [first, Tasigur]
        : [first, Tasigur, Aurelia, Tasigur];

    private static CommanderGateDeck BuiltIn(string name) => new(name, BotCommanderDeckCatalog.Get(name).List);
}

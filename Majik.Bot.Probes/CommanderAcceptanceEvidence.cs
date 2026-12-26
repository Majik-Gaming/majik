using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Probes;

/// <summary>The exact stock game matrix and the terminal result checks shared by the runner and evidence reader.</summary>
public static partial class CommanderAcceptanceEvidence
{
    public const string Tasigur = "TasigurValue";
    public const string Aurelia = "AureliaAggro";
    public const int MaxTurns = 200;
    public static IReadOnlyList<int> Seeds { get; } = Array.AsReadOnly(new[] { 0, 1 });

    private const string TestClass = "Majik.Bot.Tests.FullGameGate.CommanderFullGameGateTests";
    private static readonly HashSet<string> PromptMethods = typeof(IPlayerAgent).GetMethods()
        .Where(method => method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
        .Select(method => method.Name).ToHashSet(StringComparer.Ordinal);

    internal static IEnumerable<StockGameCase> Cases(StockCommanderLists stock)
    {
        foreach (var deck in stock.Decks)
        {
            yield return StockCase(deck.Name, [deck.Name, Tasigur]);
            yield return StockCase(deck.Name, [deck.Name, Tasigur, Aurelia, Tasigur]);
        }
        yield return new($"{TestClass}.AllFourStockDecksFinishAtOneTable", stock.Decks.Select(deck => deck.Name).ToArray());
    }

    private static StockGameCase StockCase(string name, string[] table) => new(
        FormattableString.Invariant($"""{TestClass}.AStockDeckFinishesAgainstBots(deck: "{name}", seats: {table.Length})"""), table);

    public static string Seat(int index) => ((char)('A' + index)).ToString();

    public static bool IsTerminal(string winner, int turns, IReadOnlyList<CommanderGameStanding> standing)
    {
        if (standing.Count == 0 || standing.Any(row => row is null || row.Place < 1 || row.Place > standing.Count))
            return false;
        // LoopSafetyNet records Draw departures. A rules draw here comes from simultaneous losses (CR 104.4a).
        if (standing.Any(row => row.Left is { } reason
                ? reason is not (LeaveReason.Lost or LeaveReason.Conceded)
                    || row.LeftOnTurn is null || row.LeftOnTurn < 0 || row.LeftOnTurn > turns
                : row.LeftOnTurn is not null || row.Place != 1))
            return false;

        if (!standing.SequenceEqual(standing.OrderBy(row => row.Place).ThenBy(row => row.Seat, StringComparer.Ordinal)))
            return false;
        var ordered = standing.GroupBy(row => row.Place).ToArray();
        var expectedPlace = 1;
        var latestDeparture = turns;
        foreach (var rank in ordered)
        {
            var first = rank.First();
            // Game records a simultaneous group with one turn and reason. Concessions are individual (CR 104.3a).
            if (rank.Key != expectedPlace || first.LeftOnTurn > latestDeparture
                || (rank.Count() > 1 && first.Left != LeaveReason.Lost)
                || rank.Any(row => row.Left != first.Left || row.LeftOnTurn != first.LeftOnTurn))
                return false;
            expectedPlace += rank.Count();
            latestDeparture = first.LeftOnTurn ?? latestDeparture;
        }

        return standing.Where(row => row.Left is null).ToArray() switch
        {
            [] => winner == "draw" && ordered[0].Count() > 1 && ordered[0].First().LeftOnTurn == turns,
            [var survivor] => winner == survivor.Seat && ordered.Length > 1 && ordered[1].First().LeftOnTurn == turns,
            _ => false,
        };
    }

    public static IReadOnlyList<CommanderGameFailure> Failures(CommanderGameObservation game)
    {
        var seats = Enumerable.Range(0, game.DeckOrder.Length).Select(Seat).ToHashSet(StringComparer.Ordinal);
        var failures = game.Faults.ToHashSet();
        if (game.Starter != Seat(GameFacade.FirstPlayerSlot(game.Seed, seats.Count)))
            failures.Add(CommanderGameFailure.StartingSeat);
        if (game.Turns is < 1 or > MaxTurns || game.Events < 1)
            failures.Add(CommanderGameFailure.Progress);
        if (game.LastPrompt is not { } prompt || !seats.Contains(prompt.Seat) || !PromptMethods.Contains(prompt.Method))
            failures.Add(CommanderGameFailure.Prompt);
        if (game.Standing.Length != seats.Count || game.Standing.Any(row => row is null)
            || !seats.SetEquals(game.Standing.Select(row => row.Seat)))
            failures.Add(CommanderGameFailure.Standing);
        else if (!IsTerminal(game.Winner, game.Turns, game.Standing))
            failures.Add(CommanderGameFailure.TerminalResult);
        return failures.Order().ToArray();
    }

    /// <summary>Check admission evidence without using the serialized report's derived readiness flag.</summary>
    public static bool Admitted(StockCommanderLists stock, CommanderEvidenceIdentity identity, CommanderAuditReport admission)
    {
        identity.RequireValid(stock);
        if (admission.SourceRevision != identity.SourceRevision || admission.ManifestSetId != identity.ManifestSetId)
            throw new InvalidDataException("The admission report does not describe this revision and stock manifest.");

        CommanderAuditValidation.ValidateAggregate(admission);
        var expectedCards = stock.Decks.ToDictionary(deck => deck.Name,
            deck => CommanderAdmission.DistinctCards(deck, EmbeddedCardRepository.Shared), StringComparer.Ordinal);
        if (admission.Decks.Any(row => !expectedCards.TryGetValue(row.Deck, out var distinct) || row.DistinctCards != distinct))
            throw new InvalidDataException("The admission rows do not match the stock deck card counts.");
        return admission.Decks.All(row => row.Admitted);
    }

    internal sealed record StockGameCase(string TestName, string[] DeckOrder);
}

public sealed record CommanderEvidenceIdentity(string SourceRevision, string ManifestSetId, string RunId)
{
    internal void RequireValid(StockCommanderLists stock) => RequireValid(stock.ManifestSetId);

    internal void RequireValid(string manifestSetId)
    {
        if (SourceRevision is not { Length: 40 } || !SourceRevision.All(Uri.IsHexDigit)
            || ManifestSetId != manifestSetId || !Guid.TryParseExact(RunId, "N", out var run) || run == Guid.Empty)
            throw new InvalidDataException("A full source revision, verified manifest, and unique run identifier are required.");
    }
}

public sealed record CommanderGameObservation(CommanderEvidenceIdentity Identity, string[] DeckOrder, int Seed, string Starter,
    string Winner, int Turns, long Events, CommanderGamePrompt? LastPrompt, CommanderGameStanding[] Standing, CommanderGameFailure[] Faults);

public sealed record CommanderGamePrompt(string Seat, string Method);
public sealed record CommanderGameStanding(string Seat, int Place, LeaveReason? Left, int? LeftOnTurn);

public enum CommanderGameFailure
{
    Timeout, SafetyNet, Fallback, RejectedAnswer, HandlerFault, ContainedFault, SetupFault, GameFault, OtherFault,
    StartingSeat, Progress, Prompt, Standing, TerminalResult,
}

public enum CommanderAcceptanceOutcome { Verified, AdmissionBlocked, GameplayFailed }

/// <summary>Public evidence contains only verified identifiers, counts and fixed failure categories.</summary>
public sealed record CommanderAcceptanceSummary(CommanderEvidenceIdentity Identity, CommanderAcceptanceOutcome Outcome,
    int ExecutedCases, int ObservedGames, int Winners, int RulesDraws, CommanderAdmissionCount[] Admission, CommanderFailureCount[] Failures)
{
    public int SchemaVersion => 1;
    public bool GamesVerified => Outcome == CommanderAcceptanceOutcome.Verified;
    public int ExitCode => GamesVerified ? 0 : 1;
}

public sealed record CommanderAdmissionCount(string Deck, int Seats, int Problems, int FormatProblems, int RefusedCards);
public sealed record CommanderFailureCount(CommanderGameFailure Kind, int Games);

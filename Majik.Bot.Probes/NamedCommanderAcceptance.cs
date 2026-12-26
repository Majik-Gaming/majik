using System.Text.Json;
using Majik.Core.CardData;
using Majik.Core.Rules;

namespace Majik.Bot.Probes;

/// <summary>A set of exact, locally supplied decks and its required games.</summary>
public sealed class NamedCommanderAcceptance
{
    public const string DecksVariable = "MAJIK_COMMANDER_EVIDENCE_DECKS";
    internal const string TestName = "Majik.Bot.Tests.FullGameGate.CommanderFullGameGateTests.NamedDecksFinishAgainstFinishedDecks";
    private static readonly JsonSerializerOptions FixtureJson = new(CommanderAuditJson.Strict)
    {
        PropertyNameCaseInsensitive = true,
    };

    internal static IReadOnlyDictionary<string, string> Manifests { get; } = LoadManifests();

    private NamedCommanderAcceptance(string[] selected, Dictionary<string, CommanderGateDeck> tables)
    {
        Selected = Array.AsReadOnly(selected);
        Tables = tables;
        Games = Array.AsReadOnly(CreateGames(selected).ToArray());
    }

    public IReadOnlyList<string> Selected { get; }
    public IReadOnlyDictionary<string, CommanderGateDeck> Tables { get; }
    public IReadOnlyList<NamedCommanderGame> Games { get; }

    public static async Task<NamedCommanderAcceptance> ReadAsync(string path, string selection)
    {
        var selected = ParseSelection(selection);
        await using var stream = File.OpenRead(path);
        var supplied = await JsonSerializer.DeserializeAsync<CommanderGateDeck?[]>(stream, FixtureJson).ConfigureAwait(false);
        return Verify(selected, supplied);
    }

    internal static string[] ParseSelection(string selection)
    {
        var names = selection.Split(',', StringSplitOptions.TrimEntries);
        if (names.Any(name => !Manifests.ContainsKey(name)) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
            throw new InvalidDataException("Select known Commander deck names once each.");
        return names;
    }

    internal static NamedCommanderAcceptance Verify(string[] selected, IReadOnlyList<CommanderGateDeck?>? supplied,
        IReadOnlyDictionary<string, string>? manifests = null)
    {
        manifests ??= Manifests;
        if (supplied is null || supplied.Count != manifests.Count)
            throw new InvalidDataException("The fixture must contain the 40 target Commander decks.");
        var verified = new Dictionary<string, CommanderGateDeck>(StringComparer.Ordinal);
        foreach (var deck in supplied)
        {
            if (deck?.Name is null || !manifests.TryGetValue(deck.Name, out var hash) || verified.ContainsKey(deck.Name))
                throw new InvalidDataException("The fixture contains an unknown or repeated Commander deck.");
            var canonical = StockCommanderLists.Canonicalize(deck);
            if (StockCommanderLists.HashManifest(canonical) != hash)
                throw new InvalidDataException($"{deck.Name} does not match its Commander manifest.");
            verified.Add(deck.Name, deck with { List = Array.AsReadOnly(canonical) });
        }
        return new NamedCommanderAcceptance(selected, verified);
    }

    public CommanderEvidenceIdentity Identity(string revision, string run)
    {
        var manifestSetId = StockCommanderLists.HashManifestSet(Manifests);
        var identity = new CommanderEvidenceIdentity(revision, manifestSetId, run);
        identity.RequireValid(manifestSetId);
        return identity;
    }

    public CommanderAdmissionCount[] Admission(ICardRepository cards) => Admission(cards, CommanderAdmission.Problems);

    internal CommanderAdmissionCount[] Admission(ICardRepository cards,
        Func<CommanderGateDeck, ICardRepository, int, IReadOnlyList<DeckProblem>> check)
    {
        var names = Games.SelectMany(game => game.DeckOrder).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return (from name in names
                from seats in new[] { 2, 4 }
                let deck = Tables[name]
                let row = CommanderAdmission.Inspect(deck, seats, cards, check(deck, cards, seats)).Summary
                select new CommanderAdmissionCount(name, seats, row.ProblemCount, row.FormatProblemCount, row.DistinctRefusedCards))
            .ToArray();
    }

    private static IEnumerable<NamedCommanderGame> CreateGames(string[] selected)
    {
        var stock = StockCommanderLists.Names.Order(StringComparer.Ordinal).ToArray();
        foreach (var name in selected)
        {
            var opponents = stock.Where(opponent => opponent != name).ToArray();
            foreach (var seats in new[] { 2, 4 })
            {
                string[] table = [name, .. opponents.Take(seats - 1)];
                foreach (var seed in CommanderAcceptanceEvidence.Seeds)
                    yield return new NamedCommanderGame(name, seed, Rotate(table, seed));
            }
        }
        if (selected.Length == 4)
            foreach (var seed in CommanderAcceptanceEvidence.Seeds)
                yield return new NamedCommanderGame(null, seed, Rotate(selected, seed));
    }

    private static string[] Rotate(string[] names, int offset) =>
        [.. names.TakeLast(offset), .. names.Take(names.Length - offset)];

    private static Dictionary<string, string> LoadManifests()
    {
        using var resource = typeof(NamedCommanderAcceptance).Assembly.GetManifestResourceStream("CommanderManifests.json")
            ?? throw new InvalidOperationException("The Commander manifest resource is required.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(resource, CommanderAuditJson.Strict)
            ?? throw new InvalidDataException("The Commander manifest is required.");
    }
}

public sealed record NamedCommanderGame(string? Deck, int Seed, string[] DeckOrder);

public sealed record NamedCommanderReport(CommanderEvidenceIdentity Identity, IReadOnlyList<string> Decks,
    CommanderAcceptanceOutcome Outcome, CommanderAdmissionCount[] Admission, NamedCommanderResult[] Games)
{
    public int SchemaVersion => 2;
    public bool GamesVerified => Outcome == CommanderAcceptanceOutcome.Verified;
    public int ExitCode => GamesVerified ? 0 : 1;
}

public sealed record NamedCommanderResult(string? Deck, int Seed, string[] DeckOrder, string Starter,
    string? Winner, int Turns, IReadOnlyList<CommanderGameFailure> Failures);

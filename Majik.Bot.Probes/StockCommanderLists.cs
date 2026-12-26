using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Majik.Core.Rules;

namespace Majik.Bot.Probes;

/// <summary>A named Commander deck supplied to the admission check or game gate.</summary>
public sealed record CommanderGateDeck(string Name, IReadOnlyList<DeckListEntry> List);

/// <summary>The four exact stock lists for the first Commander milestone (#183), loaded from a local fixture.</summary>
public sealed class StockCommanderLists
{
    // MTGJSON exports TramplesaurusRex_FDC, ReignOfDragons_FDC, TemurRoar_TDC and AnimatedArmy_BLC.
    // The manifests use UTF-8 rows of name, count and commander flag (1 or 0), separated by tabs.
    // Sort by ordinal name, then flag, and end every row with LF.
    internal static readonly IReadOnlyDictionary<string, string> Manifests = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Tramplesaurus Rex"] = "CBB5201CC9EB7E828F13B9426BB6A3BB94527E2966203FEFDE7304F97940B5AB",
        ["Reign of Dragons"] = "0AC9FD4DEC5D311EA18FC34B245EA35F10963D87528AEADF6B0DA0576749561E",
        ["Temur Roar"] = "7A34B7EF6B2B6308ABE0ECD52B271430BBA2FB3A1392812ABD0C07EC25FE8CFC",
        ["Animated Army"] = "6A6F3CA355CF5207DFEDC95FBB1199E26D51F0C0E45AC4F3BD9B02E940A85016",
    };

    internal static IEnumerable<string> Names => Manifests.Keys;
    /// <summary>The manifest identifier required for the current stock lists.</summary>
    public static string ExpectedManifestSetId { get; } = HashManifestSet(Manifests);

    private StockCommanderLists(CommanderGateDeck[] decks, string manifestSetId)
    {
        Decks = Array.AsReadOnly(decks);
        ManifestSetId = manifestSetId;
    }

    public IReadOnlyList<CommanderGateDeck> Decks { get; }

    /// <summary>The SHA-256 of the ordered stock names and their canonical manifest hashes.</summary>
    public string ManifestSetId { get; }

    public static async Task<StockCommanderLists> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        return await ReadAsync(stream, cancellationToken).ConfigureAwait(false);
    }

    internal static Task<StockCommanderLists> ReadAsync(Stream stream, CancellationToken cancellationToken = default) =>
        ReadAsync(stream, Manifests, cancellationToken);

    internal static async Task<StockCommanderLists> ReadAsync(Stream stream, IReadOnlyDictionary<string, string> manifests,
        CancellationToken cancellationToken = default)
    {
        var supplied = await JsonSerializer.DeserializeAsync<CommanderGateDeck?[]>(stream, CommanderAuditJson.Strict, cancellationToken)
            .ConfigureAwait(false);
        return Verify(supplied, manifests);
    }

    internal static StockCommanderLists Verify(IReadOnlyList<CommanderGateDeck?>? supplied,
        IReadOnlyDictionary<string, string> manifests)
    {
        if (supplied is null || supplied.Count != manifests.Count ||
            supplied.Any(deck => deck?.Name is null || !manifests.ContainsKey(deck.Name)) ||
            supplied.Select(deck => deck!.Name).Distinct(StringComparer.Ordinal).Count() != manifests.Count)
            throw new InvalidDataException("The fixture must contain each of the four stock Commander decks exactly once.");

        var verified = new List<CommanderGateDeck>(supplied.Count);
        foreach (var deck in supplied.OfType<CommanderGateDeck>().OrderBy(deck => deck.Name, StringComparer.Ordinal))
        {
            var canonical = Canonicalize(deck);
            var hash = HashManifest(canonical);
            if (hash != manifests[deck.Name])
                throw new InvalidDataException($"{deck.Name} does not match the stock cards, counts and commander designations.");
            verified.Add(deck with { List = Array.AsReadOnly(canonical) });
        }

        return new StockCommanderLists([.. verified], HashManifestSet(manifests));
    }

    internal static string HashManifestSet(IReadOnlyDictionary<string, string> manifests)
    {
        var manifest = new StringBuilder();
        foreach (var (deck, hash) in manifests.OrderBy(entry => entry.Key, StringComparer.Ordinal))
            manifest.Append(deck).Append('\t').Append(hash).Append('\n');
        return Hash(manifest.ToString());
    }

    internal static string HashManifest(IReadOnlyList<DeckListEntry> canonical)
    {
        var manifest = new StringBuilder();
        foreach (var entry in canonical)
            manifest.Append(entry.Name).Append('\t').Append(entry.Count.ToString(CultureInfo.InvariantCulture))
                .Append('\t').Append(entry.IsCommander ? '1' : '0').Append('\n');
        return Hash(manifest.ToString());
    }

    internal static DeckListEntry[] Canonicalize(CommanderGateDeck deck)
    {
        if (deck.List is null || deck.List.Any(entry => entry is null || entry.Count < 1 ||
                string.IsNullOrWhiteSpace(entry.Name) || entry.Name.IndexOfAny(['\t', '\r', '\n']) >= 0))
            throw new InvalidDataException($"{deck.Name} has an invalid deck list entry.");
        if (deck.List.Sum(entry => (long)entry.Count) != 100)
            throw new InvalidDataException($"{deck.Name} must have exactly 100 cards, including its commander.");

        return deck.List.GroupBy(entry => (entry.Name, entry.IsCommander))
            .Select(group => new DeckListEntry(group.Key.Name, group.Sum(entry => entry.Count), group.Key.IsCommander))
            .OrderBy(entry => entry.Name, StringComparer.Ordinal).ThenBy(entry => entry.IsCommander).ToArray();
    }

    private static string Hash(string manifest) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest)));
}

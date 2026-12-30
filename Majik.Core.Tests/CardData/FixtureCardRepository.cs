using Majik.Core.CardData;

namespace Majik.Core.Tests.CardData;

/// <summary>Cards that are no card of the pool, so they are read from their text: fixtures for tests of that route
/// which no card moved to a definition changes.</summary>
internal sealed class FixtureCardRepository : ICardRepository
{
    public const string InstantName = "Zz Fixture Counter";
    public const string PermanentName = "Zz Fixture Pinger";

    private static readonly CardEntity[] Rows =
    [
        new()
        {
            Name = InstantName,
            ScryfallId = "00000000-0000-0000-0000-000000000001",
            ManaCost = "{U}",
            TypeLine = "Instant",
            OracleText = "Counter target instant or sorcery spell unless its controller pays {1}.",
            IsImplemented = true,
        },
        new()
        {
            Name = PermanentName,
            ScryfallId = "00000000-0000-0000-0000-000000000002",
            ManaCost = "{X}{X}",
            TypeLine = "Artifact Creature — Construct",
            Power = "0",
            Toughness = "0",
            OracleText = "{4}: Put a +1/+1 counter on this creature.\n"
                         + "Remove a +1/+1 counter from this creature: It deals 1 damage to any target.",
            IsImplemented = true,
        },
    ];

    public CardEntity? GetByName(string name) => Array.Find(Rows, row => row.Name == name);

    public IReadOnlyList<CardEntity> GetByNames(IEnumerable<string> names) =>
        [.. names.Select(GetByName).OfType<CardEntity>()];

    public bool IsImplemented(string name) => GetByName(name) is not null;

    public IReadOnlyList<CardEntity> Search(string? q, bool implementedOnly, int limit,
        IReadOnlyList<string>? colors = null, IReadOnlyList<string>? types = null, IReadOnlyList<int>? cmcBuckets = null) => [];

    public void SetImplemented(string name, bool value) { }
}

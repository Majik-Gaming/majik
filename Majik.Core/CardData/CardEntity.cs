using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>
/// In-memory model for a single Scryfall card. Populated from the
/// embedded <c>modern-cards.json.gz</c> resource at startup; one row per
/// distinct card name across the pool (cards Modern, Legacy, Vintage or Commander has, banned ones included). There is no database
/// behind this type — the previous EF-Core entity has been replaced with
/// a plain POCO. See <see cref="EmbeddedCardRepository"/> for the loader.
///
/// Mutability is preserved (settable properties) so test fixtures that
/// hand-construct entities with the property-initializer syntax keep
/// compiling; production code treats instances as immutable once placed
/// in the in-memory dictionary.
/// </summary>
public sealed class CardEntity
{
    /// <summary>Unique Scryfall ID — retained for traceability when
    /// debugging which printing seeded a name; not used by gameplay.</summary>
    public string ScryfallId { get; set; } = "";

    /// <summary>Card name. Case-sensitive collation matches the
    /// dictionary key in <see cref="EmbeddedCardRepository"/>.</summary>
    public string Name { get; set; } = "";

    /// <summary>Mana cost string (e.g. <c>{1}{R}</c>). Null for lands.</summary>
    public string? ManaCost { get; set; }

    /// <summary>Converted mana cost / mana value.</summary>
    public int? Cmc { get; set; }

    /// <summary>Full type line (e.g. <c>Creature — Human Wizard</c>).</summary>
    public string TypeLine { get; set; } = "";

    /// <summary>Oracle text. Parsers walk this at game-start time.</summary>
    public string? OracleText { get; set; }

    /// <summary>Power (creatures). May be <c>*</c>, <c>X</c>, etc.</summary>
    public string? Power { get; set; }

    /// <summary>Toughness (creatures). May be <c>*</c>, <c>X</c>, etc.</summary>
    public string? Toughness { get; set; }

    /// <summary>Loyalty (planeswalkers).</summary>
    public int? Loyalty { get; set; }

    /// <summary>Colors as JSON array string (e.g. <c>["R"]</c>). Empty
    /// array for colorless.</summary>
    public string Colors
    {
        get => PrintedColorsJson ?? "[]";
        set => PrintedColorsJson = value;
    }

    // The seed can omit colors. Preserve that distinction for the physical print.
    internal string? PrintedColorsJson { get; set; } = "[]";

    /// <summary>Color identity as JSON array string.</summary>
    public string ColorIdentity
    {
        get => _colorIdentity;
        set
        {
            _colorIdentity = value;
            Identity = ColorSets.Parse(value);
        }
    }

    private string _colorIdentity = "[]";

    /// <summary>CR 903.4: the card's colour identity, read once from
    /// <see cref="ColorIdentity"/> when the row is loaded. It is the card
    /// data's value (Scryfall's); <c>ColorIdentityByRuleTests</c> recomputes it
    /// by rule over the whole pool. Deck construction reads it
    /// (<see cref="DeckValidator"/>); no rule of play does.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public ColorSet Identity { get; private set; }

    /// <summary>Keywords as JSON array string, consumed by
    /// <see cref="KeywordBinder"/> in place of the keyword lines of the
    /// Oracle text. The loader leaves it empty on purpose: Scryfall's list
    /// (<see cref="ScryfallKeywords"/>) names keyword actions and ability
    /// words too, and has no parameters.</summary>
    public string Keywords { get; set; } = "[]";

    /// <summary>Scryfall's legality per format: format name (<c>modern</c>,
    /// <c>legacy</c>, ...) to <c>legal</c>, <c>restricted</c> or <c>banned</c>.
    /// A format that is not listed does not have the card. Deck construction
    /// reads it through <see cref="LegalityIn"/>. The loader gives an immutable
    /// map that every game and every simulated copy shares.</summary>
    public IReadOnlyDictionary<string, string> Legalities { get; set; } =
        System.Collections.Frozen.FrozenDictionary<string, string>.Empty;

    /// <summary>Whether a deck of <paramref name="format"/> may hold the card.</summary>
    public CardLegality LegalityIn(GameFormat format) =>
        Legalities.GetValueOrDefault(format.Key()) switch
        {
            "legal" => CardLegality.Legal,
            "restricted" => CardLegality.Restricted,
            "banned" => CardLegality.Banned,
            _ => CardLegality.NotLegal,
        };

    /// <summary>
    /// Whether a game of two players lets its owner cast or play this card:
    /// the one answer of the pool, the deck check and the game
    /// (<see cref="CardImplementation.IsPlayableRow"/>). Worked out the first
    /// time it is asked, not as the pool loads; a row built by hand holds
    /// what it was given. A game of more seats refuses more
    /// (<c>CardPlayability.RefusedIn</c>).
    /// </summary>
    public bool IsImplemented
    {
        get
        {
            // One int, so a reader on another thread sees a whole answer.
            if (_playable == 0 && _fromPool) _playable = CardImplementation.IsPlayableRow(this) ? 1 : -1;
            return _playable > 0;
        }
        set => _playable = value ? 1 : -1;
    }

    private int _playable;
    private bool _fromPool;

    /// <summary>
    /// Whether the engine has a factory for the card and no list refuses it by
    /// name, proved in a real game or not. Not whether it can be played
    /// (<see cref="IsImplemented"/>): this is the set a sweep over the engine's
    /// hand-written and bound cards reads.
    /// </summary>
    public bool HasRules { get; private set; }

    /// <summary>Whether the row is another printing of a card the pool has in
    /// a row of its own (a reversible card, "Terror // Terror"): it plays as
    /// that card and is not counted as a second one.</summary>
    public bool IsAnotherPrinting => CanonicalRow is not null;

    /// <summary>Set by the pool as it loads the row.</summary>
    internal void LoadedFromPool(bool hasRules)
    {
        HasRules = hasRules;
        _fromPool = true;
        _playable = 0;
    }

    /// <summary>Scryfall set code of "a printing". Not populated by the
    /// embedded seed (see <see cref="FirstSet"/> and <see cref="LatestSet"/>)
    /// — kept on the POCO so test fixtures that initialize it via
    /// object-initializer syntax continue to compile.</summary>
    public string? Set { get; set; }

    /// <summary>Scryfall collector number. Same rationale as
    /// <see cref="Set"/> — preserved as a non-load-bearing stub.</summary>
    public string? CollectorNumber { get; set; }

    // The fields below describe the card for the card-data tools (the refresh
    // diff, the per-set report), for clients and for the deck check. No rule of
    // play reads them; whether a new card is playable reads FirstReleased and
    // JoinedPool (NewCards).

    /// <summary>Scryfall Oracle id: the same card across printings, errata
    /// and renames.</summary>
    public string? OracleId { get; set; }

    /// <summary>Set code of the release that brought the card: its earliest
    /// paper printing in a core set, expansion or draft set, else in another
    /// product. Scryfall rates legality per card, so for a card older than the
    /// format this is the original set.</summary>
    public string? FirstSet { get; set; }

    /// <summary>Release date of that printing, <c>yyyy-MM-dd</c>.</summary>
    public string? FirstReleased { get; set; }

    /// <summary>Set code of the card's newest printing.</summary>
    public string? LatestSet { get; set; }

    /// <summary>Scryfall layout (<c>normal</c>, <c>transform</c>, <c>saga</c>, ...).</summary>
    public string? Layout { get; set; }

    /// <summary>Scryfall's parsed keyword list: keyword abilities, keyword
    /// actions and ability words, without parameters.</summary>
    public IReadOnlyList<string> ScryfallKeywords { get; set; } = [];

    /// <summary>Date of the refresh that brought the row into the pool,
    /// <c>yyyy-MM-dd</c>; null for a card the pool had before 2026-12-07.</summary>
    public string? JoinedPool { get; set; }

    public IReadOnlyList<string>? ColorIndicator { get; set; }
    public int? Defense { get; set; }

    // Assigned when the seed is indexed. Reversible printings share the ordinary Oracle record.
    internal CardEntity? CanonicalRow { get; set; }
    // Assigned when the seed is indexed: the card data names the pair across three rows.
    internal Majik.Core.Definitions.MeldPair? Meld { get; set; }
    internal string? FaceImportDiagnostic { get; set; }

    /// <summary>Whether the row holds a printed card: every card has a card type (CR 205.2a, 300.1), so a row whose type line
    /// is empty or names none is a stand-in, and a card with a definition is built from the definition alone.</summary>
    internal bool HoldsAPrintedCard => TypeLine.Length > 0 && Print.NamesACardType;

    private Majik.Core.Definitions.CardDefinition? _printedDefinition;
    internal Majik.Core.Definitions.CardDefinition Print => FaceImportDiagnostic is { } error
        ? throw new InvalidDataException(error) : CanonicalRow?.Print ??
        LazyInitializer.EnsureInitialized(ref _printedDefinition, () => SeedFaces.Read(this));

    // Printed data is shared by all objects built from this row (CR 400.7).
    private Lazy<Effects.WouldDieClause?>? _wouldDieClause;
    internal Effects.WouldDieClause? PrintedWouldDieClause =>
        LazyInitializer.EnsureInitialized(ref _wouldDieClause, () => new(() =>
            WouldDieBinder.Parse(Name, OracleText ?? string.Empty))).Value;

    /// <summary>The card's faces; empty for a single-faced card.</summary>
    public IReadOnlyList<CardEntityFace> Faces { get; set; } = [];
}

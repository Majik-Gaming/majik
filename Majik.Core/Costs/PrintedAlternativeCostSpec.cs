using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>What one part of a printed alternative cost does with the objects it takes.</summary>
public enum AlternativeCostAction
{
    /// <summary>Exile cards from the caster's hand.</summary>
    ExileFromHand,
    /// <summary>Discard cards from the caster's hand (CR 701.8).</summary>
    Discard,
    /// <summary>Return permanents the caster controls to their owners' hands.</summary>
    ReturnToHand,
    /// <summary>Sacrifice permanents the caster controls (CR 701.21).</summary>
    Sacrifice,
}

/// <summary>
/// The printed words that say which objects a cost part may take ("green
/// card", "Island", "basic land", "nontoken blue creature", "Eldrazi Spawn").
/// Every named quality must hold; none named means any object.
/// </summary>
public sealed record AlternativeCostFilter(
    ManaColor? Color = null,
    CardType? Type = null,
    Seq<CardSubtype> Subtypes = default,
    bool Basic = false,
    bool Nontoken = false) : IDefinitionData
{
    /// <summary>Whether <paramref name="card"/> is of the printed kind, as it
    /// is now (CR 613: a permanent's types and colours after the layers).</summary>
    public bool Matches(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (Color is { } color
            && !(card is Permanent { IsPresentOnBattlefield: true } permanent
                ? permanent.GetEffectiveColors() : CardColors.GetColors(card)).Contains(color)) return false;
        if (Type is { } type && !CurrentCharacteristics.HasType(card, type)) return false;
        if (!Subtypes.All(s => CurrentCharacteristics.HasSubtype(card, s))) return false;
        if (Basic && !CurrentCharacteristics.HasSupertype(card, CardSupertype.Basic)) return false;
        if (Nontoken && card is Permanent { IsToken: true }) return false;
        return true;
    }
}

/// <summary>
/// One part of a printed alternative cost that takes objects the player
/// chooses: <paramref name="Count"/> objects of <paramref name="Filter"/>,
/// from the hand (<see cref="AlternativeCostAction.ExileFromHand"/>,
/// <see cref="AlternativeCostAction.Discard"/>) or among the permanents the
/// caster controls. <paramref name="ManaValueIsX"/> marks a Shoal's "with mana
/// value X": the one card exiled defines X (CR 107.3b).
/// <paramref name="Words"/> is the part as printed ("exile two green cards
/// from your hand").
/// </summary>
public sealed record AlternativeCostPart(
    AlternativeCostAction Action,
    int Count,
    AlternativeCostFilter Filter,
    string Words,
    bool ManaValueIsX = false) : IDefinitionData
{
    /// <summary>Whether the part takes cards from the hand (else permanents).</summary>
    public bool FromHand => Action is AlternativeCostAction.ExileFromHand or AlternativeCostAction.Discard;
}

/// <summary>When a printed alternative cost may be used.</summary>
public enum AlternativeCostTurn
{
    /// <summary>On any turn.</summary>
    Any,
    /// <summary>"If it's not your turn".</summary>
    NotYours,
    /// <summary>"If it's your turn".</summary>
    Yours,
}

/// <summary>The keyword form of a printed alternative cost.</summary>
public enum AlternativePriceKeyword
{
    /// <summary>CR 702.137a — the mana price allowed after an opponent loses life.</summary>
    Spectacle,
    /// <summary>CR 702.74a — the price linked to the sacrifice-on-entry trigger.</summary>
    Evoke,
    /// <summary>CR 702.117a — the price allowed after a friendly player casts another spell.</summary>
    Surge,
    /// <summary>CR 702.190a–b — a price that returns an unblocked attacker during declare blockers.</summary>
    Sneak,
    /// <summary>CR 702.173a — a price opened by combat damage dealt by the caster's Assassin or commander.</summary>
    Freerunning,
    /// <summary>CR 702.76a — a price opened by the caster's combat damage source sharing a creature type.</summary>
    Prowl,
}

/// <summary>
/// CR 118.9 — a card's printed "You may [cost] rather than pay this spell's
/// mana cost", read from its text (<see cref="PrintedAlternativeCostParser"/>):
/// the mana and life it pays, the parts that take chosen objects, and its
/// condition ("If it's not your turn", "If you control a Swamp"). Card data:
/// it names no object of any game. <see cref="PrintedAlternativeCost"/> is one
/// cast paying it.
/// </summary>
public sealed record PrintedAlternativeCostSpec(
    string Words,
    ManaCost Mana,
    int Life,
    Seq<AlternativeCostPart> Parts,
    AlternativeCostTurn Turn = AlternativeCostTurn.Any,
    CardSubtype? ControlsSubtype = null,
    AlternativePriceKeyword? Keyword = null) : IDefinitionData
{
    /// <summary>Whether a part's chosen card defines X (CR 107.3b).</summary>
    public bool DeclaresX => Parts.Any(p => p.ManaValueIsX);

    /// <summary>The part whose card the offer itself names: the one card of a
    /// colour exiled from hand for pitch evoke, or beside a life payment or a
    /// turn condition (the Force cycle). Each card that pays it is its own way to cast
    /// (CR 601.2b). Null: one offer, and the cast asks what the cost takes.</summary>
    public AlternativeCostPart? NamedPart =>
        Parts is [{ Action: AlternativeCostAction.ExileFromHand, Count: 1, ManaValueIsX: false } part]
        && (Life > 0 || Turn != AlternativeCostTurn.Any || Keyword == AlternativePriceKeyword.Evoke) ? part : null;

    /// <summary>The printed line of this price, its condition first.</summary>
    public string Print()
    {
        if (TurnCastPrice.Of(Keyword) is { } row) return row.Print(this);
        if (Keyword is AlternativePriceKeyword.Evoke) return $"Evoke—{Words}.";

        var condition = Turn switch
        {
            AlternativeCostTurn.NotYours => "If it's not your turn, you",
            AlternativeCostTurn.Yours => "If it's your turn, you",
            _ => ControlsSubtype is { } subtype ? $"If you control a {subtype}, you" : "You",
        };
        return $"{condition} may {char.ToLowerInvariant(Words[0])}{Words[1..]} {PrintedAlternativeCostParser.Phrase}.";
    }

    /// <summary>The condition other than the turn: the caster controls a
    /// permanent of the named subtype, if one is named.</summary>
    public bool ConditionHolds(Player caster) =>
        ControlsSubtype is not { } subtype
        || Majik.Core.Primitives.SacrificeChoice.Controlled(caster).Any(p => CurrentCharacteristics.HasSubtype(p, subtype));
}

/// <summary>
/// Reads a printed alternative cost (CR 118.9) off a card's oracle text. One
/// grammar for every card that prints one:
/// <code>[If &lt;condition&gt;, ]you may &lt;part&gt;[ and &lt;part&gt;]* rather than pay this spell's mana cost[ if &lt;condition&gt;].</code>
/// A part pays mana, pays life, exiles cards of a colour from the hand (a
/// Shoal's "with mana value X" included), discards cards, returns permanents
/// to their owners' hands or sacrifices permanents. A line with a part or a
/// condition outside this grammar is not read (null): the card is then
/// refused (<see cref="CardData.CardImplementation"/>, #4877), never offered in part.
/// </summary>
public static class PrintedAlternativeCostParser
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    /// <summary>The line every printed alternative cost for the card's own
    /// spell has, whatever its parts.</summary>
    public static readonly Regex Line = new(
        @"^(?:(?<pre>[^.\n]+?), )?you may (?<parts>[^.\n]+?) rather than pay this spell's mana cost(?: if (?<post>[^.\n]+?))?\.$",
        Options | RegexOptions.Multiline);

    private static readonly Regex ReminderText = new(@"\s*\([^)]*\)", RegexOptions.CultureInvariant);
    private static readonly Regex PayMana = new(@"^pay (?<mana>(?:\{[^}]+\})+)$", Options);
    private static readonly Regex PayLife = new(@"^pay (?<n>\d+) life$", Options);
    private static readonly Regex ExileFromHand = new(
        @"^exile (?<n>\w+) (?<color>white|blue|black|red|green) cards?(?<x> with mana value X)? from your hand$", Options);
    private static readonly Regex DiscardAndAnother = new(
        @"^discard (?<n>an?) (?<kind>[\w' -]+?) card(?<another> and another card)?$", Options);
    private static readonly Regex Return = new(
        @"^return (?<n>\w+) (?<kind>[\w' -]+?) you control to (?:its|their) owners?'s? hands?$", Options);
    private static readonly Regex Sacrifice = new(@"^sacrifice (?<n>\w+) (?<kind>[\w' -]+)$", Options);
    private static readonly Regex ControlsA = new(@"^(?:if )?you control an? (?<subtype>\w+)$", Options);

    /// <summary>The words every printed alternative cost for the card's own
    /// spell has, whatever its parts and conditions.</summary>
    public const string Phrase = "rather than pay this spell's mana cost";

    /// <summary>The line of <paramref name="oracleText"/> that prints an
    /// alternative cost for the card's own spell (reminder text left out),
    /// read by this grammar or not; null when the card prints none.</summary>
    public static string? LineOf(string? oracleText) =>
        string.IsNullOrEmpty(oracleText) ? null
            : ReminderText.Replace(oracleText, "").Split((char)10)
                .FirstOrDefault(l => l.Contains(Phrase, StringComparison.OrdinalIgnoreCase))?.Trim();

    /// <summary>The alternative cost <paramref name="oracleText"/> prints, or
    /// null when it prints none or one this grammar does not read whole.</summary>
    public static PrintedAlternativeCostSpec? TryParse(string? oracleText)
    {
        if (string.IsNullOrEmpty(oracleText)) return null;
        var line = Line.Match(ReminderText.Replace(oracleText, ""));
        if (!line.Success) return null;

        var turn = AlternativeCostTurn.Any;
        CardSubtype? controls = null;
        foreach (var condition in new[] { line.Groups["pre"], line.Groups["post"] })
        {
            if (!condition.Success) continue;
            var text = condition.Value.Trim();
            if (text.Equals("If it's not your turn", StringComparison.OrdinalIgnoreCase)) turn = AlternativeCostTurn.NotYours;
            else if (text.Equals("If it's your turn", StringComparison.OrdinalIgnoreCase)) turn = AlternativeCostTurn.Yours;
            else if (ControlsA.Match(text) is { Success: true } c
                     && Enum.TryParse<CardSubtype>(c.Groups["subtype"].Value, ignoreCase: false, out var subtype)) controls = subtype;
            else return null;
        }

        var mana = ManaCost.Zero;
        var life = 0;
        var parts = new List<AlternativeCostPart>();
        var words = line.Groups["parts"].Value.Trim();
        // "discard an Island card and another card" is two parts joined by the
        // word that otherwise separates parts.
        var pieces = DiscardAndAnother.IsMatch(words) ? new[] { words } : words.Split(" and ");
        foreach (var raw in pieces)
        {
            var piece = raw.Trim();
            if (PayMana.Match(piece) is { Success: true } m)
            {
                mana = ManaCost.Parse(m.Groups["mana"].Value);
            }
            else if (PayLife.Match(piece) is { Success: true } l)
            {
                life = int.Parse(l.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (ExileFromHand.Match(piece) is { Success: true } e && Number(e.Groups["n"].Value) is { } exiled
                     && Enum.TryParse<ManaColor>(e.Groups["color"].Value, ignoreCase: true, out var color))
            {
                // CR 107.3b — "a card with mana value X": one card, whose mana value is X.
                if (e.Groups["x"].Success && exiled != 1) return null;
                parts.Add(new AlternativeCostPart(AlternativeCostAction.ExileFromHand, exiled,
                    new AlternativeCostFilter(Color: color), piece, ManaValueIsX: e.Groups["x"].Success));
            }
            else if (DiscardAndAnother.Match(piece) is { Success: true } d && Kind(d.Groups["kind"].Value) is { } discarded)
            {
                parts.Add(new AlternativeCostPart(AlternativeCostAction.Discard, 1, discarded,
                    $"discard {d.Groups["n"].Value} {d.Groups["kind"].Value} card"));
                if (d.Groups["another"].Success)
                {
                    parts.Add(new AlternativeCostPart(AlternativeCostAction.Discard, 1, new AlternativeCostFilter(), "discard another card"));
                }
            }
            else if (Return.Match(piece) is { Success: true } r && Number(r.Groups["n"].Value) is { } returned
                     && Kind(r.Groups["kind"].Value) is { } returnedKind)
            {
                parts.Add(new AlternativeCostPart(AlternativeCostAction.ReturnToHand, returned, returnedKind, piece));
            }
            else if (Sacrifice.Match(piece) is { Success: true } s && Number(s.Groups["n"].Value) is { } sacrificed
                     && Kind(s.Groups["kind"].Value) is { } sacrificedKind)
            {
                parts.Add(new AlternativeCostPart(AlternativeCostAction.Sacrifice, sacrificed, sacrificedKind, piece));
            }
            else
            {
                return null;
            }
        }

        // A cost of mana alone ("You may pay {W}{U}{B}{R}{G} rather than pay
        // this spell's mana cost") is not read here: the cards that print one
        // also print what changes when it is paid (the Mastery cycle), or a
        // condition on the turn's events (the Trap cycle).
        if (parts.Count == 0 && life == 0) return null;
        return new PrintedAlternativeCostSpec(
            char.ToUpperInvariant(words[0]) + words[1..], mana, life, new Seq<AlternativeCostPart>(parts), turn, controls);
    }

    internal static PrintedAlternativeCostSpec? TryParseKeyword(string line)
    {
        if (TurnCastPrice.Read(line) is { } turnPrice) return turnPrice;

        const string prefix = "Evoke—Exile a ";
        const string suffix = " card from your hand.";
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || !line.EndsWith(suffix, StringComparison.Ordinal)
            || line.Length <= prefix.Length + suffix.Length)
            return null;

        if (CardData.PrintedCastCostParser.Evoke(line)?.PitchColor is not { } color
            || line != prefix + color.ToString().ToLowerInvariant() + suffix)
            return null;

        var words = line["Evoke—".Length..^1];
        return new PrintedAlternativeCostSpec(words, ManaCost.Zero, 0,
            Seq.Of(new AlternativeCostPart(AlternativeCostAction.ExileFromHand, 1, new AlternativeCostFilter(Color: color),
                "exile" + words["Exile".Length..])), Keyword: AlternativePriceKeyword.Evoke);
    }

    private static int? Number(string word) => word.ToLowerInvariant() switch
    {
        "a" or "an" or "one" => 1,
        "two" => 2,
        "three" => 3,
        "four" => 4,
        "five" => 5,
        "six" => 6,
        _ => null,
    };

    /// <summary>"nontoken blue creature", "Mountains", "basic land", "Eldrazi
    /// Spawn", "artifacts": every word must be read, else null.</summary>
    private static AlternativeCostFilter? Kind(string phrase)
    {
        ManaColor? color = null;
        CardType? type = null;
        var subtypes = new List<CardSubtype>();
        bool basic = false, nontoken = false;
        foreach (var word in phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var lower = word.ToLowerInvariant();
            if (lower == "nontoken") nontoken = true;
            else if (lower == "basic") basic = true;
            else if (lower == "permanent" || lower == "permanents") { }
            else if (lower is "white" or "blue" or "black" or "red" or "green")
                color = Enum.Parse<ManaColor>(word, ignoreCase: true);
            else if (CardTypeOf(lower) is { } t) type = t;
            // A subtype is printed capitalised; a plural drops its "s".
            else if (char.IsUpper(word[0]) && Subtype(word) is { } subtype) subtypes.Add(subtype);
            else return null;
        }
        return new AlternativeCostFilter(color, type, new Seq<CardSubtype>(subtypes), basic, nontoken);
    }

    private static CardType? CardTypeOf(string lower) => lower switch
    {
        "creature" or "creatures" => CardType.Creature,
        "artifact" or "artifacts" => CardType.Artifact,
        "land" or "lands" => CardType.Land,
        "enchantment" or "enchantments" => CardType.Enchantment,
        _ => null,
    };

    private static CardSubtype? Subtype(string word) =>
        Enum.TryParse<CardSubtype>(word, ignoreCase: false, out var exact) && Enum.IsDefined(exact) ? exact
        : word.EndsWith('s') && Enum.TryParse<CardSubtype>(word[..^1], ignoreCase: false, out var singular) && Enum.IsDefined(singular) ? singular
        : null;
}

using System.Collections.Immutable;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 118.9, 601.2b. A keyword's alternative price and the turn fact that opens it.</summary>
/// <remarks>
/// A zone permission without a price of its own shows these prices beside the mana cost (CR 118.9a).
/// Sneak's spell keeps the defender of the attacker that paid, and its permanent enters tapped and attacking it (CR 702.190b).
/// Freerunning and prowl read each hit as it was dealt: a game that builds such a card keeps the source's controller, creature
/// types and commander status with the turn's damage, in forks too, until the turn ends (CR 702.76a, 702.173a).
/// </remarks>
internal sealed record TurnCastPrice(
    AlternativePriceKeyword Keyword, string Kind, string Id,
    Func<ICard?, Player, IReadOnlyList<Player>, TurnState?, bool> Opens,
    StepStateType? Window = null, string? ReturnWords = null,
    Func<Permanent, Player, bool>? CanReturn = null,
    AlternativeCostPart? NonManaReturn = null)
{
    /// <summary>What the price brings to the permanent the spell becomes, beside its end step.</summary>
    internal PriceBrings Brings { get; init; }

    /// <summary>What happens to that permanent at the next end step (CR 702.109a, 702.152a, 702.185a).</summary>
    internal PaidAtNextEndStep AtNextEndStep { get; init; }

    /// <summary>CR 702.185a. Warp is paid from the hand alone; every other price wherever the card may be cast from.</summary>
    internal bool HandOnly { get; init; }

    /// <summary>CR 702.74a. The price may be a card of one color exiled from the hand.</summary>
    internal bool PitchesACard { get; init; }

    private static readonly ImmutableArray<TurnCastPrice> Rows =
    [
        // CR 702.137a, 800.4i. Historical loss still counts even if the opponent left.
        new(AlternativePriceKeyword.Spectacle, "Spectacle", "spectacle",
            static (_, you, seats, _) => seats.Any(p => ContextOpponents.AreOpposed(you, p) && p.LifeLostThisTurn > 0)),
        // CR 702.117a. Copies that were not cast do not enter the turn's cast tally.
        new(AlternativePriceKeyword.Surge, "Surge", "surge",
            static (_, you, seats, turn) => turn is not null && (turn.SpellsCastByPlayer(you) > 0
                || seats.Any(p => p.Id != you.Id && !ContextOpponents.AreOpposed(you, p)
                    && turn.SpellsCastByPlayer(p) > 0))),
        // CR 702.190a, 509.1h. The ability's own casting window is after the block declaration.
        new(AlternativePriceKeyword.Sneak, "Sneak", "sneak", static (_, _, _, _) => true,
            StepStateType.DeclareBlockers, "return an unblocked attacker you control to its owner's hand",
            ReturnUnblockedAttackerCost.CanReturn),
        // CR 702.173a, 702.76a. Read the source's creature types and controller at the hit.
        new(AlternativePriceKeyword.Freerunning, "Freerunning", "freerunning",
            static (card, you, _, turn) => card is not null
                && turn?.PaidByCombatDamage(you, card, AlternativePriceKeyword.Freerunning) == true,
            NonManaReturn: new(AlternativeCostAction.ReturnToHand, 1, new(Color: ManaColor.Blue, Type: CardType.Creature),
                "return a blue creature you control to its owner's hand")),
        new(AlternativePriceKeyword.Prowl, "Prowl", "prowl",
            static (card, you, _, turn) => card is not null
                && turn?.PaidByCombatDamage(you, card, AlternativePriceKeyword.Prowl) == true),
        // CR 702.74a, 702.109a, 702.152a, 702.185a. Open at every time the card could be cast.
        new(AlternativePriceKeyword.Evoke, "Evoke", "evoke", Always)
        { Brings = PriceBrings.SacrificedAsItEnters, PitchesACard = true },
        new(AlternativePriceKeyword.Dash, "Dash", "dash", Always)
        { Brings = PriceBrings.Haste, AtNextEndStep = PaidAtNextEndStep.ReturnsToHand },
        new(AlternativePriceKeyword.Blitz, "Blitz", "blitz", Always)
        { Brings = PriceBrings.Haste | PriceBrings.DrawsWhenItDies, AtNextEndStep = PaidAtNextEndStep.IsSacrificed },
        new(AlternativePriceKeyword.Warp, "Warp", "warp", Always)
        { AtNextEndStep = PaidAtNextEndStep.IsExiledForLater, HandOnly = true },
    ];

    private static bool Always(ICard? card, Player you, IReadOnlyList<Player> seats, TurnState? turn) => true;

    internal static TurnCastPrice? Of(AlternativePriceKeyword? keyword)
    {
        foreach (var row in Rows)
            if (row.Keyword == keyword) return row;
        return null;
    }

    internal static TurnCastPrice? ReadKind(string line)
    {
        foreach (var row in Rows)
            if (line.StartsWith(row.Kind, StringComparison.Ordinal) && line.Length > row.Kind.Length
                && line[row.Kind.Length] is ' ' or '—') return row;
        return null;
    }

    internal static PrintedAlternativeCostSpec? Read(string line)
    {
        if (ReadKind(line) is not { } row) return null;
        if (row.NonManaReturn is { } part && line == row.PrintReturn(part))
            return row.Price(ManaCost.Zero) with { Parts = Seq.Of(part) };
        if (row.PitchesACard && row.ReadPitch(line) is { } pitch) return pitch;
        var text = line[(row.Kind.Length + 1)..];
        var life = 0;
        var discards = false;
        // "Blitz—{2}{B}{B}, Pay 2 life." A price with a part that is not mana is printed behind a dash.
        if (line[row.Kind.Length] == '—' && text.EndsWith(DiscardEnd, StringComparison.Ordinal))
        {
            discards = true;
            text = text[..^DiscardEnd.Length];
        }
        else if (line[row.Kind.Length] == '—')
        {
            var at = text.IndexOf(PayLife, StringComparison.Ordinal);
            if (at < 0 || !text.EndsWith(LifeEnd, StringComparison.Ordinal)
                || !int.TryParse(text[(at + PayLife.Length)..^LifeEnd.Length], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out life) || life == 0) return null;
            text = text[..at];
        }
        if (!text.StartsWith('{') || !text.EndsWith('}')) return null;
        try
        {
            var price = row.Price(ManaCost.Parse(text)) with { Life = life };
            if (discards) price = price with { Parts = Seq.Of(DiscardACard) };
            return line == row.Print(price) ? price : null;
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            return null;
        }
    }

    private const string PayLife = ", Pay ";
    private const string LifeEnd = " life.";
    private const string DiscardEnd = ", Discard a card.";
    private static readonly AlternativeCostPart DiscardACard = new(AlternativeCostAction.Discard, 1, new(), "discard a card");

    // CR 702.74a. "Evoke—Exile a black card from your hand."
    private PrintedAlternativeCostSpec? ReadPitch(string line)
    {
        foreach (var (word, color) in PitchColors)
        {
            var words = $"Exile a {word} card from your hand";
            if (line == $"{Kind}—{words}.")
                return new(words, ManaCost.Zero, 0, Seq.Of(new AlternativeCostPart(AlternativeCostAction.ExileFromHand, 1,
                    new AlternativeCostFilter(Color: color), "exile" + words["Exile".Length..])), Keyword: Keyword);
        }
        return null;
    }

    private static readonly ImmutableArray<(string Word, ManaColor Color)> PitchColors =
        [("white", ManaColor.White), ("blue", ManaColor.Blue), ("black", ManaColor.Black), ("red", ManaColor.Red),
            ("green", ManaColor.Green)];

    // The words that open a printed line of a price that changes the permanent or its end step.
    private static readonly ImmutableArray<string> PermanentPriceWords =
        [.. Rows.Where(row => row.Brings != PriceBrings.Nothing || row.AtNextEndStep != PaidAtNextEndStep.Stays)
            .Select(row => row.Kind)];

    /// <summary>The evoke, dash, blitz or warp price <paramref name="oracle"/> prints on a line of its own (reminder text
    /// left out), or null. For a card built by its own factory: a definition carries the price as data.</summary>
    internal static PrintedAlternativeCostSpec? PermanentPriceOf(string? oracle)
    {
        if (string.IsNullOrEmpty(oracle)) return null;
        var printed = false;
        foreach (var word in PermanentPriceWords) printed |= oracle.Contains(word, StringComparison.Ordinal);
        if (!printed) return null;
        foreach (var raw in oracle.Split('\n'))
        {
            var line = raw.IndexOf(" (", StringComparison.Ordinal) is var reminder and >= 0 ? raw[..reminder] : raw;
            if (Read(line.TrimEnd()) is { Keyword: { } keyword } price
                && Of(keyword) is { } row && PermanentPriceWords.Contains(row.Kind)) return price;
        }
        return null;
    }

    internal PrintedAlternativeCostSpec Price(ManaCost mana) => new("", mana, 0,
        ReturnWords is { } words
            ? Seq.Of(new AlternativeCostPart(AlternativeCostAction.ReturnToHand, 1, new(Type: CardType.Creature), words))
            : [], Keyword: Keyword);

    internal bool WindowIsOpen(GameContext context, Player caster) =>
        Window is null || context.CurrentPhase == Window && ReferenceEquals(context.ActivePlayer, caster);

    internal static bool OpensTiming(ICard card, GameContext context) =>
        Of(On(card)?.Keyword) is { Window: not null } price && price.WindowIsOpen(context, context.Self);

    private string PrintReturn(AlternativeCostPart part) =>
        $"{Kind}—{char.ToUpperInvariant(part.Words[0])}{part.Words[1..]}.";

    internal string Print(PrintedAlternativeCostSpec price) =>
        NonManaReturn is not null && price.Parts is [var part] ? PrintReturn(part)
        : price.Parts is [{ Action: AlternativeCostAction.Discard }] ? $"{Kind}—{price.Mana.ToBraceString()}{DiscardEnd}"
        : PitchesACard && price.Parts.Count > 0 ? $"{Kind}—{price.Words}."
        : price.Life > 0 ? $"{Kind}—{price.Mana.ToBraceString()}, Pay {price.Life} life."
        : $"{Kind} {price.Mana.ToBraceString()}";

    internal string OfferPrice(PrintedAlternativeCostSpec price) => ReturnWords is { } words
        ? $"{price.Print()} and {words}" : price.Print();

    internal static PrintedAlternativeCostSpec? On(ICard card) => (card as Card)?.PrintedTurnPrice;

    internal static bool ManaOnly(IAlternativeCost? cost) =>
        cost is PrintedAlternativeCost { Spec: { Parts.Count: 0, Keyword: { } keyword } } && Of(keyword) is not null;

    internal static PrintedAlternativeCost? For(ICard card, IReadOnlyList<Player> players, TurnState? turn) =>
        On(card) is { } spec ? spec.Keyword switch
        {
            AlternativePriceKeyword.Spectacle => new SpectacleAlternativeCost(spec.Mana, players),
            AlternativePriceKeyword.Surge when turn is not null => new SurgeAlternativeCost(spec.Mana, turn),
            _ => PrintedAlternativeCost.For(spec),
        } : null;
}

/// <summary>What paying a keyword's price brings to the permanent (CR 702.74a, 702.109a, 702.152a).</summary>
[Flags]
internal enum PriceBrings : byte
{
    Nothing = 0,
    Haste = 1,
    DrawsWhenItDies = 2,
    SacrificedAsItEnters = 4,
}

/// <summary>What the spell has done to its permanent at the next end step (CR 702.109a, 702.152a, 702.185a).</summary>
internal enum PaidAtNextEndStep : byte
{
    Stays,
    ReturnsToHand,
    IsSacrificed,
    IsExiledForLater,
}

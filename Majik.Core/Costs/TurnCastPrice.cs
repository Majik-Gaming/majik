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
internal sealed record TurnCastPrice(
    AlternativePriceKeyword Keyword, string Kind, string Id,
    Func<Player, IReadOnlyList<Player>, TurnState?, bool> Opens,
    StepStateType? Window = null, string? ReturnWords = null,
    Func<Permanent, Player, bool>? CanReturn = null)
{
    private static readonly ImmutableArray<TurnCastPrice> Rows =
    [
        // CR 702.137a, 800.4i. Historical loss still counts even if the opponent left.
        new(AlternativePriceKeyword.Spectacle, "Spectacle", "spectacle",
            static (you, seats, _) => seats.Any(p => ContextOpponents.AreOpposed(you, p) && p.LifeLostThisTurn > 0)),
        // CR 702.117a. Copies that were not cast do not enter the turn's cast tally.
        new(AlternativePriceKeyword.Surge, "Surge", "surge",
            static (you, seats, turn) => turn is not null && (turn.SpellsCastByPlayer(you) > 0
                || seats.Any(p => p.Id != you.Id && !ContextOpponents.AreOpposed(you, p)
                    && turn.SpellsCastByPlayer(p) > 0))),
        // CR 702.190a, 509.1h. The ability's own casting window is after the block declaration.
        new(AlternativePriceKeyword.Sneak, "Sneak", "sneak", static (_, _, _) => true,
            StepStateType.DeclareBlockers, "return an unblocked attacker you control to its owner's hand",
            ReturnUnblockedAttackerCost.CanReturn),
    ];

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
        var text = line[(row.Kind.Length + 1)..];
        if (!text.StartsWith('{') || !text.EndsWith('}')) return null;
        try
        {
            var mana = ManaCost.Parse(text);
            return line == $"{row.Kind} {mana.ToBraceString()}" ? row.Price(mana) : null;
        }
        catch (Exception error) when (error is FormatException or OverflowException)
        {
            return null;
        }
    }

    internal PrintedAlternativeCostSpec Price(ManaCost mana) => new("", mana, 0,
        ReturnWords is { } words
            ? Seq.Of(new AlternativeCostPart(AlternativeCostAction.ReturnToHand, 1, new(Type: CardType.Creature), words))
            : [], Keyword: Keyword);

    internal bool WindowIsOpen(GameContext context, Player caster) =>
        Window is null || context.CurrentPhase == Window && ReferenceEquals(context.ActivePlayer, caster);

    internal string OfferPrice(PrintedAlternativeCostSpec price) => ReturnWords is { } words
        ? $"{price.Print()} and {words}" : price.Print();

    internal static PrintedAlternativeCostSpec? On(ICard card) => (card as Card)?.PrintedTurnPrice;

    internal static PrintedAlternativeCost? For(ICard card, IReadOnlyList<Player> players, TurnState? turn) =>
        On(card) is { } spec ? spec.Keyword switch
        {
            AlternativePriceKeyword.Spectacle => new SpectacleAlternativeCost(spec.Mana, players),
            AlternativePriceKeyword.Surge when turn is not null => new SurgeAlternativeCost(spec.Mana, turn),
            _ => PrintedAlternativeCost.For(spec),
        } : null;
}

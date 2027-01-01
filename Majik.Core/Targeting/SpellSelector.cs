using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Spells;

namespace Majik.Core.Targeting;

/// <summary>
/// The spells on the stack that match <paramref name="Filter"/>, any player's (CR 112.1, 115.1a): "creature spell", "blue
/// instant spell", "spell with mana value 2 or less". The filter is read from the spell as it is on the stack: the face it was
/// cast as (CR 709.3, 720.3b), a copy's own values and controller (CR 707.10), and its announced X (CR 202.3e). It answers for
/// the choice of a target, for a new target, and for the recheck as the spell or ability resolves (CR 601.2c, 115.7, 608.2b).
/// </summary>
internal sealed record SpellSelector : Selector
{
    internal SpellSelector(ObjectFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!Describes(filter)) throw new ArgumentException($"A spell on the stack is not described by {filter}.", nameof(filter));
        Filter = filter;
    }

    internal ObjectFilter Filter { get; }

    /// <summary>Whether the announced X says which spells these are ("spell with mana value X").</summary>
    internal override bool ReadsAnnouncedX => Reads(Filter);

    public override IReadOnlyList<object> Select(SelectorView view) =>
        [.. view.Game.Stack.OnStack().Where(spell => Matches(spell, view.Viewer, view.X))];

    /// <summary>Whether <paramref name="candidate"/> is a spell this names, for <paramref name="you"/>. <paramref name="x"/> is
    /// the X of the spell or ability that targets it: with none announced yet, "mana value X" leaves every value open
    /// (CR 601.2b-c).</summary>
    internal bool Matches(object candidate, Player you, int? x) =>
        candidate is ISpell { Card: not null } spell && Matches(Filter, spell, you, x);

    private static bool Matches(ObjectFilter filter, ISpell spell, Player you, int? x) => filter switch
    {
        ObjectFilter.AnyObject => true,
        ObjectFilter.And(var a, var b) => Matches(a, spell, you, x) && Matches(b, spell, you, x),
        ObjectFilter.Or(var a, var b) => Matches(a, spell, you, x) || Matches(b, spell, you, x),
        ObjectFilter.Not(var a) => !Matches(a, spell, you, x),
        ObjectFilter.HasCardType(var type) => CurrentCharacteristics.HasType(spell.Card, type),
        ObjectFilter.HasCardSubtype(var subtype) => CurrentCharacteristics.HasSubtype(spell.Card, subtype),
        ObjectFilter.HasCardSupertype(var supertype) => CurrentCharacteristics.HasSupertype(spell.Card, supertype),
        ObjectFilter.IsHistoricObject => HistoricCharacteristics.Matches(spell.Card),
        ObjectFilter.HasColor(var color) => CurrentCharacteristics.Colors(spell).Contains(color),
        ObjectFilter.ColorsCounted counted => counted.Includes(Colors(spell)),
        // CR 109.5: a copy's controller is the player who put it on the stack, not its card's.
        ObjectFilter.ControlledByYou => ReferenceEquals(spell.Controller, you),
        ObjectFilter.ControlledByAnOpponent => spell.Controller is { IsInGame: true } other
            && (you.Game?.AreOpponents(you.Id, other.Id) ?? !ReferenceEquals(you, other)),
        ObjectFilter.SpellManaValue value => (value.Value ?? x) is not { } bound
            || value.Includes(Rules.SpellManaValue.Of(spell), bound),
        _ => throw new NotSupportedException($"A spell on the stack is not described by {filter}."),
    };

    private static int Colors(ISpell spell)
    {
        var colors = CurrentCharacteristics.Colors(spell);
        return ObjectFilter.ColorsCounted.Colors.Count(colors.Contains);
    }

    private static bool Reads(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => Reads(a) || Reads(b),
        ObjectFilter.Or(var a, var b) => Reads(a) || Reads(b),
        ObjectFilter.Not(var a) => Reads(a),
        ObjectFilter.SpellManaValue value => value.Value is null,
        _ => false,
    };

    // Refused as the filter is made, so that no game meets a kind this can't read.
    private static bool Describes(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var a, var b) => Describes(a) && Describes(b),
        ObjectFilter.Or(var a, var b) => Describes(a) && Describes(b),
        ObjectFilter.Not(var a) => Describes(a),
        ObjectFilter.AnyObject or ObjectFilter.HasCardType or ObjectFilter.HasCardSubtype or ObjectFilter.HasCardSupertype
            or ObjectFilter.IsHistoricObject or ObjectFilter.HasColor or ObjectFilter.ColorsCounted or ObjectFilter.ControlledByYou or ObjectFilter.ControlledByAnOpponent
            or ObjectFilter.SpellManaValue => true,
        _ => false,
    };
}

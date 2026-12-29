using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The keyword a static ability gives to the spells it names (CR 702.85 cascade).</summary>
public enum GrantedSpellKeyword { Cascade }

/// <summary>Where the spell was cast from, for a grant that names it (CR 601.2, 400.1): "from your hand".
/// <see cref="Any"/> is a grant that names no zone.</summary>
public enum SpellOrigin { Hand, Any, Exile }

/// <summary>Which of the caster's matching casts in a turn a grant is given to.</summary>
public enum SpellGrantOrdinal
{
    /// <summary>Every one.</summary>
    Every,

    /// <summary>"The first spell you cast each turn that mana from a Treasure was spent to cast": a cast that spent such
    /// mana, when the caster has cast no other spell this turn that did (CR 601.2h-i).</summary>
    FirstPaidWithTreasureManaEachTurn,

    /// <summary>The first cast this turn from the origin the grant names.</summary>
    FirstEachTurn,
}

/// <summary>
/// A static ability of a permanent that gives a keyword to the spells its controller casts, "[Spells] you cast from
/// [where] have [keyword]." (CR 604.1, 702.85a). It is not a grant to the card: it modifies the spell as it is
/// cast. When a spell becomes cast (CR 601.2i), after its costs are paid, every such ability the caster controls and that
/// the permanent still has then (CR 613.1f) adds <see cref="Instances"/> instance(s) of the keyword to that spell if the
/// spell matches <see cref="Filter"/> and was cast from <see cref="From"/>. A spell with an ability from another
/// source, or from the card's own printed text, has one more instance for each (CR 702.85c). What the instance does is
/// the keyword's own trigger (<see cref="Keywords.CascadeHelper"/>), which a source leaving afterwards does not undo
/// (CR 113.7a).
/// <para>"You" is the controller of the permanent now (CR 109.5), so a spell cast by anyone else gets nothing, and the
/// grant follows control. The spell is read as it is proposed and paid for (CR 601.2a): its types, its colors and its
/// X. A copy of a spell is not cast (CR 707.10), and a spell cast without being in a hand, such as the one a cascade
/// casts from exile, is not "from your hand". An <see cref="Ordinal"/> other than <see cref="SpellGrantOrdinal.Every"/>
/// reads the turn's casts, whether or not the source was on the battlefield for the earlier ones.</para>
/// </summary>
/// <param name="Filter">The spells that qualify. Only the filters that read the spell alone are accepted.</param>
/// <param name="From">The zone the spell is cast from.</param>
/// <param name="Granted">The keyword given.</param>
/// <param name="Instances">How many separate instances of it (CR 702.85c); the printed text gives one.</param>
/// <param name="Ordinal">Which of the caster's matching casts this turn.</param>
public sealed record StaticSpellKeywordGrantDef(
    CostSpellFilter Filter, SpellOrigin From, GrantedSpellKeyword Granted, int Instances = 1,
    SpellGrantOrdinal Ordinal = SpellGrantOrdinal.Every, int? MinimumManaValue = null,
    QuantityDef? MaximumManaValue = null, bool DuringYourTurn = false) : FrameDef
{
    /// <summary>The runtime ability. It holds only the record: no game, no player, no source.</summary>
    internal sealed class Grant(StaticSpellKeywordGrantDef definition) : FrameBuildContext.StaticAbility
    {
        internal StaticSpellKeywordGrantDef Definition { get; } = definition;
    }

    internal override void Materialize(FrameBuildContext context)
    {
        ArgumentNullException.ThrowIfNull(Filter);
        ArgumentOutOfRangeException.ThrowIfLessThan(Instances, 1);
        if (!ReadsTheSpellAlone(Filter))
            throw new NotSupportedException($"A spell keyword grant reads the spell alone: {Filter}");
        context.WhileOnBattlefield(this, new Grant(this), (source, ability) => () =>
        {
            var layers = source.ActiveEffects ?? source.Controller?.Game?.Services.Effects;
            return layers is null ? static () => { } : layers.RegisterSpellKeywordGrant(source, (Grant)ability);
        });
    }

    internal static bool ReadsTheSpellAlone(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Any or CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Supertype or CostSpellFilter.Color
            or CostSpellFilter.Commander or CostSpellFilter.Historic or CostSpellFilter.PermanentCard
            or CostSpellFilter.Monocolored or CostSpellFilter.Multicolored => true,
        CostSpellFilter.Except except => ReadsTheSpellAlone(except.Filter),
        CostSpellFilter.Both both => ReadsTheSpellAlone(both.Left) && ReadsTheSpellAlone(both.Right),
        CostSpellFilter.Either either => ReadsTheSpellAlone(either.Left) && ReadsTheSpellAlone(either.Right),
        _ => false,
    };

    /// <summary>Whether this grant gives <paramref name="spell"/>, cast from <paramref name="castFrom"/>, its keyword.</summary>
    internal bool Gives(Spells.ISpell spell, ZoneType castFrom, Player caster, Game.GameContext view)
    {
        if (From == SpellOrigin.Hand && castFrom != ZoneType.Hand
            || From == SpellOrigin.Exile && castFrom != ZoneType.Exile
            || DuringYourTurn && !ReferenceEquals(view.ActivePlayer, caster)) return false;

        var turn = view.TurnState;
        if (Ordinal == SpellGrantOrdinal.FirstPaidWithTreasureManaEachTurn
            && (spell is not Spells.Spell { ManaSpent.Treasure: > 0 } || turn?.HasCastWithTreasureMana(caster) == true))
            return false;
        if (Ordinal == SpellGrantOrdinal.FirstEachTurn && (From == SpellOrigin.Exile
            ? turn?.HasCastFromExile(caster) == true : caster.SpellsCastThisTurn > 0)) return false;

        if (MinimumManaValue is { } min && Rules.SpellManaValue.Of(spell) < min
            || MaximumManaValue is { } max && Rules.SpellManaValue.Of(spell) > max.For(caster)) return false;

        IReadOnlySet<ValueObjects.ManaColor>? colors = null;
        return Filter.Matches(spell.Card, ref colors);
    }
}

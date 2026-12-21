using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>The keyword a static ability gives to the spells it names (CR 702.85 cascade).</summary>
public enum GrantedSpellKeyword { Cascade }

/// <summary>Where the spell was cast from, for a grant that names it (CR 601.2, 400.1): "from your hand".</summary>
public enum SpellOrigin { Hand }

/// <summary>
/// A static ability of a permanent that gives a keyword to the spells its controller casts, "[Spells] you cast from
/// [where] have [keyword]." (CR 604.1, 702.85a). It is not a grant to the card: it modifies the spell as it is
/// cast. When a spell becomes cast (CR 601.2i), after its costs are paid, every such ability the caster controls and that
/// the permanent still has then (CR 613.1f) adds <see cref="Instances"/> instance(s) of the keyword to that spell if the
/// spell matches <see cref="Filter"/> and was cast from <see cref="From"/>. A spell with an ability from another
/// source, or from the card's own printed text, has one more instance for each (CR 702.85b). What the instance does is
/// the keyword's own trigger (<see cref="Keywords.CascadeHelper"/>), which a source leaving afterwards does not undo
/// (CR 113.7a).
/// <para>"You" is the controller of the permanent now (CR 109.5), so a spell cast by anyone else gets nothing, and the
/// grant follows control. The spell is read as it is proposed and paid for (CR 601.2a): its types, its colors and its
/// X. A copy of a spell is not cast (CR 707.10), and a spell cast without being in a hand, such as the one a cascade
/// casts from exile, is not "from your hand".</para>
/// </summary>
/// <param name="Filter">The spells that qualify. Only the filters that read the spell alone are accepted.</param>
/// <param name="From">The zone the spell is cast from.</param>
/// <param name="Granted">The keyword given.</param>
/// <param name="Instances">How many separate instances of it (CR 702.85b); the printed text gives one.</param>
public sealed record StaticSpellKeywordGrantDef(
    CostSpellFilter Filter, SpellOrigin From, GrantedSpellKeyword Granted, int Instances = 1) : FrameDef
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
        context.Add(new Grant(this));
    }

    private static bool ReadsTheSpellAlone(CostSpellFilter filter) => filter switch
    {
        CostSpellFilter.Type or CostSpellFilter.Subtype or CostSpellFilter.Supertype or CostSpellFilter.Color => true,
        CostSpellFilter.Except except => ReadsTheSpellAlone(except.Filter),
        CostSpellFilter.Both both => ReadsTheSpellAlone(both.Left) && ReadsTheSpellAlone(both.Right),
        CostSpellFilter.Either either => ReadsTheSpellAlone(either.Left) && ReadsTheSpellAlone(either.Right),
        _ => false,
    };

    /// <summary>Whether this grant gives <paramref name="spell"/>, cast from <paramref name="castFrom"/>, its keyword.</summary>
    internal bool Gives(ICard spell, ZoneType castFrom)
    {
        if (From == SpellOrigin.Hand && castFrom != ZoneType.Hand) return false;
        IReadOnlySet<ValueObjects.ManaColor>? colors = null;
        return Filter.Matches(spell, ref colors);
    }
}

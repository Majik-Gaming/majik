using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 101.4, 121.2c, 701.24 — shuffle the whole named zones and optionally specify a redraw.</summary>
internal sealed class ShuffleRedrawSpellRow : SpellInstructionRow
{
    private const string Self = "shuffle your ";
    private const string Everyone = "each player shuffles their ";
    private const string Opponents = "each opponent shuffles their ";
    private const string Target = "target player shuffles their ";
    private const string ThatMany = "that many cards";

    internal override string Id => "shuffle-redraw";
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Shuffle your ", StringComparison.Ordinal)
        || paragraph.StartsWith("Each player shuffles their ", StringComparison.Ordinal)
        || paragraph.StartsWith("Each opponent shuffles their ", StringComparison.Ordinal)
        || paragraph.StartsWith("Target player shuffles their ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        var text = words.Text.AsSpan();
        var start = text.StartsWith(Self, StringComparison.Ordinal) ? Self
            : text.StartsWith(Everyone, StringComparison.Ordinal) ? Everyone
            : text.StartsWith(Opponents, StringComparison.Ordinal) ? Opponents
            : text.StartsWith(Target, StringComparison.Ordinal) ? Target : null;
        if (start is null) return null;

        var body = text[start.Length..];
        var end = start == Self ? " into your library" : " into their library";
        var split = body.IndexOf(end, StringComparison.Ordinal);
        if (split < 0) return null;
        var from = body[..split] switch
        {
            "hand" => ShuffleSources.Hand,
            "graveyard" => ShuffleSources.Graveyard,
            "hand and graveyard" or "graveyard and hand" => ShuffleSources.HandAndGraveyard,
            _ => (ShuffleSources?)null,
        };
        if (from is null) return null;

        var tail = body[(split + end.Length)..];
        var join = start == Self ? ", then draw " : ", then draws ";
        int? count = 0;
        if (!tail.IsEmpty)
        {
            if (!tail.StartsWith(join, StringComparison.Ordinal)) return null;
            var drawn = tail[join.Length..];
            if (drawn.SequenceEqual(ThatMany)) count = null;
            else if (CardCount.Read(drawn) is { } fixedCount) count = fixedCount;
            else return null;
        }

        Drawers? who = start switch
        {
            Everyone => new Drawers.Each(DamagedPlayers.Each),
            Opponents => new Drawers.Each(DamagedPlayers.Opponents),
            Target => new Drawers.Target(grammar.DeclareTarget(TargetSpec.Player())),
            _ => null,
        };
        return new EffectDef.ShuffleRedraw(who, from.Value, count);
    }

    internal override bool Accepts(SpellDef spell) => spell is { Effect: EffectDef.ShuffleRedraw shuffle }
        && (shuffle.Who switch
        {
            null or Drawers.Each => spell.Targets.Count == 0,
            Drawers.Target { Slot: 0 } => spell.Targets is [var target] && target == TargetSpec.Player(),
            _ => false,
        })
        && (shuffle.Count is null or 0 || CardCount.Words(shuffle.Count.Value) is not null);

    internal override string Canonical(string words) =>
        words.Replace("graveyard and hand", "hand and graveyard", StringComparison.Ordinal);

    internal override string Render(SpellDef spell)
    {
        var shuffle = (EffectDef.ShuffleRedraw)spell.Effect;
        var start = shuffle.Who switch
        {
            Drawers.Target => Target,
            Drawers.Each { Group: DamagedPlayers.Each } => Everyone,
            Drawers.Each => Opponents,
            _ => Self,
        };
        var from = shuffle.From switch
        {
            ShuffleSources.Hand => "hand",
            ShuffleSources.Graveyard => "graveyard",
            _ => "hand and graveyard",
        };
        var end = start == Self ? " into your library" : " into their library";
        var join = start == Self ? ", then draw " : ", then draws ";
        return start + from + end + (shuffle.Count == 0 ? "" : join
            + (shuffle.Count is int n ? CardCount.Words(n) : ThatMany));
    }
}

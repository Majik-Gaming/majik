using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The game defines X as the spell is cast, fixing the maximum before targets are chosen (CR 601.2c, 707.10).</summary>
internal sealed class CastCountedReturnSpellRow : SpellInstructionRow
{
    private const string Head = "return ";
    private const string Destination = " to their owners' hands";
    private const string AsCast = " as you cast this spell";

    internal override string Id => "cast-counted-return";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return up to X target ", StringComparison.Ordinal)
        && paragraph.EndsWith(AsCast + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        if (!words.Text.StartsWith(Head, StringComparison.Ordinal) || !words.Text.EndsWith(AsCast, StringComparison.Ordinal)) return null;
        var at = words.Text.LastIndexOf(Destination + CountedSentence.WhereX, StringComparison.Ordinal);
        if (at < Head.Length) return null;
        var targets = words.Text[Head.Length..^AsCast.Length].Remove(at - Head.Length, Destination.Length);
        if (grammar.Read<TargetSpec>(NodeKind.Filter, words with { Text = targets }) is not { } target || !Counted(target)) return null;
        return new EffectDef.ReturnToOwnersHand(new Affected.Target(grammar.DeclareTarget(target), Distributive: true));
    }

    private static bool Counted(TargetSpec slot) => slot is
    {
        Min: 0, Max: int.MaxValue, Rules.NotItsSource: false,
        Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: ObjectFilter.HasCardType(Cards.Types.CardType.Creature) },
        MaximumQuantity: QuantityDef.InView
        {
            Expression: Quantity.Sum(Quantity.Constant { Value: > 0 },
                Quantity.CountOf { Selector: ZoneSelector { Zone: ZoneType.Graveyard, Filter: ObjectFilter.HasName } }),
        },
    };

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var slot], Effect: EffectDef.ReturnToOwnersHand
            { Who: Affected.Target { Slot: 0, Distributive: true, JoinedSource: null }, OneOwner: false } } && Counted(slot);

    internal override string? Render(SpellDef spell)
    {
        if (!Accepts(spell)) return null;
        var target = TargetPhraseFamily.Print(spell.Targets[0]);
        var at = target.IndexOf(CountedSentence.WhereX, StringComparison.Ordinal);
        return Head + target.Insert(at, Destination) + AsCast;
    }
}

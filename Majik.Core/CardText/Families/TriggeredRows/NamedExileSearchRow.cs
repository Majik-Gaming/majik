using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class NamedExileSearchRow : TriggerInstructionRow
{
    private const string Head = "choose a card name. Search target opponent's graveyard, hand, and library for ";
    private const string All = "any number of";
    private const string UpTo = "up to ";
    private const string Tail = " cards with that name and exile them. That player shuffles";
    private const string Draw = ", then draws a card for each card exiled from their hand this way";

    internal override string Id => "named-exile-search";
    internal override bool HasTriggerRoute => false;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ChooseNameThenExile),
        InstructionHost.Activation, ["choose a card name."], RequiredText: " cards with that name and exile them.");
    internal override bool Records(EffectDef effect) => effect is EffectDef.ChooseNameThenExile;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.ChooseNameThenExile { Slot: 0 } search
        && (search.AtMost is null || LineText.NumberWord(search.AtMost.Value) is not null)
        && (search.Then is null || DrawsForHand(search.Then));
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && target == TargetSpec.Opponent();
    internal override int? TargetSlot(EffectDef effect) => (effect as EffectDef.ChooseNameThenExile)?.Slot;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        var text = SliceInfo.Lower(phrase.Text);
        if (!text.StartsWith(Head, StringComparison.Ordinal)) return null;
        var draws = text.EndsWith(Draw, StringComparison.Ordinal);
        if (draws) text = text[..^Draw.Length];
        if (!text.EndsWith(Tail, StringComparison.Ordinal) || text.Length <= Head.Length + Tail.Length) return null;
        var copies = text[Head.Length..^Tail.Length];
        var cap = copies == All ? (int?)null : copies.StartsWith(UpTo, StringComparison.Ordinal)
            ? LineText.NumberOf(copies[UpTo.Length..]) : 0;
        if (cap is <= 0) return null;
        var slot = session.DeclareTarget(TargetSpec.Opponent());
        return new EffectDef.ChooseNameThenExile(slot, cap, draws
            ? new EffectDef.PlayersDraw(new Drawers.Target(slot), new QuantityDef.ExiledFromHandThisWay()) : null);
    }

    private static bool DrawsForHand(EffectDef then) => then is EffectDef.PlayersDraw
        { Who: Drawers.Target { Slot: 0 }, Count: QuantityDef.ExiledFromHandThisWay, CountedByDrawer: false, Additional: false };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ChooseNameThenExile search && Matches(search)
            ? Head + (search.AtMost is { } cap ? UpTo + LineText.NumberWord(cap) : All) + Tail + (search.Then is null ? "" : Draw)
            : null;
}

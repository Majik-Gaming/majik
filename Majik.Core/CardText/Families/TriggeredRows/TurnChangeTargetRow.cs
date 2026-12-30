using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"target creature gets ...", "up to one", or several targets that each get or gain it: chosen as the ability is put
/// on the stack (CR 603.3d) and asked
/// again as it resolves (CR 608.2b).</summary>
internal sealed class TurnChangeTargetRow : TurnChangeInstructionRow
{
    internal override string Id => "turn-change-target";

    protected override bool Holds(TurnChange change) => change.Who is Affected.Target;

    // "Target creature defending player controls" too (CR 508.5): the product asks the event to name that player.
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => Several(targets, ZoneType.Battlefield)
        || targets is [{ Min: 1, Max: 1, Filter: DefendingPlayerPermanentSelector { Type: CardType.Creature } }];

    // One slot of targets, so it can be a step before an instruction with none (CR 608.2b).
    internal override bool Joins(EffectDef effect) => TurnChangeRows.Of(effect)?.Who is Affected.Target;

    private const string Defenders = "target creature defending player controls ";
    private const string Anyones = "target creature ";

    // The target phrases read no "defending player controls" (only a trigger has that player), so the change is read about
    // any creature and aimed at the defender's.
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Defenders, StringComparison.Ordinal)) return null;
        var apart = Grammar.Engine.Start(phrase.Card);
        var words = phrase with { Text = Anyones + phrase.Text[Defenders.Length..] };
        return apart.Read<EffectDef>(NodeKind.Effect, words) is { } change
            && TurnChangeRows.Of(change) is { Who: Affected.Target }
            ? change.ChangeAbout(new Affected.Target(session.DeclareTarget(TargetSpec.CreatureDefendingPlayerControls)))
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        TurnChangeRows.Of(effect, anySlot: true)?.Who is Affected.Target chosen
        && renderer.Target(chosen.Slot) == TargetSpec.CreatureDefendingPlayerControls
            // The pronoun family writes "it"; the target is this row's to write.
            ? Defenders.TrimEnd() + renderer.Render(NodeKind.Effect, effect.ChangeAbout(new Affected.TriggeringPermanent()))["it".Length..]
            : base.Render(effect, renderer);
}

using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.CardText.Families;

internal sealed class PermitDiscardedPlayRow : TriggerInstructionRow
{
    internal const string Printed = "you may exile that card from your graveyard. If you do, you may play that card this turn";
    internal override string Id => "permit-discarded-play";
    internal override bool SaysItsOwnMay => true;
    internal override bool Records(EffectDef effect) => effect is EffectDef.PermitPlay;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.PermitPlay { Card: Referent.DiscardedCard, Until: ExilePlayExpiry.EndOfTurn };
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.DiscardedCard;
    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text == Printed
        ? new EffectDef.PermitPlay(Referent.DiscardedCard, ExilePlayExpiry.EndOfTurn) : null;
    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Printed : null;
}

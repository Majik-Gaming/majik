using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>On a combat hit to a player, return the linked creature cards owned by the trigger's controller
/// in one entry (CR 109.5, 603.6a, 607.2a, 707.7).</summary>
internal sealed class LinkedCreatureReturnRow : TriggerInstructionRow
{
    internal const string Name = "linked-creature-return";
    internal const string Words = "return each creature card you own exiled with it to the battlefield";
    private static readonly EffectDef.ReturnExiledToBattlefield Return = new(CardType.Creature, OwnedByController: true);

    internal override string Id => Name;
    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnExiledToBattlefield;
    internal override bool Matches(EffectDef effect) => effect == Return;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer } && condition is null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text == Words ? Return : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        Matches(effect) ? Words : null;
}

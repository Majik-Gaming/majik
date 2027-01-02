using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"return a creature you control to its owner's hand", "another permanent", two, three or up to two (CR 608.2d): the
/// controller chooses as the ability resolves. Nothing is targeted.</summary>
internal sealed class ReturnChosenRow : TriggerInstructionRow
{
    internal override string Id => "return-chosen";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnChosenToOwnersHand;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ReturnChosenToOwnersHand;

    internal override bool Joins(EffectDef effect) => false;

    internal override TriggerOffer Needs(EffectDef effect) => NamedPlayerWords.Needs(((EffectDef.ReturnChosenToOwnersHand)effect).Who);

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        ((EffectDef.ReturnChosenToOwnersHand)effect).Who switch
        {
            Drawers.TriggeringPlayer => trigger is TriggerDef.EachUpkeep { NamesEachPlayer: true }
                or TriggerDef.SpellCast { Who: TriggerPlayer.APlayer },
            null => true,
            _ => false,
        };

    // CR 603.5: "you may" is chosen as the ability resolves.
    internal override bool MayBeOptional(EffectDef effect) => effect is EffectDef.ReturnChosenToOwnersHand { Who: null };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => ReturnYouControlWords.Read(phrase, session);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ReturnChosenToOwnersHand chosen ? ReturnYouControlWords.Write(chosen) : null;
}

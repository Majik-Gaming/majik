using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.20, 202.3, 608.2h. Only a card revealed by this instruction supplies the life loss amount.</summary>
internal sealed class OptionalTopRevealLifeLossRow : TriggerInstructionRow
{
    internal const string Name = "optional-top-reveal-life-loss";
    internal const string Words = "you may reveal the top card of your library. If you do, each opponent loses life equal to that card's mana value";

    internal override string Id => Name;
    internal override bool SaysItsOwnMay => true;
    internal override bool UsesOnlyController => true;
    internal override bool Records(EffectDef effect) => effect is EffectDef.RevealTopIf;
    internal override bool Joins(EffectDef effect) => false;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.RevealTopIf
    {
        Filter: ObjectFilter.AnyObject, LookFirst: false, Before: null, Otherwise: null, MinimumManaValue: 0,
        Then: EffectDef.LoseLife { Who: LifeLosers.EachOpponent, Amount: QuantityDef.RevealedTopMaxManaValue },
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text == Words
        ? new EffectDef.RevealTopIf(ObjectFilter.Any, new EffectDef.LoseLife(LifeLosers.EachOpponent, new QuantityDef.RevealedTopMaxManaValue()))
        : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Words : null;
}

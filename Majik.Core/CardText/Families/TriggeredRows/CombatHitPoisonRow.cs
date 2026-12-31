using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class CombatHitPoisonRow : TriggerInstructionRow
{
    private const string Two = "that player gets two poison counters";
    private const string Additional = "that player gets an additional poison counter";

    internal override string Id => "combat-hit-poison";

    internal override bool Records(EffectDef effect) => effect is EffectDef.CombatHitPoison;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Player;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase.Text switch
    {
        Two => new EffectDef.CombatHitPoison(),
        Additional => new EffectDef.CombatHitPoison(Additional: true),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) => effect is EffectDef.CombatHitPoison poison
        ? poison.Additional ? Additional : Two : null;
}

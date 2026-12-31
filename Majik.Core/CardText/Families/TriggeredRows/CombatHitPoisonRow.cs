using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class CombatHitPoisonRow : TriggerInstructionRow
{
    private const string Gets = "that player gets ";
    private const string Plural = " poison counters";
    private const string Additional = "an additional poison counter";

    internal override string Id => "combat-hit-poison";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.TriggeringPlayer { Wording: EventPlayerWording.ThatPlayer }, Counter: var counter,
    } && counter == CounterType.Poison;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Player;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Gets, StringComparison.Ordinal)) return null;
        var quantity = phrase.Text[Gets.Length..];
        var count = quantity == Additional ? 1 : quantity.EndsWith(Plural, StringComparison.Ordinal)
            ? LineText.NumberOf(quantity[..^Plural.Length]) : 0;
        return count > 0 && (count > 1 || quantity == Additional)
            ? new EffectDef.PutCounters(new Affected.TriggeringPlayer(), CounterType.Poison, count) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        Records(effect) && effect is EffectDef.PutCounters poison
            ? Gets + (poison.Count == 1 ? Additional : LineText.NumberWord(poison.Count) + Plural) : null;
}

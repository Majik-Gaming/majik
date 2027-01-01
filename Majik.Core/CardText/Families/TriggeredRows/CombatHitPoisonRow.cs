using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

internal sealed class CombatHitPoisonRow : TriggerInstructionRow
{
    private const string Gets = "that player gets ";
    private const string Plural = " poison counters";
    private const string Additional = "an additional poison counter";
    private const string Single = "a poison counter";

    internal override string Id => "combat-hit-poison";

    internal override bool Records(EffectDef effect) => effect is EffectDef.PutCounters
    {
        Who: Affected.TriggeringPlayer { Wording: EventPlayerWording.ThatPlayer }, Counter: var counter,
    } && counter == CounterType.Poison;

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Player;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer
            or TriggerDef.WatchedDamage { Receiving: false, NamesPlayer: true };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.Text.StartsWith(Gets, StringComparison.Ordinal)) return null;
        var quantity = phrase.Text[Gets.Length..];
        var singular = quantity is Additional or Single;
        var count = singular ? 1 : quantity.EndsWith(Plural, StringComparison.Ordinal)
            ? LineText.NumberOf(quantity[..^Plural.Length]) : 0;
        return (singular || count > 1) && Words(count, quantity == Single) == quantity
            ? new EffectDef.PutCounters(new Affected.TriggeringPlayer(), CounterType.Poison, count)
                { PlainSingular = quantity == Single }
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        Records(effect) && effect is EffectDef.PutCounters poison
            ? Gets + Words(poison.Count, poison.PlainSingular) : null;

    private static string Words(int count, bool plain) =>
        count == 1 ? plain ? Single : Additional : LineText.NumberWord(count) + Plural;
}

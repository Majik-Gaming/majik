using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A permanent or a player becomes the target: once for each matching object of one announcement, repeated target
/// slots counting once (CR 115.7, 603.2c).</summary>
internal sealed class SelfBecomesTargetRow : TriggerEventRow
{
    internal override string Id => "self-becomes-target";
    internal override bool RoutesThroughWatchedProduct => true;
    internal override bool ReservesRecords => true;
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.BecomesTarget;

    // The older owner keeps its line: a watched permanent, "deals 3 damage to that player".
    internal override bool OlderOwnerKeeps(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.BecomesTarget { Watches: true } && effect is EffectDef.DealDamage
            { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: 3 }, PrintedSource: not null };

    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) => !OlderOwnerKeeps(trigger, effect);

    internal override TriggerOffer Offers(TriggerDef trigger)
    {
        var words = (TriggerDef.BecomesTarget)trigger;
        var offers = TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
            | (words.SpellOnly ? TriggerOffer.TargetingSpell : TriggerOffer.None);
        if (words.PrintedReference is not null) return offers;
        // "That player" is the controller of the spell or ability (CR 603.2).
        if (!words.EnchantedCreature) offers |= TriggerOffer.Player;
        if (words.Players is not null) return offers;
        offers |= TriggerOffer.Object | TriggerOffer.ObjectController;
        // CombatDealer is what "destroy that creature" asks for.
        return words.NamesCreature ? offers | TriggerOffer.BattlefieldCreature | TriggerOffer.CombatDealer : offers;
    }

    internal override string? SourceIn(TriggerDef trigger, DefinitionSourceWriter writer)
    {
        if (trigger is not TriggerDef.BecomesTarget target || writer.Filter(target.What) is not { } filter) return null;
        var self = target.PrintedReference is { } printed ? writer.Self(printed) : "null";
        var flags = new List<string>();
        if (target.SaysWhen) flags.Add("SaysWhen = true");
        if (target.EnchantedCreature) flags.Add("EnchantedCreature = true");
        if (target.Whose != TriggerPlayer.You) flags.Add($"Whose = TriggerPlayer.{target.Whose}");
        if (target.Another) flags.Add("Another = true");
        if (target.InstantOrSorcery) flags.Add("InstantOrSorcery = true");
        if (target.AbilityOnly) flags.Add("AbilityOnly = true");
        if (target.Players is { } players) flags.Add($"Players = TriggerPlayer.{players}");
        if (target.Together) flags.Add("Together = true");
        return $"new TriggerDef.BecomesTarget({filter}, PrintedReference: {self}, Who: TriggerPlayer.{target.Who}, "
            + $"SpellOnly: {(target.SpellOnly ? "true" : "false")}, FirstEachTurn: {(target.FirstEachTurn ? "true" : "false")})"
            + (flags.Count == 0 ? "" : $" {{ {string.Join(", ", flags)} }}");
    }
}

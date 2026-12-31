using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The exact declared attacker and its defending side (CR 508.3a, 508.5, 802.2a).</summary>
internal sealed class ObjectAttackRow : TriggerEventRow
{
    internal override string Id => "object-attack";

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectAttacks { Host: null, Goaded: false };

    // A named subtype's token line belongs to the controlled-subtype partition.
    // Qualified life gain needs its own whole-card route and a board with that subtype.
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        CounterThenRevealFirstLandRow.CounterOf(effect) is null
        && (trigger is not TriggerDef.ObjectAttacks { What: ObjectFilter.HasCardSubtype }
            || effect is not (EffectDef.CreateCreatureTokens or EffectDef.GainLife));

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken
        | AttackerOffers | (((TriggerDef.ObjectAttacks)trigger).Against == TriggerDef.AttackedSide.Opponent
            ? TriggerOffer.Player : TriggerOffer.None);

    internal static string? Write(TriggerDef.ObjectAttacks attack, DefinitionSourceWriter writer)
    {
        if (writer.Filter(attack.What) is not { } what) return null;
        var flags = new List<string>();
        if (attack.Host is { } host) flags.Add($"Host = {host.SourceIn(writer)}");
        if (attack.Another) flags.Add("Another = true");
        if (attack.SaysWhen) flags.Add("SaysWhen = true");
        if (attack.Against != TriggerDef.AttackedSide.Any) flags.Add($"Against = TriggerDef.AttackedSide.{attack.Against}");
        var args = attack is { Whose: TriggerPlayer.You, Goaded: false } ? what
            : attack.Host is not null && !attack.Goaded ? $"{what}, TriggerPlayer.{attack.Whose}"
            : $"{what}, TriggerPlayer.{attack.Whose}, Goaded: {(attack.Goaded ? "true" : "false")}";
        return $"new TriggerDef.ObjectAttacks({args})"
            + (flags.Count == 0 ? "" : $" {{ {string.Join(", ", flags)} }}");
    }

    internal const TriggerOffer AttackerOffers = TriggerOffer.Object | TriggerOffer.BattlefieldCreature | TriggerOffer.DamageDealer
        | TriggerOffer.WatchedEntryOrAttack | TriggerOffer.Attack | TriggerOffer.DefendingPlayer | TriggerOffer.ObjectController;
}

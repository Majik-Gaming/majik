using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"When [this permanent] enters / dies / attacks / enters or attacks / deals combat damage to a player, create
/// [fixed creature tokens]." (CR 603.6a, 603.6c, 508.3a, 510.2, 111.2, 111.3): one to ten tokens of every keyword shape,
/// with no ability in quotes, on any permanent the trigger names. An entry or death the older proof of this family already
/// covers (<see cref="TriggeredLineFamily.IsFixedSelfCreatureToken"/>) stays there.</summary>
internal sealed class SelfTriggerCreatureTokenRow : TriggerOwnEventRow
{
    internal const string Name = "self-trigger-creature-token";
    internal override string Id => Name;

    internal override bool Reserves(TriggeredAbilityDef frame) =>
        // Kicked entries use the shared event, condition and instruction rows.
        // "You may create" (CR 603.5) is the product's: the pair of an event row and the token instruction.
        frame.If is not ConditionDef.SourceWasKicked && !frame.Optional && IsShape(frame);

    private static bool IsShape(TriggeredAbilityDef frame) => frame is
        {
            When: TriggerDef.EntersSelf or TriggerDef.DiesSelf or TriggerDef.AttacksSelf { While: null }
                or TriggerDef.EntersOrAttacksSelf or TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer },
            Effect: EffectDef.CreateCreatureTokens { EachPlayer: false, Fate: null, Attachment: null, Count: QuantityDef.Fixed, Abilities.Count: 0 } tokens,
        }
        // The Spider of its own partition, whatever its trigger.
        && !CreatureTokenEffectFamily.IsFixedReachSpider(tokens)
        && !TriggeredLineFamily.IsFixedSelfCreatureToken(frame);

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0, RequiredAnchor: null,
    } && IsRow(frame.Effect) && Self(frame.When) is { Length: > 0 } && IsShape(frame);

    /// <summary>The instruction these games prove, whatever the event: one to ten fixed tokens with no ability in
    /// quotes.</summary>
    internal static bool IsRow(EffectDef effect) => effect is EffectDef.CreateCreatureTokens
        { EachPlayer: false, Attachment: null, Count: QuantityDef.Fixed { Value: >= 1 and <= 10 }, Abilities.Count: 0 };

    private static string? Self(TriggerDef when) => when switch
    {
        TriggerDef.EntersSelf entry => entry.PrintedReference,
        TriggerDef.DiesSelf death => death.PrintedReference,
        TriggerDef.AttacksSelf attack => attack.PrintedReference,
        TriggerDef.EntersOrAttacksSelf either => either.PrintedReference,
        TriggerDef.CombatDamageSelf hit => hit.PrintedReference,
        _ => null,
    };
}

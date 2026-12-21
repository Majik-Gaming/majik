using Majik.Core.Definitions;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The self-hit supplies the antecedent of "that many" (CR 510.2, 603.2). The resulting Treasures
/// enter together for the ability's controller (CR 111.2, 111.10a, 603.3a, 614.16).</summary>
internal sealed class CombatDamageTokensPartition : TriggeredLinePartition
{
    internal const string Name = "combat-damage-predefined-tokens";
    private const string Untapped = "create that many Treasure tokens";
    private const string Tapped = "create that many tapped Treasure tokens";

    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.CombatDamageSelf && frame.Effect is EffectDef.CreatePredefinedTokens
            { Count: QuantityDef.TriggeringCombatDamage };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    private static bool HasSelfReference(TriggerDef.CombatDamageSelf hit) =>
        hit.PrintedReference is { Length: > 0 } self &&
        (self == "this creature" || !self.StartsWith("this ", StringComparison.OrdinalIgnoreCase));

    private static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.CombatDamageSelf hit,
        Effect: EffectDef.CreatePredefinedTokens { Count: QuantityDef.TriggeringCombatDamage, Investigate: false } tokens,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0, RequiredAnchor: null,
    } && HasSelfReference(hit) && tokens.Token == PredefinedToken.Treasure;

    internal static TriggeredAbilityDef? Read(TriggerDef trigger, string effect)
    {
        if (trigger is not TriggerDef.CombatDamageSelf hit || !HasSelfReference(hit) || effect is not (Tapped or Untapped))
            return null;
        return new(hit, new EffectDef.CreatePredefinedTokens(new QuantityDef.TriggeringCombatDamage(),
            PredefinedToken.Treasure, Tapped: effect == Tapped));
    }

    internal static string? Render(TriggeredAbilityDef frame) => Matches(frame)
        ? ((EffectDef.CreatePredefinedTokens)frame.Effect).Tapped ? Tapped : Untapped
        : null;
}

using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 113.2c, 613.1f, 514.2. The source gains a separate instance of the quoted trigger through cleanup.</summary>
    internal sealed record GrantTriggeredThisTurn(TriggeredAbilityDef Ability) : EffectDef
    {
        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            TriggeredLineFamily.SourceOf(Ability, writer) is { } source
                ? $"new EffectDef.GrantTriggeredThisTurn({source})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.CurrentSource is { Zone: ZoneType.Battlefield, ActiveEffects: { } effects } source)
                effects.Register(AbilityEffects.Gains(source, GrantedAbility.Triggered(Ability)));
            return ValueTask.CompletedTask;
        }
    }
}

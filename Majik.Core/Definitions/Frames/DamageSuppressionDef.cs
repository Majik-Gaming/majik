using Majik.Core.CardText;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public enum UnpreventableDamage { All, Combat, Source, ControlledCreatureCombat }

/// <summary>CR 611.3, 615.12. Standing prohibitions use the live source and its current controller.</summary>
public sealed record DamageSuppressionDef(UnpreventableDamage Damage) : FrameDef
{
    internal override string SourceIn(DefinitionSourceWriter writer) =>
        $"new DamageSuppressionDef(UnpreventableDamage.{Damage})";

    internal override void Materialize(FrameBuildContext context) =>
        context.WhileOnBattlefield(this, new FrameBuildContext.StaticAbility(), (source, ability) => () =>
        {
            if ((source.Controller ?? source.Owner)?.Replacements is not { } bus) return static () => { };
            var rule = new DamageCantBePreventedWhileOnBattlefield(source, hit =>
                source.HasAttachedAbility(ability) && Damage switch
                {
                    UnpreventableDamage.All => true,
                    UnpreventableDamage.Combat => hit.IsCombatDamage,
                    UnpreventableDamage.Source => ReferenceEquals(hit.SourceInfo?.Source ?? hit.Source, source)
                        && (hit.SourceInfo?.Object is not { } exact || exact == source.Ref),
                    UnpreventableDamage.ControlledCreatureCombat => hit.IsCombatDamage && hit.SourceIsCreature
                        && ReferenceEquals(hit.SourceController, source.Controller),
                    _ => false,
                });
            bus.RegisterSuppressor(rule);
            return () => bus.UnregisterSuppressor(rule);
        });
}

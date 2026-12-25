using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>All legal picks in one target slot (CR 608.2b), optionally joined to the source.
    /// Distributive records the printed "each" for rendering. The source remains a non-target.</summary>
    public sealed record Target(int Slot, bool Distributive = false, ThisObject? JoinedSource = null) : Affected
    {
        internal override string? AskedAbout(IReadOnlyList<Targeting.TargetSpec> targets) =>
            targets is [var target] ? target.Description : null;

        internal override bool OnlyWhileACreature => false;

        internal override (Card? Card, ObjectRef? Object) DamageSource(EffectContext context) =>
            context.Target(Slot) is Permanent { Zone: ZoneType.Battlefield } permanent
                ? (permanent, permanent.Ref) : default;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            JoinedSource is null
            ? $"new Affected.Target({DefinitionLiterals.Number(Slot)}{(Distributive ? ", Distributive: true" : "")})" : null;

        internal override IEnumerable<Permanent> Foreseen(Abilities.ActivatedAbility activation, Game.GameContext game) =>
            Game.Activating.ActivationTargetPreview.Single(activation, game, game.Self.Game?.Services.Effects)
                ?.LegalCandidates.OfType<Permanent>() ?? [];

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            var picks = context.Targets(Slot);
            if (!Distributive && picks.Count > 1) picks = [picks[0]];
            if (JoinedSource?.Resolve(context) is not [var source] || picks.Contains(source)) return picks;
            return [source, .. picks];
        }
    }
}

using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"[Who] attacks that player this combat if able" (CR 508.1d, 511.2). That player is the one an earlier
    /// instruction of the same resolution chose; with none, nothing happens. Each resolution adds one requirement, so
    /// the same player chosen twice counts twice.</summary>
    public sealed record AttackChosenPlayerThisCombat : EffectDef
    {
        public AttackChosenPlayerThisCombat(Affected who)
        {
            ArgumentNullException.ThrowIfNull(who);
            if (who is Affected.Each)
                throw new ArgumentException("A group is not fixed as the effect resolves (CR 611.2c).", nameof(who));
            Who = who;
        }

        public Affected Who { get; }

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.AttackChosenPlayerThisCombat({who})" : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (context.ChosenPlayer is not { } player) return ValueTask.CompletedTask;
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var pick in group)
            {
                if (pick is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
                var effects = permanent.Controller?.Game?.Services.Effects ?? permanent.ActiveEffects;
                effects?.Register(RuleEffects.MustAttackPlayerThisCombat(permanent, player));
            }
            return ValueTask.CompletedTask;
        }
    }
}

using Majik.Core.CardText;
using Majik.Core.Layers;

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

        private RestrictCombat Clause() =>
            RestrictCombat.Requires(Who, new(DeclarationAction.Attack, DurationDef.UntilEndOfCombat, Player: AttackPlayer.Chosen));

        internal override ValueTask Resolve(EffectContext context) => Clause().Resolve(context);
    }
}

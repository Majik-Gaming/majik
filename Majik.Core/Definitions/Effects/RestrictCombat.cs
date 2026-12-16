using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Target creature can't be blocked this turn", "can't block this turn", "can't attack or block this turn": a
    /// restriction on one object, checked as attackers or blockers are declared (CR 508.1c, 509.1b) and ended in cleanup
    /// (CR 514.2). It follows that object and no new one (CR 400.7), and a block already declared stands (CR 509.1h). Each
    /// restriction is an effect of its own, so a rule that reads an effect's first part reads every one.</summary>
    /// <remarks>A group of objects is refused: such an effect changes no characteristic, so it applies to the objects that
    /// match each time it is asked (CR 611.2c), not to the ones that matched as it resolved. A target slot of more than one
    /// pick says <c>Distributive</c>, or only its first pick is affected.</remarks>
    public sealed record RestrictCombat : EffectDef
    {
        public RestrictCombat(Affected who, Seq<CombatRestriction> restrictions)
        {
            ArgumentNullException.ThrowIfNull(who);
            if (who is Affected.Each)
                throw new ArgumentException("A group is not fixed as the effect resolves (CR 611.2c).", nameof(who));
            if (restrictions is not ([CombatRestriction.CannotBeBlocked] or [CombatRestriction.CannotBlock]
                or [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock]))
                throw new ArgumentException("Can't be blocked, can't block, or can't attack or block.", nameof(restrictions));
            Who = who;
            Restrictions = restrictions;
        }

        public Affected Who { get; }

        public Seq<CombatRestriction> Restrictions { get; }

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Who.SourceIn(writer) is { } who
            ? writer.Using("Majik.Core.Effects", $"new EffectDef.RestrictCombat({who}, Seq.Of("
                + string.Join(", ", Restrictions.Select(r => $"CombatRestriction.{r}")) + "))")
            : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => Restrictions is [CombatRestriction.CannotBeBlocked]
            ? BotIntent.Buff | BotIntent.CombatTrick | BotIntent.BenefitsTarget
            : BotIntent.Removal;

        internal override ValueTask Resolve(EffectContext context)
        {
            RegisterGroup(Who.Resolve(context));
            return ValueTask.CompletedTask;
        }

        internal void RegisterOn(Permanent permanent) => RegisterGroup([permanent]);

        private void RegisterGroup(IReadOnlyList<object> group)
        {
            using var change = Affecting.ChangeTogether(group);
            foreach (var pick in group)
            {
                if (pick is not Permanent { Zone: Zones.ZoneType.Battlefield } permanent) continue;
                var effects = permanent.Controller?.Game?.Services.Effects ?? permanent.ActiveEffects;
                foreach (var restriction in Restrictions) effects?.Register(RuleEffects.Cant(restriction, permanent));
            }
        }
    }
}

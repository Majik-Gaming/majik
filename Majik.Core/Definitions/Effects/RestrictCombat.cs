using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.CardText;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Target creature can't be blocked this turn", "can't block this turn", "can't attack or block this turn": a
    /// restriction on one object, checked as attackers or blockers are declared (CR 508.1c, 509.1b) and ended in cleanup
    /// (CR 514.2). It follows that object and no new one (CR 400.7), and a block already declared stands (CR 509.1h). Each
    /// restriction is an effect of its own, so a rule that reads an effect's first part reads every one.</summary>
    /// <remarks>A group of creatures is selected dynamically (CR 611.2c). A target slot of more than one
    /// pick says <c>Distributive</c>, or only its first pick is affected.
    /// <para>With a <see cref="Duration"/> the restriction lasts for as long as its condition holds instead of this turn
    /// (CR 611.2b): attacking, blocking or both.</para></remarks>
    public sealed record RestrictCombat : EffectDef
    {
        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? new RestrictCombat(target with { Slot = slot }, Restrictions, Duration) : null;

        public RestrictCombat(Affected who, Seq<CombatRestriction> restrictions, DurationDef.Conditional? duration = null)
        {
            ArgumentNullException.ThrowIfNull(who);
            if (who is Affected.Each && (duration is not null || restrictions is not [CombatRestriction.CannotBeBlocked]))
                throw new ArgumentException("Only a turn-long blocking restriction is supported for a group.", nameof(who));
            if (duration is null && restrictions is not ([CombatRestriction.CannotBeBlocked] or [CombatRestriction.CannotBlock]
                or [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock]))
                throw new ArgumentException("Can't be blocked, can't block, or can't attack or block.", nameof(restrictions));
            if (duration is not null && restrictions is not ([CombatRestriction.CannotAttack] or [CombatRestriction.CannotBlock]
                or [CombatRestriction.CannotAttack, CombatRestriction.CannotBlock]))
                throw new ArgumentException("Only can't attack, can't block, or both last a conditional duration.",
                    nameof(restrictions));
            Who = who;
            Restrictions = restrictions;
            Duration = duration;
        }

        public Affected Who { get; }

        public Seq<CombatRestriction> Restrictions { get; }

        /// <summary>How long it lasts; null means this turn.</summary>
        public DurationDef.Conditional? Duration { get; }

        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.Target { Distributive: false } && Duration is null && Restrictions is [CombatRestriction.CannotBlock]
                ? "make the target unable to block this turn" : null;

        // Knowing who benefits from this restriction at payment time does not settle whether
        // a whole spell that includes it is worth casting.
        internal override RecipientChange? DescribePaymentBenefit() =>
            new(Who, Helps: Restrictions is [CombatRestriction.CannotBeBlocked], Temporary: true);

        internal override Referent NextReferent => Who.AsAntecedent;

        internal override string? SelfWords => Who.SelfWords ?? Duration?.SourceWords;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            if (Who.SourceIn(writer) is not { } who) return null;
            var lasts = "";
            if (Duration is not null)
            {
                if (writer.Duration(Duration) is not { } duration) return null;
                lasts = $", {duration}";
            }

            return writer.Using("Majik.Core.Effects", $"new EffectDef.RestrictCombat({who}, Seq.Of("
                + string.Join(", ", Restrictions.Select(r => $"CombatRestriction.{r}")) + $"){lasts})");
        }

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override Cards.BotIntent Intent => Restrictions is [CombatRestriction.CannotBeBlocked]
            ? BotIntent.Buff | BotIntent.CombatTrick | BotIntent.BenefitsTarget
            : BotIntent.Removal;

        internal override bool HasInstructionValue => Duration is null && Restrictions is [CombatRestriction.CannotBeBlocked]
            && Who is Affected.ThisObject or Affected.Target { Distributive: false, JoinedSource: null };

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth)
        {
            if (Duration is null && Restrictions is [CombatRestriction.CannotBeBlocked]) worth.Evade();
        }

        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            HasInstructionValue && candidate is Permanent permanent ? TurnChangeWorth.Unblockable(game, permanent) : null;

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            HasInstructionValue && Who is Affected.ThisObject && source is Permanent permanent
                && givesUp?.Invoke(permanent) != true ? TurnChangeWorth.Unblockable(game, permanent) : 0;

        internal override ValueTask Resolve(EffectContext context)
        {
            if (Who is Affected.Each group)
                context.Controller.Game?.Services.Effects.Register(RuleEffects.CantForTurn(Restrictions[0], group.Filter, context.Controller));
            else
                RegisterGroup(Who.Resolve(context), context);
            return ValueTask.CompletedTask;
        }

        internal void RegisterOn(Permanent permanent) => RegisterGroup([permanent], context: null);

        private void RegisterGroup(IReadOnlyList<object> group, EffectContext? context)
        {
            using var change = Affecting.ChangeTogether(group);
            foreach (var pick in group)
            {
                if (pick is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
                var effects = permanent.Controller?.Game?.Services.Effects ?? permanent.ActiveEffects;
                foreach (var restriction in Restrictions)
                {
                    if (Duration is null)
                        effects?.Register(RuleEffects.Cant(restriction, permanent));
                    else
                    {
                        var during = context ?? throw new InvalidOperationException(
                            "A conditional restriction needs the resolution it starts in (CR 611.2b).");
                        effects?.Register(RuleEffects.CantWhile(restriction, permanent, during.CurrentSource,
                            during.Controller, Duration), during.Resolution);
                    }
                }
            }
        }
    }
}

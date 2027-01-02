using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 701.26b. Untap the object named by the instruction.</summary>
    public sealed record Untap(Affected Who) : EffectDef, IChangesAGroup
    {
        // Any number of creatures untapped beside a fog is still the fog. One creature untapped and shielded is judged
        // with what its untap is worth (SequenceWorth.UntapShield), such as an ambush block.
        internal override bool WaitsForTurnDamage => Who is Affected.Target { Distributive: true };

        internal override int? JoinedTargetSlot => (Who as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            Who is Affected.Target target ? this with { Who = target with { Slot = slot } } : null;

        internal override string? SelfWords => Who.SelfWords;

        internal override Affected PermanentForFollowingStep() => Who;

        internal override string PermanentStepWords(string subject, bool continues) => "untap " + subject;

        internal override void ProjectBoundStep(ref Players.Agents.BoundStepWorth worth) => worth.Untap();

        internal override Permanent? AttackInstructionUntaps(Permanent source, Permanent? attacker)
        {
            var untapped = Who.CombatForecastObject(attacker, side: null, namedPlayer: null) as Permanent ?? Who.FromSource(source);
            // The declaration must have tapped the creature (CR 508.1f, 702.20b), and a stun counter would go instead (CR 122.1d).
            return untapped is { IsTapped: false } && !CombatAbilities.HasVigilance(untapped)
                && untapped.Counters.Count(CounterType.Stun) == 0 ? untapped : null;
        }

        public override RecipientChange? DescribeRecipientChange() => new(Who, Helps: true, Temporary: true, LeavesTapped: false);

        // CR 603.5: "you may" is asked as the ability resolves.
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Who is Affected.ThisObject self ? "untap " + (self.PrintedReference ?? "this permanent")
                : Who is Affected.Target && targets is [var target] ? "untap " + target.Description : null;

        internal override bool HasInstructionValue => Who is Affected.ThisObject or Affected.AttachedHost;

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp) =>
            Who is Affected.AttachedHost
                ? AttachedHostActionWorth.Untap(game, activation, givesUp)
                : Who is Affected.ThisObject && source is Permanent permanent && givesUp?.Invoke(permanent) != true
                    ? UntapWorth.For(game, permanent, activation.Costs, givesUp) : 0;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.Untap({who})" : null;

        internal override ValueTask Resolve(EffectContext context) => Change(Who.Resolve(context));

        ValueTask IChangesAGroup.Change(EffectContext context, IReadOnlyList<object> group) => Change(group);

        private static ValueTask Change(IReadOnlyList<object> group)
        {
            Fx.UntapTogether(group.OfType<Permanent>().ToList(), effects: null);
            return ValueTask.CompletedTask;
        }
    }
}

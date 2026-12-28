using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>One permanent may attack as though it lacked defender until cleanup (CR 702.3b, 508.1c, 514.2).</summary>
    public sealed record AttackAsThoughNoDefender : EffectDef
    {
        public AttackAsThoughNoDefender(Affected who)
        {
            ArgumentNullException.ThrowIfNull(who);
            if (who is Affected.Each)
                throw new ArgumentException("A group is not fixed as the effect resolves (CR 611.2c).", nameof(who));
            Who = who;
        }

        public Affected Who { get; }

        internal override string? SelfWords => Who.SelfWords;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who ? $"new EffectDef.AttackAsThoughNoDefender({who})" : null;

        internal override IEnumerable<LinkDef> Links => Who.Links;

        internal override BotIntent Intent => BotIntent.Buff | BotIntent.CombatTrick | BotIntent.BenefitsTarget;

        internal override Func<GameContext, object, bool>? WouldChangeSource => Who is Affected.ThisObject
            ? static (context, source) => source is not Permanent permanent
                || (ReferenceEquals(context.ActivePlayer, permanent.Controller)
                    && context.CurrentPhase is not >= StepStateType.DeclareAttackers
                    && BlockLegality.DefenderStopsAttack(permanent)
                    && !permanent.IsTapped
                    && (!permanent.HasSummoningSickness || CombatAbilities.HasHaste(permanent))
                    && permanent.ActiveEffects?.HasRestriction(permanent, CombatRestriction.CannotAttack) != true)
            : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            var group = Who.Resolve(context);
            using var change = Affecting.ChangeTogether(group);
            foreach (var pick in group)
            {
                if (pick is not Permanent { IsPresentOnBattlefield: true } permanent) continue;
                var effects = permanent.Controller?.Game?.Services.Effects ?? permanent.ActiveEffects;
                effects?.Register(RuleEffects.AttacksAsThoughNoDefenderThisTurn(permanent));
            }
            return ValueTask.CompletedTask;
        }
    }
}

using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 113.2c, 611.2c, 613.1f, 514.2. One object gains a separate instance of the quoted trigger through cleanup.</summary>
    internal sealed record GrantTriggeredThisTurn(TriggeredAbilityDef Ability, Affected.Target? Target = null) : EffectDef
    {
        // CR 201.5a. A resolving effect gives no granter yet, so a quote that names one is refused as it is built.
        public TriggeredAbilityDef Ability { get; } = Ability.NamesGranter
            ? throw new ArgumentException("A resolving grant cannot name its granter.", nameof(Ability))
            : Ability;

        public Affected.Target? Target { get; } = Target is null or { Slot: >= 0, Distributive: false, JoinedSource: null, NoEach: false }
            ? Target : throw new ArgumentException("A resolving grant names a single target.", nameof(Target));

        internal override bool CausesWatchedAction(TriggerDef.ActionCompleted trigger) =>
            Ability.Effect.CausesWatchedAction(trigger);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            TriggeredLineFamily.SourceOf(Ability, writer) is { } source
                ? $"new EffectDef.GrantTriggeredThisTurn({source}{(Target is null ? "" : ", " + Target.SourceIn(writer))})" : null;

        internal override ValueTask Resolve(EffectContext context)
        {
            // The original legal slot is already known (CR 608.2b). Changing control or types cannot change the recipient.
            var recipient = Target is { } target ? context.Target(target.Slot) : context.CurrentSource;
            if (recipient is Cards.Permanent { IsPresentOnBattlefield: true, ActiveEffects: { } effects } bearer)
                effects.Register(AbilityEffects.Gains(bearer, GrantedAbility.Triggered(Ability)));
            return ValueTask.CompletedTask;
        }
    }
}

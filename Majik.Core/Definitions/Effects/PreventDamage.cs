using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 615.7, 514.2. Give each recipient named at resolution a separate pool of prevention
    /// for the rest of this turn. A target is rechecked before the shield is created (CR 608.2b).</summary>
    public sealed record PreventDamage(Affected? Recipient, QuantityDef Amount, DamagedPlayers Players = DamagedPlayers.None,
        bool CombatOnly = false) : EffectDef
    {
        internal override string? SelfWords => Recipient?.SelfWords;
        internal override IEnumerable<LinkDef> Links => Recipient?.Links ?? [];
        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;
        internal override bool ReadsAnnouncedX => Amount == QuantityDef.AnnouncedX;
        internal override BotIntent Intent => BotIntent.Protection;
        internal override bool HasInstructionValue => true;
        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            DamageShieldWorth.ForTarget(game, this, candidate);

        internal override double ModeWorth(ModeJudge.View view) => view.DamageShield(this);

        internal override int InstructionValue(Game.GameContext game, ICard source, Func<Permanent, bool>? givesUp) =>
            Players == DamagedPlayers.You ? DamageShieldWorth.For(game, this, game.Self)
            : Players == DamagedPlayers.Each ? DamageShieldWorth.For(game, this, game.Self)
            : Recipient is Affected.Each group
                ? DamageShieldWorth.ForGroup(game, this, group, source as Permanent, givesUp, activation: null)
            : Recipient is Affected.ThisObject && source is Permanent permanent && givesUp?.Invoke(permanent) != true
                ? DamageShieldWorth.For(game, this, permanent) : 0;

        internal override int ActivationInstructionValue(Game.GameContext game, ICard source, ActivatedAbility activation,
            Func<Permanent, bool>? givesUp)
        {
            var value = Players is DamagedPlayers.You or DamagedPlayers.Each
                ? DamageShieldWorth.ForActivation(game, this, game.Self, activation)
                : Recipient is Affected.Each group
                    ? DamageShieldWorth.ForGroup(game, this, group, source as Permanent, givesUp, activation)
                : Recipient is Affected.ThisObject && source is Permanent permanent && givesUp?.Invoke(permanent) != true
                    ? DamageShieldWorth.ForActivation(game, this, permanent, activation) : 0;
            return value - BotLifePolicy.LifePaidBy(new PriorityAction.ActivateAbility(activation, []));
        }
        internal override string? OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets)
        {
            var grammar = Grammar.Engine.Start();
            grammar.UseTargets(targets);
            return new PreventDamageRow().Render(this, grammar);
        }

        internal override int? JoinedTargetSlot => (Recipient as Affected.Target)?.Slot;

        internal override EffectDef? AtJoinedTarget(int slot) =>
            !Amount.ReadsTargetSlot && Recipient is Affected.Target target
                ? this with { Recipient = target with { Slot = slot } }
                : null;

        internal override string? SourceIn(DefinitionSourceWriter writer)
        {
            var who = Recipient is null ? "null" : Recipient.SourceIn(writer);
            var amount = Amount.SourceIn(writer);
            return who is not null && amount is not null
                ? $"new EffectDef.PreventDamage({who}, {amount}, DamagedPlayers.{Players}, {CombatOnly.ToString().ToLowerInvariant()})"
                : null;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var pool = Amount.Evaluate(context);
            if (pool <= 0 || ResolvingGame.Replacements(context.Resolution) is not { } bus)
                return ValueTask.CompletedTask;

            if (Recipient is not null)
                foreach (var recipient in Recipient.Resolve(context))
                    if (recipient is Permanent { IsPresentOnBattlefield: true } or Player { IsInGame: true })
                        bus.Register(new FiniteDamageShield(recipient, pool, context.SourceCard, CombatOnly));

            if (Players == DamagedPlayers.You && context.Controller.IsInGame)
                bus.Register(new FiniteDamageShield(context.Controller, pool, context.SourceCard, CombatOnly));
            if (Players == DamagedPlayers.Each)
                foreach (var player in context.Scope.Players)
                    if (player.IsInGame)
                        bus.Register(new FiniteDamageShield(player, pool, context.SourceCard, CombatOnly));

            return ValueTask.CompletedTask;
        }
    }
}

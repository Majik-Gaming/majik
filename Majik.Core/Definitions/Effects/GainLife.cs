using Majik.Core.CardText.Families;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>CR 109.5, 119.3 and 603.3a. The ability's controller gains the evaluated amount.</summary>
    public sealed record GainLife(QuantityDef Amount) : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal override BotIntent Intent => BotIntent.Heal;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.GainedLife;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) => Amount.Evaluate(context);

        internal override QuantityDef? PlayerAmount => Amount;

        // CR 119.10: a counted gain of nothing is no gain.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Amount.AsCounted is null ? null : Amount.AboveZero;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount ? $"new EffectDef.GainLife({amount})" : null;

        // CR 119.7: nothing is counted for a player who can't gain life.
        public override int LifeChange(LibraryTakeProbe probe, Player player)
        {
            if (!ReferenceEquals(player, probe.Controller)) return 0;
            var amount = LifeAmount(probe, Amount);
            return amount > 0 && player.Replacements?.Prohibits(new Effects.LifeGainIntent(player, amount)) != true ? amount : 0;
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount > 0) Fx.GainLife(context.Controller, amount);
            return ValueTask.CompletedTask;
        }
    }
}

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
        internal override void ProjectSequenceWorth(ref Players.Agents.SequenceWorth worth) => worth.Add(this);

        internal override TriggerOffer EventAmountNeeds => Amount.EventAmountOffer;

        internal override BotIntent Intent => BotIntent.Heal;

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.GainedLife;

        internal override int? ResolutionSacrificeValue(EffectContext context, Permanent fodder) => Forecast(context);

        internal override string OptionalQuestion(IReadOnlyList<Targeting.TargetSpec> targets) =>
            Amount is QuantityDef.Fixed amount ? $"gain {DefinitionLiterals.Number(amount.Value)} life" : "gain life";

        internal int Forecast(EffectContext context) => context.Controller.PreviewLifeGain(Amount.Evaluate(context));

        internal override QuantityDef? PlayerAmount => Amount;

        // CR 119.10: a counted gain of nothing is no gain.
        internal override Func<Game.SpellEmptinessProbe, bool>? WouldChangeSpell =>
            Amount.AsCounted is null ? null : Amount.AboveZero;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount ? $"new EffectDef.GainLife({amount})" : null;

        // CR 119.7, 614.6: include the resulting gain or loss in the forecast.
        public override bool TakesLife() => true;

        public override int LifeChange(LibraryTakeProbe probe, Player player)
        {
            if (!ReferenceEquals(player, probe.Controller)) return 0;
            var amount = LifeAmount(probe, Amount);
            return player.PreviewLifeGain(amount);
        }

        internal override ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount > 0) Fx.GainLife(context.Controller, amount);
            return ValueTask.CompletedTask;
        }
    }
}

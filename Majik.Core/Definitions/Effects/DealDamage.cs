using Majik.Core.Cards;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>
    /// "[this spell] deals N damage to target …" (CR 120, 608.2c): the resolving spell or ability deals
    /// <paramref name="Amount"/> damage to what was chosen for the target slot of <paramref name="Recipient"/>. The source
    /// is the resolving object (CR 120.1, 609.7), never named by the record; the recipient is read after the targets are
    /// rechecked (CR 608.2b), so a slot with no legal pick deals nothing. Every recipient kind goes through the one damage
    /// funnel, whose replacement step is awaited (CR 614.5, 615, 616), so the damage is the amount and the recipient the
    /// replacements leave.
    /// </summary>
    /// <param name="Recipient">The slot of the target; no source is joined to it.</param>
    /// <param name="Amount">The damage, evaluated as the instruction resolves; none or less deals nothing (CR 120.8).</param>
    public sealed record DealDamage(Affected.Target Recipient, QuantityDef Amount) : EffectDef
    {
        /// <summary>The slot of the target that is dealt the damage, and the damage.</summary>
        public Affected.Target Recipient { get; } = Recipient is { JoinedSource: null }
            ? Recipient
            : throw new ArgumentException("Damage to a target does not also go to a source joined to it.", nameof(Recipient));

        internal override BotIntent Intent => BotIntent.Burn;

        public override RecipientChange? DescribeRecipientChange() =>
            new(Recipient, false, false, (Amount as QuantityDef.Fixed)?.Value);

        internal override async ValueTask Resolve(EffectContext context)
        {
            var amount = Amount.Evaluate(context);
            if (amount <= 0) return;
            // CR 120.4 — every pick of the slot is dealt its damage at once.
            var damage = new List<DamageToDeal>();
            foreach (var recipient in Recipient.Resolve(context)) damage.Add(new(recipient, amount));
            await DamageFunnel.DealTogetherAsync(damage, context.Resolution).ConfigureAwait(false);
        }
    }
}

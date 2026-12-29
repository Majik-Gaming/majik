using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Unless its controller pays {X}": every point of X makes the spell harder to keep, so the largest payable
/// one is announced (CR 107.3a, 601.2b). It is the X <see cref="HoldPayableCounter"/> judged the cast with.</summary>
internal sealed class CounterPaymentX() : XChoice(12, 12)
{
    internal override int? Choose(in XQuestion question) => question.Definition is { } spell
        && HoldPayableCounter.PaymentOf(spell.Effect) is { Price: CostDef.CountedMana { Amount: QuantityDef.X } }
            ? AimedByXPolicy.FindX(question.Game, question.Source, spell, question.Alternative, null, null, static _ => true) ?? 0
            : null;
}

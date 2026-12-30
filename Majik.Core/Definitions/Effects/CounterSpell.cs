using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Counter the spell or ability of the target slot (CR 701.6a). An ability leaves the stack and its
    /// source stays (CR 113.7a). A spell's card goes to the named destination, subject to its exit rules
    /// (CR 707.10a, 702.34a). An effect can prevent the counter (CR 101.2). The target is rechecked before this reads it
    /// (CR 608.2b).</summary>
    public sealed record CounterSpell(int Slot, ZoneType Destination = ZoneType.Graveyard) : EffectDef, IUnpaidArm
    {
        internal override int? JoinedTargetSlot => Slot;

        internal override EffectDef AtJoinedTarget(int slot) => this with { Slot = slot };

        PaymentOffer? IUnpaidArm.OfferToAvoid(Player payer, ManaCost mana, IReadOnlyList<ICost>? other, EffectContext context) =>
            context.Target(Slot) is IStackObject target
                ? PaymentOffer.CounterUnless(payer, mana, StackEntry.Unwrap(target), context.SourceCard, other)
                    with { UsesLiveCounterValue = true }
                : null;

        internal override string? SourceIn(DefinitionSourceWriter writer) => Destination == ZoneType.Graveyard
            ? $"new EffectDef.CounterSpell({Slot})"
            : writer.Using("Majik.Core.Zones", $"new EffectDef.CounterSpell({Slot}, ZoneType.{Destination})");

        internal override BotIntent Intent => BotIntent.Counter;
        internal override bool HasInstructionValue => Destination == ZoneType.Graveyard;
        internal override int? InstructionTargetValue(Game.GameContext game, object candidate) =>
            candidate is IStackObject target ? InteractionWorth.Counter(game, target) : null;

        internal override int? CastPaymentValue(Game.GameContext game, ICard card, Game.SpellDefinition spell)
        {
            if ((uint)Slot >= spell.TargetRequests.Count) return 0;
            var chooser = new Targeting.TargetChooser(game.Self, card, SourceIsSpell: true);
            return Targeting.TargetEvaluator.Candidates(spell.TargetRequests[Slot].Spec, game, chooser)
                .OfType<ISpell>().Where(target => target.Controller != game.Self && target.Card is not null)
                .Select(target => Players.Agents.SacrificeTradePolicy.CardValue(target.Card) + 2).DefaultIfEmpty().Max();
        }

        internal override double ModeWorth(Players.Agents.ModeJudge.View view) => view.Counter(Slot);

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (Destination != ZoneType.Graveyard)
            {
                await ResolveCounter(context).ConfigureAwait(false);
                return;
            }

            if (context.Target(Slot) is IStackObject entry
                && OracleSpellBinder.LiveStack(null, context.Resolution, "counter a stack target") is { } stack)
                OracleSpellBinder.CounterSpell(stack, entry);
        }

        // A follow-up that says "countered this way" can read this instruction's result directly.
        internal ValueTask<CounterSpellResult> ResolveCounter(EffectContext context) =>
            context.Target(Slot) is IStackObject entry
                && OracleSpellBinder.LiveStack(null, context.Resolution, "counter a stack target") is { } stack
                    ? OracleSpellBinder.CounterSpellAsync(stack, entry, Destination, context.Resolution)
                    : ValueTask.FromResult(default(CounterSpellResult));
    }
}

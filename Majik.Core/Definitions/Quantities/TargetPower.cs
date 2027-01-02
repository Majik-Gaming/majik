using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The current power of the legal creature in a target slot (CR 208.3, 608.2b, 608.2h).</summary>
    internal sealed record TargetPower(int Slot) : QuantityDef
    {
        internal override bool ReadsTargetSlot => true;
        internal override bool RequiresCreatureTarget => true;

        internal bool SaysThatCreature { get; init; }
        public bool Toughness { get; init; }
        public bool SaysTarget { get; init; }

        internal override string PrintedObjectAmount => SaysTarget
            ? Toughness ? ObjectAmountWords.TargetCreatureToughness : ObjectAmountWords.TargetCreaturePower
            : Toughness ? ObjectAmountWords.ItsToughness
            : SaysThatCreature ? ObjectAmountWords.CreaturePower : ObjectAmountWords.ItsPower;

        internal override int? ForecastOnTarget(Permanent target) => Toughness ? target.GetEffectiveToughness() : target.GetEffectivePower();

        // CR 107.1b, 115.1: before the cast, the amount is above zero when some legal target would give more than zero.
        internal override bool AboveZero(Game.SpellEmptinessProbe probe) =>
            probe.Spell is not { } card
            || probe.Ctx.SpellDefinitions?.Invoke(card, probe.Caster)?.TargetRequests is not { } requests || Slot >= requests.Count
            || Targeting.TargetEvaluator.Candidates(requests[Slot].Spec, probe.Ctx,
                    new Targeting.TargetChooser(probe.Caster, card, SourceIsSpell: true))
                .OfType<Permanent>().Any(target => ForecastOnTarget(target) > 0);

        internal override int Evaluate(EffectContext context) =>
            context.Target(Slot) is Permanent { IsPresentOnBattlefield: true } permanent
                ? Read(permanent.CurrentCreatureBody()) : 0;

        private int Read((int? Power, int? Toughness) body) => (Toughness ? body.Toughness : body.Power) ?? 0;

        internal override int? FromLastTargetView(ObjectSnapshot last) => Toughness ? last.Toughness : last.Power;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.TargetPower({DefinitionLiterals.Number(Slot)})"
            + (SaysTarget ? Toughness ? " { SaysTarget = true, Toughness = true }" : " { SaysTarget = true }"
                : Toughness ? " { Toughness = true }" : SaysThatCreature ? " { SaysThatCreature = true }" : "");
    }
}

using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record CostDef
{
    /// <summary>A generic mana price fixed as the offer resolves (CR 107.3a, 107.4b, 608.2h).
    /// The instruction's controller determines the amount even when another player pays.</summary>
    public sealed record CountedMana(QuantityDef Amount, int BaseGeneric = 0) : CostDef
    {
        internal override (bool Supported, ManaCost? Mana) ResolutionPrice() => (true, null);

        internal override string? ResolutionManaWords(int targetSlot) => Amount.ResolutionManaWords(BaseGeneric, targetSlot);

        internal override ManaCost? ForecastResolutionMana(Players.Player caster, Cards.ICard casting, Spells.ISpell target,
            int? announcedX) => Amount.ForecastResolutionAmount(caster, casting, target, announcedX) is { } amount
                ? WithAmount(amount) : null;

        internal override ICost Bind(CostContext context) =>
            throw new NotSupportedException("This mana amount is read during resolution.");

        internal string? SourceIn(DefinitionSourceWriter writer) =>
            Amount.SourceIn(writer) is { } amount
                ? $"new CostDef.CountedMana({amount}, {DefinitionLiterals.Number(BaseGeneric)})" : null;

        internal ManaCost AtResolution(EffectContext context) => WithAmount(Amount.Evaluate(context));

        internal ManaCost WithAmount(int amount) =>
            ManaCost.Zero.AddGenericCost((int)Math.Clamp((long)BaseGeneric + amount, 0, int.MaxValue));
    }
}

using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The printed flip route uses these frames outside the generated definitions (#6187).</summary>
internal static class PrintedFlipFacesCases
{
    internal sealed class PrintedFlipFacesCreatureBoostAndGrantCase : NoGeneratedCardYetFrameCase<PrintedFlipFaces.CreatureBoostAndGrant>
    {
        protected override PrintedFlipFaces.CreatureBoostAndGrant Make() => new PrintedFlipFaces.CreatureBoostAndGrant(2, 2, "Flying",
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), default,
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)), TimingDef.AnyTime),
            "{R}: This creature gets +1/+0 until end of turn.");
    }

    internal sealed class PrintedFlipFacesFlipTriggerCase : NoGeneratedCardYetFrameCase<PrintedFlipFaces.FlipTrigger>
    {
        protected override PrintedFlipFaces.FlipTrigger Make() => new PrintedFlipFaces.FlipTrigger(PrintedFlipFaces.TriggerKind.Life, 30,
            "When you have 30 or more life, flip this creature.");
    }

    internal sealed class PrintedFlipFacesSpiritOrArcaneCounterCase : NoGeneratedCardYetFrameCase<PrintedFlipFaces.SpiritOrArcaneCounter>
    {
        protected override PrintedFlipFaces.SpiritOrArcaneCounter Make() => new PrintedFlipFaces.SpiritOrArcaneCounter(
            "Whenever you cast a Spirit or Arcane spell, you may put a ki counter on this creature.");
    }
}

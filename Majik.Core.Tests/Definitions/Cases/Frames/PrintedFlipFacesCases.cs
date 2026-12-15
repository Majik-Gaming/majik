using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in PrintedFlipFaces (#6085, PR B).</summary>
internal static class PrintedFlipFacesCases
{
    internal sealed class PrintedFlipFacesCreatureBoostAndGrantCase : NoCardYetFrameCase<PrintedFlipFaces.CreatureBoostAndGrant>
    {
        protected override PrintedFlipFaces.CreatureBoostAndGrant Make() => new PrintedFlipFaces.CreatureBoostAndGrant(2, 2, "Flying",
            new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{R}")), default,
                EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(0)), TimingDef.AnyTime),
            "{R}: This creature gets +1/+0 until end of turn.");
    }

    internal sealed class PrintedFlipFacesFlipTriggerCase : NoCardYetFrameCase<PrintedFlipFaces.FlipTrigger>
    {
        protected override PrintedFlipFaces.FlipTrigger Make() => new PrintedFlipFaces.FlipTrigger(PrintedFlipFaces.TriggerKind.Life, 30,
            "When you have 30 or more life, flip this creature.");
    }

    internal sealed class PrintedFlipFacesSpiritOrArcaneCounterCase : NoCardYetFrameCase<PrintedFlipFaces.SpiritOrArcaneCounter>
    {
        protected override PrintedFlipFaces.SpiritOrArcaneCounter Make() => new PrintedFlipFaces.SpiritOrArcaneCounter(
            "Whenever you cast a Spirit or Arcane spell, you may put a ki counter on this creature.");
    }
}

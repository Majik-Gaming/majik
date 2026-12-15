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

/// <summary>The frame cases of the records declared in LevelBandActivation (#6085, PR B).</summary>
internal static class LevelBandActivationCases
{
    internal sealed class LevelBandActivationCase : NoCardYetFrameCase<LevelBandActivation>
    {
        protected override LevelBandActivation Make() => new LevelBandActivation(new PtEffects.Band(2, 4, 3, 3),
            Seq.Of(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.TapSelf()), default,
                EffectDef.Grant(new Affected.ThisObject(), "Flying"), TimingDef.AnyTime)));
    }
}

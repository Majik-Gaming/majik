using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>Pieces the cases and <c>DefinitionRecordsTests</c> build their values from.</summary>
internal static class RecordParts
{
    internal static ObjectFilter Artifact() => ObjectFilter.Is(CardType.Artifact);

    internal static ModeDef Mode(string text, string target = "target creature") =>
        new(text, Seq.Of(TargetSpec.Target(target)), EffectDef.Pump(new Affected.Target(0), QuantityDef.Of(1), QuantityDef.Of(1)));

    internal static AsEntersChoiceDef Choice() =>
        new(ChoiceSlot.Creature, ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other, "Choose another creature");
}

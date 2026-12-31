using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;

namespace Majik.Core.Definitions;

/// <summary>CR 615.5, 615.12. A permanent prevents incoming damage and removes its own counters.</summary>
public sealed record CounterDamagePreventionDef(bool RequiresCounter, bool PerPoint, bool SeparateSentence,
    bool CreatureFirst, bool UsesPronoun) : FrameDef
{
    internal override string SourceIn(DefinitionSourceWriter writer) =>
        $"new CounterDamagePreventionDef({Boolean(RequiresCounter)}, {Boolean(PerPoint)}, "
            + $"{Boolean(SeparateSentence)}, {Boolean(CreatureFirst)}, {Boolean(UsesPronoun)})";

    private static string Boolean(bool value) => value ? "true" : "false";

    internal override void Materialize(FrameBuildContext context)
    {
        var ability = context.Add(new FrameBuildContext.StaticAbility());
        context.Replace(new CounterDamagePrevention((Permanent)context.Card, CounterType.PlusOnePlusOne,
            RequiresCounter, PerPoint), standingAbility: ability);
    }
}

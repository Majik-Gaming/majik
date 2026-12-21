using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.33a. One optional, fixed generic mana kicker cost.</summary>
internal sealed record FixedGenericKickerDef(int Amount) : FrameDef
{
    public int Amount { get; } = Amount > 0 ? Amount : throw new ArgumentOutOfRangeException(nameof(Amount));

    internal string ManaText => "{" + DefinitionLiterals.Number(Amount) + "}";

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedKicker(ManaCost.Parse(ManaText));
        context.AddMarker(new KeywordAbility(KickerAbilityDetector.KickerKeyword, context.Card, context.Owner)
            { Parameter = ManaText });
    }
}

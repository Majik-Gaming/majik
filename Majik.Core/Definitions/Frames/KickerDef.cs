using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.33a. One optional kicker cost that is mana alone, printed as <paramref name="ManaText"/>. A cost
/// with {X}, a second kicker and a cost that is not mana have no frame.</summary>
internal sealed record KickerDef(string ManaText) : FrameDef
{
    public string ManaText { get; } = ManaCostFamily.IsFixedCost(ManaText) ? ManaText
        : throw new ArgumentException("A kicker frame needs a fixed mana cost.", nameof(ManaText));

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedKicker(ManaCost.Parse(ManaText));
        context.AddMarker(new KeywordAbility(KickerAbilityDetector.KickerKeyword, context.Card, context.Owner)
            { Parameter = ManaText });
    }
}

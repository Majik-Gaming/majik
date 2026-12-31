using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions.Metadata;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>CR 702.33a–c. One printed kicker ability and the parts of its price.</summary>
internal sealed record KickerDef(string ManaText, bool Repeatable = false) : FrameDef
{
    [DefinitionDerived("The shared cast cost reader derives the parts from the printed price.")]
    internal Seq<CostDef> Costs { get; } = ReadPrice(ManaText, Repeatable) is { Count: > 0 } costs ? costs
        : throw new ArgumentException("Unsupported kicker price.", nameof(ManaText));

    internal ManaCost? Mana => Costs is [CostDef.Mana mana] ? ManaCost.Parse(mana.Cost) : null;

    internal string KeywordName => Repeatable ? "Multikicker" : "Kicker";

    /// <summary>The price as an offer names it: "Kicker {R}", "Kicker: sacrifice a creature".</summary>
    internal string Label => ManaText is ['{', ..] ? $"{KeywordName} {ManaText}"
        : $"{KeywordName}: {char.ToLowerInvariant(ManaText[0])}{ManaText[1..]}";

    internal static Seq<CostDef> ReadPrice(string words, bool repeatable)
    {
        if (ManaCostFamily.IsFixedCost(words))
        {
            var price = ManaCost.Parse(words);
            if (!repeatable || price.CheapestTotal > 0 && !words.Contains('/'))
                return Seq.Of<CostDef>(new CostDef.Mana(words));
            return default;
        }

        // Only fixed mana multikickers are printed in the supported pool.
        return repeatable ? default : CastCostRows.ReadPriceParts(words);
    }

    internal override void Materialize(FrameBuildContext context)
    {
        context.PrintedKicker(this);
        context.AddMarker(new KeywordAbility(KeywordName, context.Card, context.Owner) { Parameter = ManaText });
    }
}

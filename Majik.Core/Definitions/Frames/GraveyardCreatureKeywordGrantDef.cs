using System.Collections.Immutable;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>CR 109.5, 113.6b, 611.3a, 613.1f. A card in its owner's graveyard grants a keyword to
/// creatures that player controls while they control a land of the stated type.</summary>
public sealed record GraveyardCreatureKeywordGrantDef(CardSubtype LandType, string KeywordName) : FrameDef
{
    private static readonly ImmutableHashSet<ZoneType> Graveyard = ImmutableHashSet.Create(ZoneType.Graveyard);

    internal override void Materialize(FrameBuildContext context)
    {
        var land = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(LandType);
        var condition = new ConditionDef.YouControl(land);
        var affected = ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & condition.AsFilter();
        context.AddStatic(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(affected),
            new LayerPart.Abilities(AbilityChange.AddKeywords(KeywordName))))
        {
            FunctionsIn = Graveyard,
        });
    }
}

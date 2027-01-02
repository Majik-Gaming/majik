using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The C# of one part of an activation cost, for every family that writes an activated frame whose costs are not
/// fixed by the family (#6325). One spelling, so no two families write a cost differently.</summary>
internal static class ActivationCostSource
{
    /// <summary>The builder expression of <paramref name="cost"/>, adding what it needs to <paramref name="namespaces"/>; null
    /// when the cost has no spelling in a definition.</summary>
    internal static string? Write(CostDef cost, string cardName, SortedSet<string> namespaces)
    {
        if (cost is CostDef.RandomDiscard random) return $"new CostDef.RandomDiscard({DefinitionLiterals.Number(random.Count)})";
        if (cost is CostDef.Mana mana) return $"new CostDef.Mana({DefinitionLiterals.Literal(mana.Cost)})";
        if (cost is CostDef.Energy energy) return energy.ResourcePrice()?.Source;
        if (cost is CostDef.Life life) return $"new CostDef.Life({DefinitionLiterals.Number(life.Amount)})";
        if (cost is CostDef.LifeForCommanderIdentity) return "new CostDef.LifeForCommanderIdentity()";
        if (cost is CostDef.LifeX) return "new CostDef.LifeX()";
        if (cost is CostDef.TapSelf) return "new CostDef.TapSelf()";
        if (cost is CostDef.PutCounters { Blights: true } blight)
            return $"CostDef.PutCounters.Blight({DefinitionLiterals.Number(blight.Count)})";
        if (cost is CostDef.PutCounters put && ActivationCostRows.Placement.Accepts(put))
        {
            namespaces.Add("Majik.Core.Counters");
            return $"new CostDef.PutCounters({PutCountersEffectFamily.SourceOf(put.Counter)}, "
                + $"{DefinitionLiterals.Number(put.Count)}, CounterRecipient.Source, {DefinitionLiterals.SelfReference(put.PrintedReference, cardName)})";
        }
        if (cost is CostDef.RemoveCounters removal
            && PutCountersEffectFamily.PrintCounter(removal.Counter, removal.Count, onSource: true) is not null)
        {
            namespaces.Add("Majik.Core.Counters");
            return $"new CostDef.RemoveCounters({PutCountersEffectFamily.SourceOf(removal.Counter)}, "
                + $"{DefinitionLiterals.Number(removal.Count)}, {DefinitionLiterals.SelfReference(removal.PrintedReference, cardName)})";
        }
        if (cost is CostDef.TapPermanents tap)
        {
            var noun = DefinitionLiterals.Literal(tap.Noun);
            var start = tap.ChoosesX ? $"CostDef.TapPermanents.ChosenX({noun}"
                : $"new CostDef.TapPermanents({DefinitionLiterals.Number(tap.Count)}, {noun}";
            return start + (tap.ExcludeSource ? ", excludeSource: true)" : ")");
        }
        if (cost is CostDef.SacrificeSelf self) return WriteSacrificeSelf(self, cardName);
        if (cost == CostDef.ExileSelf.ThisArtifact) return "CostDef.ExileSelf.ThisArtifact";
        if (cost == CostDef.ExileSelf.FromGraveyard) return "CostDef.ExileSelf.FromGraveyard";
        if (cost is CostDef.ExileSelf exiled)
            return cardName.StartsWith(exiled.PrintedReference, StringComparison.Ordinal)
                ? $"new CostDef.ExileSelf({DefinitionLiterals.SelfReference(exiled.PrintedReference, cardName)})" : null;
        if (ActivationCostRows.DiscardSelf.Accepts(cost)) return "new CostDef.DiscardSelf()";
        if (cost is CostDef.Discard { Group: null } discard)
        {
            var count = DefinitionLiterals.Number(discard.Count);
            if (discard.Filter is null) return $"new CostDef.Discard({count})";
            if (TargetSpecSource.WriteFilter(discard.Filter) is not { } discarded) return null;
            namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", .. TargetSpecSource.NamespacesOf(discarded)]);
            return $"new CostDef.Discard({count}, {discarded})";
        }
        if (cost is CostDef.ReturnPermanents returned)
            return $"new CostDef.ReturnPermanents({DefinitionLiterals.Number(returned.Count)}, {DefinitionLiterals.Literal(returned.Noun)}"
                + (returned.YouControl ? ")" : ", false)");
        if (cost is not CostDef.Sacrifice other || !other.ResolutionPrice().Supported
            || TargetSpecSource.WriteFilter(other.Filter) is not { } filter) return null;
        namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types", .. TargetSpecSource.NamespacesOf(filter)]);
        var group = "";
        if (other.Group?.MinimumTotalPower is { } power)
        {
            namespaces.Add("Majik.Core.Costs");
            group = $", new ObjectCostGroup(MinimumTotalPower: {DefinitionLiterals.Number(power)}, Range: new ObjectCostRange())";
        }
        return $"new CostDef.Sacrifice({filter}, {DefinitionLiterals.Number(other.Count)}, {DefinitionLiterals.Literal(other.Noun)}{group})";
    }

    private static string? WriteSacrificeSelf(CostDef.SacrificeSelf self, string cardName)
    {
        if (self == CostDef.SacrificeSelf.ThisArtifact) return "CostDef.SacrificeSelf.ThisArtifact";
        if (self == CostDef.SacrificeSelf.ThisEquipment) return "CostDef.SacrificeSelf.ThisEquipment";
        if (self == CostDef.SacrificeSelf.ThisEnchantment) return "CostDef.SacrificeSelf.ThisEnchantment";
        if (self == CostDef.SacrificeSelf.ThisAura) return "CostDef.SacrificeSelf.ThisAura";
        if (self == CostDef.SacrificeSelf.ThisCreature) return "CostDef.SacrificeSelf.ThisCreature";
        if (self == CostDef.SacrificeSelf.ThisLand) return "CostDef.SacrificeSelf.ThisLand";
        if (self == CostDef.SacrificeSelf.ThisPermanent) return "CostDef.SacrificeSelf.ThisPermanent";
        if (self == CostDef.SacrificeSelf.It) return "CostDef.SacrificeSelf.It";
        return self.PrintedReference is { } reference && cardName.StartsWith(reference, StringComparison.Ordinal)
            ? $"new CostDef.SacrificeSelf({DefinitionLiterals.SelfReference(reference, cardName)})"
            : null;
    }
}

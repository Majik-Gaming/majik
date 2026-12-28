using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests;

// CR 722.2, 613.4c. Evaluate the printed modifiers separately from the
// expected base, so a base effect applied in the wrong order still fails.
internal static class StationSymbolBonuses
{
    internal static (int Power, int Toughness) For(TestGame game, Permanent ship, Permanent recipient)
    {
        var definition = NamedCardFactory.DefinitionOf(ship.Name);
        if (definition is null) return default;
        var charge = ship.Counters.Count(CounterType.Charge);
        var effects = definition.Faces[0].Abilities.OfType<StationSymbolDef>()
            .Where(symbol => symbol.Counters <= charge)
            .SelectMany(symbol => symbol.Abilities.OfType<AbilityDef.Static>())
            .Select(ability => ability.Effect)
            .Where(effect => effect.Parts.Any(part => part is LayerPart.PtModify))
            .ToArray();
        if (effects.Length == 0) return default;

        using var scope = game.Game.EnterScope();
        var view = LegacyBoard.Capture(game.Game).Compute();
        var source = new EffectScope(view, ship.Ref, ship.Controller!.Ref);
        var (power, toughness) = (0, 0);
        foreach (var effect in effects)
        {
            if (!effect.Affects.Select(source).Contains(recipient.Ref)) continue;
            foreach (var bonus in effect.Parts.OfType<LayerPart.PtModify>())
            {
                power += bonus.Delta.Power?.Evaluate(source, recipient.Ref) ?? 0;
                toughness += bonus.Delta.Toughness?.Evaluate(source, recipient.Ref) ?? 0;
            }
        }
        return (power, toughness);
    }
}

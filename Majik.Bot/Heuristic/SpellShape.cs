using System.Collections.Concurrent;
using System.Globalization;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Bot.Heuristic;

/// <summary>Data for a legacy spell whose complete text an engine line reader recognizes.</summary>
internal static class SpellShape
{
    private static readonly ConcurrentDictionary<string, EffectDef?> Cache = new();
    public static EffectDef? Of(ICard card, SpellDefinition? definition) => definition?.Effect
        ?? (definition is null && card is Card { Definition.Faces: [var face] } ? face.Spell?.Effect : null)
        ?? (card is not Card { Definition: not null }
            && (card.HasType(CardType.Instant) || card.HasType(CardType.Sorcery))
            ? Cache.GetOrAdd(card.Name, Read) : null);

    private static EffectDef? Read(string name)
    {
        if (SharedCardData.Repo.GetByName(name) is not { } row) return null;
        var oracle = row.OracleText ?? "";
        var pumpFamily = new PumpUntilEndOfTurnFamily();
        if (pumpFamily.Read(row, oracle) is { } pump) return pumpFamily.DefineSpell(pump)?.Effect;
        if (new TargetCreatureGetsFamily().Read(row, oracle) is not { } target) return null;
        var slash = target.Parameters.IndexOf('/');
        var power = int.Parse(target.Parameters.AsSpan(0, slash), CultureInfo.InvariantCulture);
        var toughness = int.Parse(target.Parameters.AsSpan(slash + 1), CultureInfo.InvariantCulture);
        return EffectDef.Pump(new Affected.Target(0), new QuantityDef.Fixed(power), new QuantityDef.Fixed(toughness));
    }
}

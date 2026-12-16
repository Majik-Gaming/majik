using System.Reflection;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6454 — a defined instant or sorcery that only boosts creatures is one the bot
/// can read (<see cref="Majik.Bot.Heuristic.SpellShape"/>): a new wording of a
/// pump would otherwise be cast again with no one to help.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PumpSpellsAreJudgedTests
{
    [Fact]
    public void EveryDefinedPumpSpell_IsRead()
    {
        var pumps = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: var effect } && OnlyBoosts(effect))
            .Select(d => d.Name)
            .ToList();

        using var game = new TestGame();
        var unread = pumps
            .Where(name => Majik.Bot.Heuristic.SpellShape.Of(game.Place(game.Alice, name, ZoneType.Hand)) is null)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(pumps.Count >= 17, $"only {pumps.Count} pump definitions found");
        Assert.True(unread.Count == 0, "Not read by SpellShape: " + string.Join(", ", unread));
    }

    private static bool OnlyBoosts(EffectDef effect) => effect switch
    {
        EffectDef.ModifyPt or EffectDef.GrantKeywords => true,
        EffectDef.Sequence sequence => sequence.Steps.All(OnlyBoosts),
        _ => false,
    };
}

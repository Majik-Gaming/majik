using System.Reflection;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>
/// #6454 — a defined instant or sorcery that only boosts creatures is one the bot
/// can read (<see cref="Majik.Core.Game.SpellDefinition.Effect"/>): a new wording of a
/// pump would otherwise be cast again with no one to help.
/// </summary>
[Trait("Category", "Guard")]
public sealed class PumpSpellsAreJudgedTests
{
    [Fact]
    public void EveryDefinedPumpSpell_WithOnlyOpposingCreatures_IsHeld()
    {
        var pumps = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: var effect } && OnlyBoosts(effect))
            .Select(d => d.Name)
            .ToList();

        using var game = new TestGame();
        game.Place(game.Bob, "Hill Giant");
        var context = game.Context(game.Alice);
        var unread = pumps
            .Where(name => !Majik.Bot.Search.EmptySpellRule.DoesNothing(context, game.Alice,
                game.Place(game.Alice, name, ZoneType.Hand), free: false))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(pumps.Count >= 17, $"only {pumps.Count} pump definitions found");
        Assert.True(unread.Count == 0, "Pump offered with only opposing creatures: " + string.Join(", ", unread));
    }

    private static bool OnlyBoosts(EffectDef effect) => effect switch
    {
        EffectDef.ModifyPt or EffectDef.GrantKeywords => true,
        EffectDef.Sequence sequence => sequence.Steps.All(OnlyBoosts),
        _ => false,
    };
}

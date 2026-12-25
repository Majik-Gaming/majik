using System.Reflection;
using Majik.Bot.Search;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>A spell that destroys, exiles or damages and then does more ("Destroy target creature. You gain 3 life.", CR 608.2c)
/// is not cast for the second step when only the bot's own permanents are there to lose.</summary>
[Trait("Category", "Guard")]
public sealed class RemovalWithARiderIsJudgedTests
{
    [Fact]
    public void EveryDefinedRemovalWithARider_WithOnlyTheBotsOwnToTake_IsHeld()
    {
        var spells = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: EffectDef.Instructions steps }
                && steps.Steps.Any(TakesAPermanent))
            .Select(d => d.Name)
            .ToList();

        using var game = new TestGame();
        foreach (var mine in new[] { "Wind Drake", "Craw Wurm", "Glorious Anthem", "Ornithopter", "Mountain" }) game.Place(game.Alice, mine);
        ((Permanent)game.Alice.Zones.Battlefield.GetCards().First()).Tap();
        var context = game.Context(game.Alice);
        var offered = spells.Where(name => !EmptySpellRule.DoesNothing(context, game.Alice,
            game.Place(game.Alice, name, ZoneType.Hand), free: false)).Order(StringComparer.Ordinal).ToList();

        Assert.True(spells.Count >= 60, $"only {spells.Count} such definitions found");
        // Damage to any target or to a player has the opponent to hit; a spell with no legal target can't be cast (CR 601.2c).
        offered.RemoveAll(name =>
        {
            var card = game.Alice.Zones.Hand.GetCards().First(held => held.Name == name);
            var pool = TargetEvaluator.Pool(context.SpellDefinitions!(card, game.Alice)!.TargetRequests[0].Spec, context,
                new TargetChooser(game.Alice, card, SourceIsSpell: true));
            return pool.Count == 0 || pool.Contains(game.Bob);
        });
        Assert.True(offered.Count == 0, "Offered with only the bot's own to take: " + string.Join(", ", offered));
    }

    // Every ordinary cast, both bots: a defined spell whose first target takes a harm, rider or not.
    [Fact]
    public async Task EveryDefinedHarm_WithOnlyTheBotsOwnToTake_IsProposedByNeitherBot()
    {
        var spells = typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: { } effect } && HarmsTheFirstTarget(effect))
            .Select(d => d.Name)
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.True(spells.Count >= 150, $"only {spells.Count} such definitions found");

        var offered = new List<string>();
        foreach (var name in spells)
        {
            using var game = new TestGame();
            foreach (var mine in new[] { "Wind Drake", "Craw Wurm", "Glorious Anthem", "Ornithopter" }) game.Place(game.Alice, mine);
            foreach (var land in new[] { "Plains", "Island", "Swamp", "Mountain", "Forest" })
                for (var i = 0; i < 4; i++) game.Place(game.Alice, land);
            game.SetTurn(game.Alice);
            var card = game.Place(game.Alice, name, ZoneType.Hand);
            var context = game.Context(game.Alice);
            if (context.SpellDefinitions!(card, game.Alice) is not { TargetRequests.Count: > 0 } definition) continue;
            // An "up to" harm reaches no side when it takes nothing, and words that name the bot's own leave no choice.
            var first = definition.TargetRequests[0];
            if (first.MinTargets == 0 || first.Spec.Description.Contains("you control", StringComparison.OrdinalIgnoreCase)) continue;
            var pool = TargetEvaluator.Pool(definition.TargetRequests[0].Spec, context,
                new TargetChooser(game.Alice, card, SourceIsSpell: true));
            // An opponent to hit, or no legal target at all (CR 601.2c).
            if (pool.Count == 0 || pool.Contains(game.Bob)) continue;

            var engine = await new HeuristicBotAgent().ChoosePriorityActionAsync(context);
            if (engine is PriorityAction.CastSpell cast && ReferenceEquals(cast.Card, card)) offered.Add($"engine bot: {name}");
            if (LegalActionEnumerator.ForPriority(context, game.Alice).OfType<PriorityAction.CastSpell>()
                    .Any(c => ReferenceEquals(c.Card, card))) offered.Add($"client bot: {name}");
        }
        Assert.True(offered.Count == 0, "Offered with only the bot's own to take: " + string.Join(", ", offered));
    }

    private static bool HarmsTheFirstTarget(EffectDef effect) =>
        effect is EffectDef.Instructions steps
            ? steps.Steps.Any(HarmsTheFirstTarget)
            : effect is not EffectDef.ExileThenReturn
                && effect.DescribeRecipientChange() is { Helps: false, Who: Affected.Target { Slot: 0 } };

    [Theory]
    [InlineData("Lich's Caress")]
    [InlineData("Gild")]
    [InlineData("Infernal Grasp")]
    [InlineData("Pharika's Cure")]
    [InlineData("Reckless Spite")]
    [InlineData("Time Wipe")]
    public void ItIsOfferedOnceAnOpponentHasSomethingToLose(string name)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Craw Wurm");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WWWUUUBBBBB");
        game.SetTurn(game.Alice);
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

        Assert.False(Offered());
        game.Place(game.Bob, "Hill Giant");
        Assert.True(Offered());
    }

    // CR 608.2d: with nothing to destroy, only the bot's own creature would come back.
    [Fact]
    public void TimeWipe_OnAnEmptyTable_IsHeld()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Time Wipe", ZoneType.Hand);

        Assert.True(EmptySpellRule.DoesNothing(game.Context(game.Alice), game.Alice, spell, free: false));
    }

    private static bool TakesAPermanent(EffectDef step) => step is EffectDef.Destroy or EffectDef.Exile or EffectDef.DealDamage;
}

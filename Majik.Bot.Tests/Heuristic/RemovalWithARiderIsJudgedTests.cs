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
                && (steps.Steps.Any(TakesAPermanent) || Targeted(steps).Any(change => !change.Helps)))
            .Select(d => d.Name)
            .ToList();

        using var game = WithLibraries();
        foreach (var mine in new[] { "Wind Drake", "Craw Wurm", "Glorious Anthem", "Ornithopter", "Mountain" }) game.Place(game.Alice, mine);
        ((Permanent)game.Alice.Zones.Battlefield.GetCards().First()).Tap();
        var context = game.Context(game.Alice);
        var offered = spells.Where(name => !EmptySpellRule.DoesNothing(context, game.Alice,
            game.Place(game.Alice, name, ZoneType.Hand), free: false)).Order(StringComparer.Ordinal).ToList();

        Assert.True(spells.Count >= 60, $"only {spells.Count} such definitions found");
        // Damage to any target or to a player has the opponent to hit.
        offered.RemoveAll(name => NoneOrNoneNeeded(game, name, out var pool) || pool.Contains(game.Bob));
        Assert.True(offered.Count == 0, "Offered with only the bot's own to take: " + string.Join(", ", offered));
    }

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
        // Two: Reckless Spite must have two targets, and one for one is no gain.
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Hill Giant");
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

    // A pump or a counter helps what it names: with only the other side's creatures to name, the card or token beside it
    // does not pay for the help (CR 608.2c).
    [Fact]
    public void EveryDefinedHelpWithARider_WithOnlyTheOtherSidesToHelp_IsHeld()
    {
        var spells = DefinedSteps().Where(d => Targeted(d.Spell).Any(change => change.Helps)).Select(d => d.Name).ToList();

        using var game = WithLibraries();
        foreach (var theirs in new[] { "Wind Drake", "Craw Wurm" }) game.Place(game.Bob, theirs);
        var context = game.Context(game.Alice);
        var offered = spells.Where(name => !EmptySpellRule.DoesNothing(context, game.Alice,
            game.Place(game.Alice, name, ZoneType.Hand), free: false)).Order(StringComparer.Ordinal).ToList();

        Assert.True(spells.Count >= 25, $"only {spells.Count} such definitions found");
        offered.RemoveAll(name => NoneOrNoneNeeded(game, name, out _));
        Assert.True(offered.Count == 0, "Offered with only the other side's to help: " + string.Join(", ", offered));
    }

    [Theory]
    [InlineData("Titan's Strength")]
    [InlineData("Moment of Triumph")]
    [InlineData("Kindled Heroism")]
    public void APumpIsOfferedOnceTheBotHasACreature(string name)
    {
        using var game = new TestGame();
        game.Place(game.Bob, "Craw Wurm");
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, "WWWUUUBBBRRRGG");
        game.SetTurn(game.Alice);
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.CastSpell>().Any(cast => ReferenceEquals(cast.Card, spell));

        Assert.False(Offered());
        game.Place(game.Alice, "Hill Giant");
        Assert.True(Offered());
    }

    // No legal target, so it can't be cast (CR 601.2c), or "up to one", cast with none for what is beside it (CR 115.6).
    private static bool NoneOrNoneNeeded(TestGame game, string name, out IReadOnlyList<object> pool)
    {
        var context = game.Context(game.Alice);
        var card = game.Alice.Zones.Hand.GetCards().First(held => held.Name == name);
        var request = context.SpellDefinitions!(card, game.Alice)!.TargetRequests[0];
        pool = TargetEvaluator.Pool(request.Spec, context, new TargetChooser(game.Alice, card, SourceIsSpell: true));
        return pool.Count == 0 || request.MinTargets == 0;
    }

    // With an empty library the bot holds every spell that draws, whatever it targets (CR 704.5b).
    private static TestGame WithLibraries()
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Plains", 20)]);
        return new TestGame(seat, seat);
    }

    private static IEnumerable<(string Name, EffectDef.Instructions Spell)> DefinedSteps() =>
        typeof(CardDefinition).Assembly.GetTypes()
            .Where(t => t.Namespace?.StartsWith("Majik.Core.CardData.Defined", StringComparison.Ordinal) == true)
            .Select(t => t.GetProperty("Definition", BindingFlags.Public | BindingFlags.Static)?.GetValue(null))
            .OfType<CardDefinition>()
            .Where(d => d.Faces.Count == 1 && d.Faces[0].Spell is { Effect: EffectDef.Instructions })
            .Select(d => (d.Name, (EffectDef.Instructions)d.Faces[0].Spell!.Effect));

    private static IEnumerable<EffectDef.RecipientChange> Targeted(EffectDef effect) => effect is EffectDef.Sequence sequence
        ? sequence.Steps.SelectMany(Targeted)
        : effect.DescribeRecipientChange() is { Who: Affected.Target } change ? [change] : [];

    private static bool TakesAPermanent(EffectDef step) => step is EffectDef.Destroy or EffectDef.Exile or EffectDef.DealDamage;
}

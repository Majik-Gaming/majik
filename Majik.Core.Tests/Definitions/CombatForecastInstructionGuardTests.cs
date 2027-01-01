using System.Reflection;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>A bot weighs what a watcher does before it attacks. An instruction that answers with nothing is counted as
/// nothing, so it stands here with the reason, and the next watched event adds its own or answers.</summary>
[Trait("Category", "Guard")]
public sealed class CombatForecastInstructionGuardTests
{
    private const string Pump = "It changes the attacker for this combat. The pump forecast weighs fixed numbers, and nothing weighs the rest.";
    private const string Later = "It pays after this combat. A bot attacks with or without it.";
    private const string OnTheWatcher = "It changes the watcher, and no public count says what that is worth to the attacker.";

    private static readonly Dictionary<Type, string> CountedAsNothing = new()
    {
        [typeof(EffectDef.ModifyPt)] = Pump,
        [typeof(EffectDef.WhereX)] = Pump,
        [typeof(EffectDef.GrantKeywords)] = Pump,
        [typeof(EffectDef.LoseKeyword)] = Pump,
        [typeof(EffectDef.DoubleCounters)] = Pump,
        [typeof(EffectDef.MayPay)] = Pump,
        [typeof(EffectDef.SacrificeSource)] = OnTheWatcher,
        [typeof(EffectDef.DelayedObjectAction)] = "DelayedCombatValue weighs the departures after combat damage.",
        [typeof(EffectDef.LibraryLook)] = Later,
        [typeof(EffectDef.LookAndTakeToHand)] = Later,
        [typeof(EffectDef.SearchForLands)] = Later,
        [typeof(EffectDef.KeywordAction)] = Later,
        [typeof(EffectDef.Destroy)] = "TappedHostValue counts it: the Aura's host is destroyed before combat damage.",
        [typeof(EffectDef.Exile)] = "It removes a creature that its own Aura already keeps out of combat.",
    };

    [Fact]
    public void EveryInstructionOfAForecastWatcherAnswersOrIsNamed()
    {
        var silent = new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var used = new HashSet<Type>();
        foreach (var entry in GeneratedCardInventory.Entries)
        foreach (var frame in entry.Declaration.Faces.SelectMany(face => face.Abilities).OfType<TriggeredAbilityDef>())
        {
            if (frame is not { If: null, When.CombatForecast: not null, Targets.Count: 0 }
                || frame.When is TriggerDef.BlockChange { Kind: not TriggerDef.BlockEventKind.AttacksOrBlocks }) continue;
            foreach (var effect in Steps(frame.Effect).Where(effect => !Answers(effect)))
            {
                if (CountedAsNothing.ContainsKey(effect.GetType())) used.Add(effect.GetType());
                else if (silent.TryGetValue(effect.GetType().Name, out var cards)) cards.Add(entry.Name);
                else silent.Add(effect.GetType().Name, new(StringComparer.Ordinal) { entry.Name });
            }
        }

        Assert.True(silent.Count == 0, $"Answer {nameof(EffectDef.AttackInstructionValue)}, or name the instruction here with the reason: "
            + string.Join("; ", silent.Select(row => $"{row.Key} ({string.Join(", ", row.Value)})")));
        Assert.Equal(CountedAsNothing.Keys.Select(type => type.Name).Order(), used.Select(type => type.Name).Order());
    }

    [Theory]
    [InlineData("Slumbering Dragon")]
    [InlineData("Thantis, the Warweaver")]
    public void GrowingTheDefendersWatcherCostsTheAttacker(string card)
    {
        using var game = new TestGame();
        var definition = GeneratedCardInventory.Entries.Single(entry => entry.Name == card).Declaration;
        var counters = Assert.Single(definition.Faces.SelectMany(face => face.Abilities)
            .OfType<TriggeredAbilityDef>().Select(frame => frame.Effect).OfType<EffectDef.PutCounters>());
        Assert.Equal(-CreatureSacrificeActivationPolicy.CounterBonus,
            counters.AttackInstructionValue(new(game.Alice, game.Bob, game.Alice, game.Bob, game.Bob)));
    }

    private static IEnumerable<EffectDef> Steps(EffectDef effect) =>
        WatchedAttackValue.StepsOf(effect) is { } steps ? steps.SelectMany(Steps) : [effect];

    // WatchedAttackValue counts lost life and damage itself.
    private static bool Answers(EffectDef effect) => effect is EffectDef.LoseLife or EffectDef.DealDamage
        || Overrides(effect, nameof(EffectDef.AttackInstructionValue)) || Overrides(effect, nameof(EffectDef.AttackInstructionUntaps));

    private static bool Overrides(EffectDef effect, string method) =>
        effect.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.DeclaringType != typeof(EffectDef);
}

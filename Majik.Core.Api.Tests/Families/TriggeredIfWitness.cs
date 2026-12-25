using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record TriggeredWords
{
    /// <summary>The words of the line's intervening "if" (CR 603.4), which the game makes true.</summary>
    public string? If { get; init; }
}

/// <summary>What one game of a triggered line adds for "you" so that the words after "if" are true. The board already has
/// an artifact creature of every creature type, an enchantment, a green creature, a Forest and more than 8 power.</summary>
internal static class TriggeredIfWitness
{
    private static readonly Dictionary<string, Action<TestGame, Player>> Arrangements = new(StringComparer.Ordinal)
    {
        ["you control an artifact"] = Board,
        ["you control an artifact or enchantment"] = Board,
        ["you control an enchantment"] = Board,
        ["you control a green permanent"] = Board,
        ["you control a Dinosaur"] = Board,
        ["you control another Spirit"] = Board,
        ["you control another Wizard"] = Board,
        ["you control another Pirate"] = Board,
        ["you control another Human"] = Board,
        ["you control three or more creatures"] = Board,
        ["you control a creature with power 4 or greater"] = Board,
        ["you control a creature with power 5 or greater"] = Board,
        ["you control another creature with power 4 or greater"] = Board,
        ["creatures you control have total power 8 or greater"] = Board,
        ["you control an Equipment"] = (game, you) => Add(game, you,
            CardDefinition.Artifact("Fixture Blade", "{1}").WithSubtypes(CardSubtype.Equipment)),
        ["you control three or more artifacts"] = (game, you) => Times(3, i =>
            Add(game, you, CardDefinition.Artifact($"Fixture Relic {i}", "{1}"))),
        ["you control three or more tokens"] = (game, you) => Times(3, _ => TokenFactory.CreateClue(you, game.Services.Zones)),
        ["you control a blue permanent"] = (game, you) => Add(game, you, CardDefinition.Enchantment("Fixture Tide", "{U}")),
        ["you control an Island"] = (game, you) => game.Place(you, "Island"),
        ["you control two or more Islands"] = (game, you) => Times(2, _ => game.Place(you, "Island")),
        ["you control two or more Mountains"] = (game, you) => Times(2, _ => game.Place(you, "Mountain")),
        ["you control two or more Gates"] = (game, you) => Times(2, i =>
            Add(game, you, CardDefinition.Land($"Fixture Gate {i}").WithSubtypes(CardSubtype.Gate))),
        ["you control five or more lands"] = (game, you) => Times(4, _ => game.Place(you, "Forest")),
        ["you control a Basri planeswalker"] = (game, you) => Walker(game, you, CardSubtype.Basri),
        ["you control an Ajani planeswalker"] = (game, you) => Walker(game, you, CardSubtype.Ajani),
        ["you control a Teferi planeswalker"] = (game, you) => Walker(game, you, CardSubtype.Teferi),
        ["you control a Chandra planeswalker"] = (game, you) => Walker(game, you, CardSubtype.Chandra),
        [Entries] = (game, you) => Times(2, i =>
            game.Enter(you, (Card)DefinitionBuild.Build(CardDefinition.Artifact($"Fixture Guest {i}", "{1}").Build(), you))),
    };

    private const string Entries = "two or more nonland permanents entered the battlefield under your control this turn";

    public static bool Knows(string condition) => Arrangements.ContainsKey(condition);

    public static void Arrange(TestGame game, Player you, TriggeredWords words)
    {
        var condition = words.If!;
        // The attack's game runs a whole turn, which begins with no entries: they happen on the way to the attack.
        if (condition == Entries && words.Trigger.Contains("attacks", StringComparison.Ordinal))
        {
            game.Script(you).QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
            {
                Arrangements[condition](game, you);
                return PriorityAction.Pass;
            });
            return;
        }
        Arrangements[condition](game, you);
    }

    private static void Board(TestGame game, Player you)
    {
    }

    private static void Times(int count, Action<int> add)
    {
        for (var i = 0; i < count; i++) add(i);
    }

    private static void Add(TestGame game, Player you, CardDefinitionBuilder definition) =>
        game.Place(you, (Card)DefinitionBuild.Build(definition.Build(), you));

    private static void Walker(TestGame game, Player you, CardSubtype subtype)
    {
        var walker = (Permanent)DefinitionBuild.Build(
            CardDefinition.Planeswalker($"Fixture {subtype}", "{3}", 3).WithSubtypes(subtype).Build(), you);
        game.Place(you, (Card)walker);
        using (game.Game.EnterScope()) walker.Counters.Add(CounterType.Loyalty, 3);
    }
}

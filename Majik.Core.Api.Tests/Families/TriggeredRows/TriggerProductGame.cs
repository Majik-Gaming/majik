using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The event side of a product row's games: it makes the event of a head happen, the near misses of the head
/// among them, and says how often the ability triggers. A new event row brings one of these and no instruction.</summary>
internal abstract class TriggerEventGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggerEventGame> All { get; } = TriggeredLinePartition.Discover<TriggerEventGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    /// <summary>The words before the comma, each a shape the row holds.</summary>
    internal abstract IReadOnlyList<string> Heads { get; }

    /// <summary>Makes the events happen, resolving after each, for the ability of <paramref name="you"/>; returns how often
    /// it triggers.</summary>
    internal abstract Task<int> Cause(TestGame game, Player you, string head);

    /// <summary>The player whose objects the head speaks of: "you", or the last of your opponents.</summary>
    protected static Player Actor(TestGame game, Player you, string head) =>
        head.Contains("an opponent controls", StringComparison.Ordinal) ? game.Players.Last(seat => seat != you) : you;

    protected static Permanent Creature(TestGame game, Player owner, ZoneType zone = ZoneType.Battlefield) =>
        (Permanent)game.Place(owner,
            (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Grunt", "", 1, 4).Build(), owner), zone);
}

/// <summary>The instruction side: its words after the comma, and what one trigger must change. A new instruction row brings
/// one of these and no event.</summary>
internal abstract class TriggerInstructionGame : ITriggeredPartition
{
    internal static IReadOnlyList<TriggerInstructionGame> All { get; } = TriggeredLinePartition.Discover<TriggerInstructionGame>();

    internal abstract string Id { get; }
    string ITriggeredPartition.Id => Id;

    internal abstract IReadOnlyList<string> Words { get; }

    /// <summary>Reads the board now; the returned check asserts that the instruction happened this many times since, and
    /// reached no other player.</summary>
    internal abstract Action<int> Watch(TestGame game, Player you, Permanent source, string words);

    protected static Player[] Opponents(TestGame game, Player you) => [.. game.Players.Where(seat => seat != you)];

    protected static int Number(string words) => words.Contains(" two ", StringComparison.Ordinal) ? 2
        : words.Contains(" three ", StringComparison.Ordinal) ? 3 : 1;

    // Every seat's life: the change is exactly the named one, seat by seat.
    protected static Action<int> Life(TestGame game, Func<Player, int> perTrigger)
    {
        var before = game.Players.Select(seat => (seat, seat.LifeTotal)).ToArray();
        return times =>
        {
            foreach (var (seat, life) in before) Assert.Equal(life + times * perTrigger(seat), seat.LifeTotal);
        };
    }
}

/// <summary>One event head and one instruction of the product, played in a real game (CR 603.2, 603.3).</summary>
internal static class TriggerProductGame
{
    internal const string SourceName = "Fixture Source";

    internal static TriggeredAbilityDef Frame(string head, string words)
    {
        var line = $"{head}, {words}.";
        var frame = Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, TriggeredLineFamily.Host("this creature"), out _);
        Assert.True(frame is not null, "the grammar does not read: " + line);
        return frame!;
    }

    /// <summary>Plays the pair. <paramref name="owner"/> puts the source out and <paramref name="you"/> control it: the two
    /// differ for a control change (CR 108.3, 109.5).</summary>
    internal static async Task Play(TestGame game, Player owner, Player you, TriggerEventGame on, string head,
        TriggerInstructionGame then, string words)
    {
        var card = CardDefinition.Creature(SourceName, "", 2, 8).WithAbility(Frame(head, words));
        var source = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(card.Build(), owner));
        if (owner != you) source.ChangeController(you);
        var optional = words.StartsWith("you may ", StringComparison.Ordinal);
        if (optional)
            for (var i = 0; i < 4; i++) game.Script(you).QueueYesNo(true);
        var check = then.Watch(game, you, source, words);

        var times = await on.Cause(game, you, head);

        Assert.True(times > 0);
        check(times);
    }
}

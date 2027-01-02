using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Services;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the games of <see cref="CombatRestrictionThisTurnFamily"/> share: a card for each printed subject and one
/// just outside it, the payment of a printed cost, and what the combat rules say of one block.</summary>
internal static class CombatRestrictionGames
{
    internal const int ComparisonX = 3;
    private const string ComparedCreature = "target creature with power X or less";

    internal static void AnnounceX(TestGame game, Player you, string costs, int? x = null)
    {
        if (costs.Contains("{X}", StringComparison.Ordinal)) game.Script(you).QueueX(x ?? ComparisonX);
    }
    /// <summary>For each printed subject of the pool: a card it allows, a card it does not, and whose they are.</summary>
    private static (string Match, string Miss, bool Yours) Cards(string subject) => subject switch
    {
        "target creature" or "up to one target creature" or "enchanted creature" => ("Grizzly Bears", "Forest", false),
        // The illegal target shares the payer's battlefield. It must not supply the mana this proof withholds.
        "target creature you control" or "another target creature you control" => ("Grizzly Bears", "Jayemdae Tome", true),
        "target creature with power 2 or less" or "another target creature with power 2 or less"
            or "X target creatures with power 2 or less" => ("Grizzly Bears", "Hill Giant", false),
        ComparedCreature => ("Youthful Knight", "Serra Angel", false),
        "target creature with power 3 or less" => ("Hill Giant", "Serra Angel", false),
        "target creature you control with power 2 or less" or "another target creature you control with power 2 or less" =>
            ("Grizzly Bears", "Hill Giant", true),
        "target Merfolk" or "target Merfolk creature" => ("Merfolk of the Pearl Trident", "Grizzly Bears", false),
        "target Wall" => ("Wall of Wood", "Grizzly Bears", false),
        "target Goblin, Orc, or Pirate" => ("Raging Goblin", "Grizzly Bears", false),
        "target Ninja" or "target Ninja creature" => ("Ninja of the Deep Hours", "Grizzly Bears", false),
        "target Ninja or Turtle" => ("Horned Turtle", "Grizzly Bears", false),
        "target creature token" => ("Grizzly Bears", "Grizzly Bears", false),
        "target legendary creature" => ("Isamaru, Hound of Konda", "Grizzly Bears", false),
        _ => throw new ArgumentException($"No card stands for '{subject}'.", nameof(subject)),
    };

    public static Player ControllerOf(string subject, Player you, Player foe) => Cards(subject).Yours ? you : foe;

    /// <summary>A permanent the printed subject allows, under <paramref name="seat"/>'s control.</summary>
    public static Permanent Match(TestGame game, Player seat, string subject)
    {
        var card = subject == ComparedCreature
            ? game.Place(seat, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Test creature", "{2}{G}", 3, 2), seat))
            : (Permanent)game.Place(seat, Cards(subject).Match);
        return subject == "target creature token" ? TokenFactory.CreateCopies(card, seat, 1, game.Services.Zones).Single() : card;
    }

    internal static Permanent[] Targets(TestGame game, string words, Permanent subject) =>
        words.StartsWith("X target ", StringComparison.Ordinal)
            ? [subject, .. Enumerable.Range(1, ComparisonX - 1).Select(_ => Match(game, subject.Controller!, words))]
            : [subject];

    /// <summary>A permanent just outside the printed subject.</summary>
    public static Permanent Miss(TestGame game, Player seat, string subject) => subject == ComparedCreature
        ? game.Place(seat, (Permanent)DefinitionBuild.Build(CardDefinition.Creature("Other creature", "{3}{G}", 4, 2), seat))
        : (Permanent)game.Place(seat, Cards(subject).Miss);

    /// <summary>What a cost that is not mana or a tap is paid with.</summary>
    public static void Fodder(TestGame game, Player you, string costs)
    {
        if (costs.Contains("Discard a card", StringComparison.Ordinal)) game.Place(you, "Forest", ZoneType.Hand);
        // An artifact with no mana ability: one that made mana would pay a cost the game means to leave short.
        if (costs.Contains("Sacrifice an artifact", StringComparison.Ordinal)) game.Place(you, "Howling Mine");
        // Tapped: an untapped one would pay a mana of the cost before it is sacrificed (CR 601.2g).
        if (costs.Contains("Sacrifice an Island", StringComparison.Ordinal)) ((Permanent)game.Place(you, "Island")).Tap();
        // Permanents the cost taps: as many as it prints, none with an ability that would pay mana instead.
        if (costs.Split(", ").SingleOrDefault(part => part.StartsWith("Tap ", StringComparison.Ordinal)
            && part.Contains(" untapped ", StringComparison.Ordinal)) is { } tap)
        {
            var ask = TapCostEffectProof.Ask.Of(tap);
            for (var i = 0; i < ask.Count; i++) TapNouns.Fodder(game, you, ask.Noun, i);
        }
    }

    /// <summary>The mana symbols among the printed costs ({T} is a cost that is no mana).</summary>
    public static string ManaOf(string costs) =>
        string.Concat(costs.Split(", ").Where(part => part.StartsWith('{') && part != "{T}"))
            .Replace("{X}", $"{{{ComparisonX}}}", StringComparison.Ordinal);

    public static void PayMana(TestGame game, Player you, string costs)
    {
        if (ManaOf(costs) is { Length: > 0 } mana) ManaPayment.Add(game, you, ManaPayment.Pay(mana, 0, 0).Units);
    }

    /// <summary>What the offer, the hostile declaration and the bot's default all say of one blocker and one attacker.</summary>
    public static bool Offered(TestGame game, Permanent blocker, Permanent attacker)
    {
        var effects = game.Services.Effects;
        var defender = blocker.Controller!;
        var request = new BlockRequest(defender, [attacker], CombatDeclarationRules.EligibleBlockers(defender, effects),
            effects, game.Services.AttackRestrictions);
        var hostile = request.Check(new BlockPlan([new BlockerDeclaration(blocker, attacker)]));
        var offered = request.Eligible.Contains(blocker) && hostile is null;
        BlockLegality.CanBlock(blocker, attacker, out _, effects).Should().Be(offered);
        var bot = request.Repair(HeuristicBotAgent.ProposeBlocks(
            new GameContext(defender, game.Players, attacker.Controller!, 1, StepStateType.DeclareBlockers, game.Services.Stack),
            [attacker], request.Eligible));
        bot.Blockers.Should().OnlyContain(d => !ReferenceEquals(d.Blocker, blocker) || offered, "the bot's default obeys the restriction");
        return offered;
    }
}

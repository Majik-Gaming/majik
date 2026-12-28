using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever a [noun] you control deals combat damage to ..." and "one or more" (CR 510.2, 603.2c): two
/// attackers the noun names hit one player at one time, with one it does not name beside them.</summary>
internal static partial class TriggeredLineGames
{
    [GeneratedRegex(@"^Whenever (?<many>one or more|an?) (?<noun>(?<before>.*?) ?(?<kind>[A-Za-z-]+) you control(?<with> with [a-z]+)?)"
        + @" deals? combat damage to (?:a player|an opponent)$")]
    private static partial Regex Hits();

    private static async Task Hit(TestGame game, Player you, Player foe, TriggeredWords words, Permanent source,
        Board board, bool sourceLeaves)
    {
        var named = 0;
        var incoming = words.Trigger == WatchedCombatDamageEventGame.HitsYou;
        var active = incoming ? foe : you;
        var defender = incoming ? you : foe;
        var said = Hits().Match(words.Trigger);
        var (before_, kind, with) = (said.Groups["before"].Value, incoming ? "creature" : said.Groups["kind"].Value, said.Groups["with"].Value);
        kind = kind switch { "creatures" => "creature", "tokens" => "token", _ => kind };
        var narrow = before_.Length > 0 || kind is not "creature" || with.Length > 0;
        var attackers = new List<Permanent> { Raider(before_, kind, with, true), Raider(before_, kind, with, true) };
        if (narrow) attackers.Add(Raider(before_, kind, with, false));
        var firings = said.Groups["many"].Value == "one or more" ? 1 : 2;

        // "target artifact token you control": the board holds one, which does not attack.
        if (words.Subject.Contains("artifact token", StringComparison.Ordinal))
            board = board with { Yours = [.. board.Yours, Raider("artifact", "token", "", true, you)] };
        game.SetTurn(active);
        var targets = Chosen(words, board, source, you);
        Target(game, you, words, targets, () => source);
        if (words.Optional)
            for (var i = 0; i < firings; i++) game.Script(you).QueueYesNo(true);
        game.Script(active).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, defender))]));
        const StepStateType step = StepStateType.CombatDamage;
        Moment? before = null;
        Snap? after = null;
        // The board is read with the first ability on the stack, and again once combat is over, so a firing of a creature
        // the noun does not name is counted whichever damage step it came in (CR 510.4).
        void Watch() => game.Script(active).QueuePriorityAt(step, _ =>
        {
            if (game.Services.Stack.Count == 0) Watch();
            else
            {
                if (sourceLeaves) Leave(game, source);
                before = Look(game, words, source, you, targets, attackers, board);
            }

            return PriorityAction.Pass;
        });
        Watch();
        game.Script(active).QueuePriorityAt(StepStateType.EndOfCombat, _ =>
        {
            after = Capture(game, words);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(active);
        before.Should().NotBeNull($"'{words.Trigger}' triggers on the damage");
        after.Should().NotBeNull("priority comes back once the abilities have resolved");
        Compare(game, you, words, before!, after!, firings);

        // A creature the noun names, or one it lacks a word of.
        Permanent Raider(string adjective, string noun, string rider, bool counted, Player? owner = null)
        {
            // Each has a name of its own, so two legendary ones both stay (CR 704.5j).
            var definition = CardDefinition.Creature($"Fixture Raider {++named}", "", 1, 4);
            var token = false;
            switch (noun)
            {
                case "creature" or "token": break;
                default:
                    if (counted) definition.WithSubtypes(AffectedGroupFamily.SubtypeByPlural(noun) ?? Subtype(noun));
                    break;
            }

            if (noun == "token") token = counted;
            // One the noun does not name deals its damage first, by itself (CR 702.7b): a game that took it for one would
            // fire once more, "one or more" too.
            if (!counted) definition.WithKeyword("First strike");
            switch (adjective)
            {
                case "": break;
                case "artifact" or "historic":
                    if (counted) definition.WithType(CardType.Artifact);
                    break;
                case "creature" when noun == "token": break;
                case "legendary":
                    if (counted) definition.WithSupertype(CardSupertype.Legendary);
                    break;
                case "nontoken": token = !counted; break;
                case "non-Human":
                    if (!counted) definition.WithSubtypes(CardSubtype.Human);
                    break;
                default: throw new NotSupportedException($"The games have no attacker for '{words.Trigger}'.");
            }

            switch (rider)
            {
                case "": break;
                case " with deathtouch":
                    if (counted) definition.WithKeyword("Deathtouch");
                    break;
                case " with shadow":
                    if (counted) definition.WithKeyword("Shadow");
                    break;
                case " with flying":
                    if (counted) definition.WithKeyword("Flying");
                    break;
                default: throw new NotSupportedException($"The games have no attacker for '{words.Trigger}'.");
            }

            owner ??= active;
            var raider = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
            raider.ClearSummoningSickness();
            raider.IsToken = token;
            return raider;
        }
    }
}

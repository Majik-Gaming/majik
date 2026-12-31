using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Whenever you attack" and its kin (CR 508.1, 508.3): one declaration, split between the opponents, and the
/// attacks the words do not count.</summary>
internal static partial class TriggeredLineGames
{
    [GeneratedRegex(@"^Whenever (?:you attack(?: with (?<n>one|two|three|four|five) or more (?<noun>[^,]+))?"
        + @"|one or more (?<noun>[^,]+) you control attack|one or more creatures you control with (?<keyword>[^,]+) attack"
        + @"|one or more (?<goaded>goaded )?(?<noun>creatures) (?<any>attack))$")]
    private static partial Regex Declarations();

    private static async Task Declare(TestGame game, Player you, Player foe, TriggeredWords words, Permanent source,
        Board board, bool sourceLeaves)
    {
        var said = Declarations().Match(words.Trigger);
        var atLeast = said.Groups["n"].Success ? Majik.Core.CardText.LineText.NumberOf(said.Groups["n"].Value) : 1;
        var noun = said.Groups["keyword"].Success ? $"creatures with {said.Groups["keyword"].Value}" : said.Groups["noun"].Value;
        var goaded = said.Groups["goaded"].Success;
        // Any player's attack is another player's here: it and its attackers are on the other side of the table.
        var active = said.Groups["any"].Success ? foe : you;
        var foes = game.Players.Where(seat => seat != active).ToArray();

        // One fewer of those the words count attack, and creatures they do not count: nothing triggers.
        var hasNearMiss = goaded || noun is not ("" or "creatures");
        if (atLeast > 1 || hasNearMiss)
        {
            var short_ = Enumerable.Range(0, atLeast - 1).Select(_ => Attacker(game, active, noun, counted: true))
                .Concat(hasNearMiss ? [Attacker(game, active, noun, counted: false)] : [])
                .Concat(noun.StartsWith(Nontoken, StringComparison.Ordinal) ? [Token(Attacker(game, active, noun, counted: true))] : [])
                .ToArray();
            using (game.Game.EnterScope())
                LiveAttack.Announce(LiveAttack.Declare(active, foes[0], short_));
            game.Services.Triggers.PendingCount.Should().Be(0, $"too few of those '{words.Trigger}' counts attack");
        }

        var attacks = Enumerable.Range(0, atLeast + 1)
            .Select(i => new AttackerDeclaration(Attacker(game, active, noun, counted: true), foes[i % foes.Length]))
            .ToArray();
        game.SetTurn(active);
        if (goaded)
        {
            using var scope = game.Game.EnterScope();
            foreach (var attack in attacks) game.Game.Goad(active, attack.Attacker, DurationDef.Indefinite);
        }
        var targetBoard = active != you && words.Subject.Contains("attacking", StringComparison.Ordinal)
            ? board with { Yours = board.Theirs, Theirs = board.Yours } : board;
        var targets = Chosen(words, targetBoard, source, you);
        Target(game, you, words, targets, () => source);
        // "target attacking ..." and "attacking creatures": what is chosen attacks too, and those declared are the attackers.
        var attacking = words.Subject.Contains("attacking", StringComparison.Ordinal);
        if (attacking)
            attacks = [.. attacks, .. (targets ?? []).Select(chosen => new AttackerDeclaration(chosen, foes[0]))];
        Permanent[] declared = attacking ? [.. attacks.Select(attack => attack.Attacker)] : [];
        if (words.Optional) game.Script(you).QueueYesNo(true);
        game.Script(active).QueueAttackers(new CombatPlan(attacks));
        const StepStateType step = StepStateType.DeclareAttackers;
        Moment? before = null;
        Snap? after = null;
        game.Script(you).QueuePriorityAt(step, _ =>
        {
            if (sourceLeaves) Leave(game, source);
            before = Look(game, words, source, you, targets, declared, board);
            return PriorityAction.Pass;
        });
        game.Script(you).QueuePriorityAt(step, CaptureAfter);
        PriorityAction CaptureAfter(Majik.Core.Game.GameContext view)
        {
            if (words.Own is DrawDiscardReflexiveEffectGame
                && view.Stack.GetAll().OfType<Majik.Core.Abilities.TriggeredAbility>().Any(firing => firing.IsReflexive))
                game.Script(you).QueuePriorityAt(step, CaptureAfter);
            else after = Capture(game, words);
            return PriorityAction.Pass;
        }
        await game.RunTurnAsync(active);
        before.Should().NotBeNull($"'{words.Trigger}' triggers on the declaration");
        after.Should().NotBeNull("priority comes back once the ability has resolved");
        Compare(game, you, words, before!, after!);
    }

    private const string Nontoken = "nontoken ";

    // CR 111.1: the same creature as a token is not one a "nontoken" noun counts.
    private static Permanent Token(Permanent creature)
    {
        creature.IsToken = true;
        return creature;
    }

    // A creature of the plural noun, or one that lacks what the noun asks beside "creature". Every one is a card, not a token.
    private static Permanent Attacker(TestGame game, Player owner, string noun, bool counted)
    {
        if (noun.StartsWith(Nontoken, StringComparison.Ordinal)) noun = noun[Nontoken.Length..];
        var power = Regex.Match(noun, @"^creatures with power (\d+) or greater$") is { Success: true } least
            ? int.Parse(least.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
        var definition = CardDefinition.Creature("Fixture Attacker", "", counted && power > 0 ? power : 1, 4);
        const string WithKeyword = "creatures with ";
        var keyword = noun.StartsWith(WithKeyword, StringComparison.Ordinal)
            && Majik.Core.Abilities.KeywordNames.TryCanonical(noun[WithKeyword.Length..], out var printed) ? printed : null;
        if (counted && keyword is not null) definition.WithKeyword(keyword);
        if (!counted && noun == "suspected creatures") definition.WithKeyword("Menace");
        var plain = noun is "" or "creatures" or "suspected creatures" || noun.StartsWith("creatures with ", StringComparison.Ordinal);
        // Each legend has its own name, or the legend rule leaves one of them (CR 704.5j).
        if (counted && noun == "legendary creatures")
            definition = CardDefinition.Creature($"Fixture Legend {owner.Zones.Battlefield.CardsView.Count}", "", 1, 4)
                .WithSupertype(CardSupertype.Legendary);
        else if (counted && !plain) definition.WithSubtypes(Subtype(noun.EndsWith('s') ? noun[..^1] : noun));
        var creature = (Permanent)game.Place(owner, (Card)DefinitionBuild.Build(definition.Build(), owner));
        creature.ClearSummoningSickness();
        if (counted && noun == "suspected creatures") SuspectAction.Apply(creature, creature.Ref);
        if (counted && noun == "creatures with counters on them")
            using (game.Game.EnterScope())
                creature.Counters.Add(CounterType.PlusOnePlusOne);
        else if (noun.StartsWith("creatures with ", StringComparison.Ordinal)
            && keyword is null && noun != "creatures with counters on them" && power == 0)
            throw new NotSupportedException($"The games have no attacker for '{noun}'.");
        return creature;
    }
}

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Events;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ExileCreatedTokensEffectGame : TriggeredEffectGame
{
    internal const string FixedWords = "create a 1/1 red Pirate creature token with menace and haste. Exile it at the beginning of the next end step";
    internal const string VariableWords = "create an X/X red Dragon Illusion creature token with flying and haste, where X is the amount of mana spent to cast that spell. Exile that token at the beginning of the next end step";
    internal const string HastySacrifice = "create a 1/1 colorless Thopter artifact creature token with flying. It gains haste until end of turn. Sacrifice it at the beginning of your next end step";
    internal const string PaidAttack = "you may pay {2}. If you do, create a 2/2 colorless Robot artifact creature token that's tapped and attacking. Sacrifice that token at end of combat";
    private const string Where = ", where X is the amount of mana spent to cast that spell";
    private const string Paid = "you may pay ";
    private const string Then = ". If you do, ";
    private static readonly ConditionalWeakTable<TestGame, Observation> Observed = [];

    private sealed class Observation(Player you, string words, TriggeredCreatureToken token, int multiplier)
    {
        internal DelayedTriggeredAbility[] Waiting { get; private set; } = [];
        internal Permanent[] Batch { get; private set; } = [];
        internal List<(Permanent Token, ZoneType Destination, StepStateType? Step)> Departures { get; } = [];

        internal void Look(TestGame game)
        {
            Waiting = ExileCreatedTokensEffectGame.Waiting(game, you).ToArray();
            Batch = Waiting.SelectMany(trigger => trigger.About.StillThere).Cast<Permanent>().ToArray();
            CheckBatch(you, words, token, Batch, Waiting.Length * token.Count * multiplier, replacement: multiplier > 1);
            Assert.All(Waiting, ability => CheckTiming(ability, words));
        }
    }

    [GeneratedRegex(@"\. (?<action>Exile|Sacrifice) (?:it|that token|the token|them|those tokens|the tokens) (?<when>at end of combat|at the beginning of (?:the|your) next end step)$")]
    private static partial Regex Rider();

    [GeneratedRegex(@"\Acreate (?<name>.+), a legendary (?<body>[^.]+)\. \k<name> enters tapped and attacking\z")]
    private static partial Regex LegendaryAttack();

    internal override string Id => "exile-created-tokens";

    internal override (string Trigger, string Effect) Example => ("At the beginning of combat on your turn", FixedWords);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        TokenOf(effect) is not null ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var text = words.OwnWords!;
        var size = text.Contains(Where, StringComparison.Ordinal)
            ? ManaCost.Parse(CastSpells.Of(words.Trigger).Match!.Cost).TotalValue : 1;
        var observed = new Observation(you, text, TokenOf(text, size)!, words.Doubler == you ? 2 : 1);
        Observed.AddOrUpdate(game, observed);
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } entrant)
                observed.Departures.Add((entrant, move.ToZone, game.Game.CurrentStep));
        });
        if (Price(text) is not { } cost) return;
        game.AddMana(you, cost + cost + cost + cost);
        for (var i = 0; i < 4; i++) game.Script(you).QueueYesNo(true);
    }

    internal override void Observe(TestGame game) => Observed.GetValue(game,
        _ => throw new InvalidOperationException("The game must arrange the delayed instruction before looking at it.")).Look(game);

    internal static string? Price(string words) => words.StartsWith(Paid, StringComparison.Ordinal)
        && words.IndexOf(Then, StringComparison.Ordinal) is >= 0 and var then ? words[Paid.Length..then] : null;

    internal static TriggeredCreatureToken? TokenOf(string words, int size = 1)
    {
        var rider = Rider().Match(words);
        if (!rider.Success) return null;
        var start = Price(words) is null ? 0 : words.IndexOf(Then, StringComparison.Ordinal) + Then.Length;
        var body = words[start..rider.Index];
        if (body.EndsWith(Where, StringComparison.Ordinal))
            body = body[..^Where.Length].Replace("an X/X", FormattableString.Invariant($"a {size}/{size}"), StringComparison.Ordinal);
        if (body.IndexOf(". ", StringComparison.Ordinal) is >= 0 and var afterBody
            && body.AsSpan(afterBody).Contains("gain", StringComparison.Ordinal))
            body = body[..afterBody];
        if (LegendaryAttack().Match(body) is { Success: true } legendary)
            return TriggeredCreatureToken.Read("create a " + legendary.Groups["body"].Value) is { } token
                ? token with { PrintedName = legendary.Groups["name"].Value, Legendary = true } : null;
        body = body.Replace(" that's tapped and attacking", "", StringComparison.Ordinal)
            .Replace(" that are tapped and attacking", "", StringComparison.Ordinal)
            .Replace("tapped and attacking ", "", StringComparison.Ordinal);
        if (body.LastIndexOf(" named ", StringComparison.Ordinal) is >= 0 and var named)
            return TriggeredCreatureToken.Read(body[..named]) is { } token
                ? token with { PrintedName = body[(named + " named ".Length)..] } : null;
        return TriggeredCreatureToken.Read(body);
    }

    internal static IEnumerable<DelayedTriggeredAbility> Waiting(TestGame game, Player you) =>
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>().Where(delayed => delayed.Controller == you
            && delayed.Program is TriggerProgram.EndOfCombatExileProgram or TriggerProgram.EndOfCombatSacrificeProgram
                or TriggerProgram.NextEndStepExileProgram or TriggerProgram.NextEndStepSacrificeProgram);

    internal static void CheckBatch(Player you, string text, TriggeredCreatureToken token, Permanent[] entrants, int count,
        bool replacement = false)
    {
        token.Compare(you, entrants, token.Legendary ? Math.Min(count, 1) : count);
        Assert.All(entrants, entrant =>
        {
            var entersTapped = text.Contains("tapped and attacking", StringComparison.Ordinal);
            if (entersTapped || !replacement) Assert.Equal(entersTapped, entrant.IsTapped);
            if (text.Contains("gains haste", StringComparison.Ordinal) || text.Contains("gain haste", StringComparison.Ordinal))
            {
                Assert.True(entrant.HasEffectiveKeyword("Haste"));
                Assert.DoesNotContain("Haste", entrant.TokenDefinition?.Keywords ?? []);
            }
        });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var text = words.OwnWords!;
        var observed = Observed.GetValue(game, _ => throw new InvalidOperationException("The game must observe the created batch."));
        Assert.Equal(firings, observed.Waiting.Length);
        Finish(game, you, text).GetAwaiter().GetResult();
        var rider = Rider().Match(text);
        var step = rider.Groups["when"].Value == "at end of combat" ? StepStateType.EndOfCombat : StepStateType.End;
        var destination = rider.Groups["action"].Value == "Sacrifice" ? ZoneType.Graveyard : ZoneType.Exile;
        Assert.All(observed.Batch, entrant => Assert.Contains((entrant, destination, step), observed.Departures));
    }

    internal static void CheckTiming(DelayedTriggeredAbility ability, string words)
    {
        var rider = Rider().Match(words);
        var timing = rider.Groups["when"].Value;
        var sacrifice = rider.Groups["action"].Value == "Sacrifice";
        var yourStep = timing == "at the beginning of your next end step";
        if (timing == "at end of combat")
        {
            if (sacrifice) Assert.IsType<TriggerProgram.EndOfCombatSacrificeProgram>(ability.Program);
            else Assert.IsType<TriggerProgram.EndOfCombatExileProgram>(ability.Program);
        }
        else if (sacrifice)
            Assert.Equal(yourStep, Assert.IsType<TriggerProgram.NextEndStepSacrificeProgram>(ability.Program).YourStep);
        else
            Assert.Equal(yourStep, Assert.IsType<TriggerProgram.NextEndStepExileProgram>(ability.Program).YourStep);
    }

    internal static Task FinishWaiting(TestGame game, Player you) =>
        Waiting(game, you).FirstOrDefault() is { } ability
            ? Finish(game, you, ". " + ability.Effects[0].Description)
            : Task.CompletedTask;

    internal static async Task Finish(TestGame game, Player you, string words)
    {
        var waiting = Waiting(game, you).ToArray();
        if (waiting.Length == 0) return;
        var rider = Rider().Match(words);
        var combat = rider.Groups["when"].Value == "at end of combat";
        var ownTurn = rider.Groups["when"].Value == "at the beginning of your next end step";
        var sacrifice = rider.Groups["action"].Value == "Sacrifice";
        var entrants = waiting.SelectMany(firing => firing.About.StillThere).ToArray();
        if (ownTurn)
        {
            game.SetTurn(game.Players.First(player => player != you), StepStateType.PostCombatMain);
            await game.BeginStepAsync(StepStateType.End);
            Assert.All(entrants, entrant => Assert.True(entrant.IsPresentOnBattlefield));
            game.SetTurn(you, StepStateType.PostCombatMain);
        }
        var moves = game.Record<CardMovedEvent>();
        await game.BeginStepAsync(combat ? StepStateType.EndOfCombat : StepStateType.End);
        Assert.All(entrants, entrant => Assert.Contains(moves, move => move.Card == entrant
            && move.ToZone == (sacrifice ? ZoneType.Graveyard : ZoneType.Exile)));
    }
}

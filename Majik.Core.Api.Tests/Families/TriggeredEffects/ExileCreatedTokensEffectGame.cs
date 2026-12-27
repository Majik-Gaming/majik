using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ExileCreatedTokensEffectGame : TriggeredEffectGame
{
    internal const string FixedWords = "create a 1/1 red Pirate creature token with menace and haste. Exile it at the beginning of the next end step";
    internal const string VariableWords = "create an X/X red Dragon Illusion creature token with flying and haste, where X is the amount of mana spent to cast that spell. Exile that token at the beginning of the next end step";
    private const string Where = ", where X is the amount of mana spent to cast that spell";

    internal override string Id => "exile-created-tokens";

    internal override (string Trigger, string Effect) Example => ("At the beginning of combat on your turn", FixedWords);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        TokenOf(effect) is not null
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;

    internal static TriggeredCreatureToken? TokenOf(string words, int size = 1)
    {
        var split = words.IndexOf(". Exile ", StringComparison.Ordinal);
        if (split < 0 || !words.EndsWith(" at the beginning of the next end step", StringComparison.Ordinal)) return null;
        var body = words[..split];
        if (body.EndsWith(Where, StringComparison.Ordinal))
            body = body[..^Where.Length].Replace("an X/X", FormattableString.Invariant($"a {size}/{size}"), StringComparison.Ordinal);
        return TriggeredCreatureToken.Read(body);
    }

    internal static IEnumerable<DelayedTriggeredAbility> Waiting(TestGame game, Player you) =>
        game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>()
            .Where(delayed => delayed.Controller == you && delayed.Program is TriggerProgram.NextEndStepExileProgram);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var text = words.OwnWords!;
        var size = text.Contains(Where, StringComparison.Ordinal)
            ? ManaCost.Parse(CastSpells.Of(words.Trigger).Match!.Cost).TotalValue : 1;
        var token = TokenOf(text, size)!;
        var waiting = Waiting(game, you).ToArray();
        Assert.Equal(firings, waiting.Length);
        var entrants = waiting.SelectMany(trigger => trigger.About.StillThere).Cast<Permanent>().ToArray();
        token.Compare(you, entrants, firings * token.Count * (words.Doubler == you ? 2 : 1));
        game.BeginStepAsync(StepStateType.End).GetAwaiter().GetResult();
        Assert.All(entrants, entrant => Assert.DoesNotContain(entrant, you.Zones.Battlefield.CardsView));
    }
}

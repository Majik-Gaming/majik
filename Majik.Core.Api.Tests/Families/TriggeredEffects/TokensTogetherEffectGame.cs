using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TokensTogetherEffectGame : TriggeredEffectGame
{
    internal override string Id => "tokens-together";
    internal override (string Trigger, string Effect) Example =>
        ("When ~ dies", "create a 1/1 green Snake creature token and a 2/2 green Wolf creature token");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Grammar.Engine.Start().Read<EffectDef.CreateTokensTogether>(NodeKind.Effect, new Phrase(effect, null) { ReadsTokenBatchAmount = true }) is { } creation
            ? new(trigger, "", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, Together = new(creation) }
            : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.Together!.Moves = game.Record<CardMovedEvent>();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var evidence = words.Together!;
        TokenCreationChecks.Check(you, evidence.Moves, evidence.Creation, firings, words.Doubler == you ? 2 : 1, words.EntryTokenX);
    }
}

internal sealed record TokensTogetherEvidence(EffectDef.CreateTokensTogether Creation)
{
    internal IReadOnlyList<CardMovedEvent> Moves { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal TokensTogetherEvidence? Together { get; init; }
}

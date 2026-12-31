using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LookAssignmentsInstructionGame : TriggerInstructionGame
{
    private readonly ConditionalWeakTable<TestGame, List<CombatDamageDealtEvent>> _hits = new();
    private readonly ConditionalWeakTable<TestGame, List<CreatureAttacksEvent>> _birds = new();

    internal const string Key = "look-assignments";
    internal const string Example =
        "look at the top four cards of your library. Put two of them into your hand and the rest into your graveyard";

    internal override string Id => Key;
    private const string EntryExample =
        "look at the top four cards of your library. You may put a land card from among them onto the battlefield tapped. Put the rest on the bottom of your library in a random order";

    internal override IReadOnlyList<string> Words => [Example, EntryExample];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words != EntryExample || at is SelfEntryEventGame or YourStepEventGame or EachStepEventGame or SelfCastEventGame
            ? base.HeadsFor(at, words) : [];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        words == EntryExample && (at is SelfCastEventGame || head == EachStepEventGame.Combat)
            ? "The battlefield assignment is proved on entry and the supported turn-step events."
            : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        LookAssignmentsObserver.Stock(game, you, words);
        if (words.Contains("that many", StringComparison.Ordinal))
        {
            if (head == YouAttackEventGame.Birds) _birds.AddOrUpdate(game, game.Record<CreatureAttacksEvent>());
            else _hits.AddOrUpdate(game, game.Record<CombatDamageDealtEvent>());
        }
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var amount = _hits.TryGetValue(game, out var hits)
            ? hits.LastOrDefault(hit => hit.TargetIsPlayer && ReferenceEquals(hit.Source, source))?.Amount
            : null;
        if (_birds.TryGetValue(game, out var attacks))
            amount = attacks.Count(attack => attack.Attacker.Controller == you
                && CurrentCharacteristics.HasSubtype(attack.Attacker, CardSubtype.Bird));
        var observer = new LookAssignmentsObserver(game, you, words, count: amount);
        observer.Queue();
        var instruction = words.StartsWith(TriggerProductGame.May, StringComparison.Ordinal)
            ? words[TriggerProductGame.May.Length..] : words;
        if (!instruction.TrimEnd('.').Equals(Example, StringComparison.Ordinal)) return observer.Check;

        for (var i = 0; i < 3; i++) observer.Queue();
        return times =>
        {
            if (times > 1) observer.CheckRepeatedGraveyardLook(times);
            else observer.Check(times);
        };
    }
}

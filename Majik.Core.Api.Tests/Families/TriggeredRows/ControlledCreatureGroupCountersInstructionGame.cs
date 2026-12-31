using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlledCreatureGroupCountersInstructionGame : TriggerInstructionGame
{
    internal const string Placement = "put a +1/+1 counter on each creature you control";
    internal const string ColorlessPlacement = "put a +1/+1 counter on each colorless creature you control";
    private const string OtherCreatures = "put two +1/+1 counters on each other creature you control";
    private const string OptionalSource = "you may put two +1/+1 counters on this creature";
    internal const string Target = "put a +1/+1 counter on target creature";
    private const string OtherTarget = "put a +1/+1 counter on another target creature";
    private const string ControlledTarget = "put two +1/+1 counters on target creature you control";
    private const string Recipient = "Fixture Counter Recipient";

    internal override string Id => "controlled-creature-group-counters";

    internal override IReadOnlyList<string> Words => [Placement, OtherCreatures, OptionalSource, Target, ColorlessPlacement];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words == ColorlessPlacement && at is not SelfCastOrAttackEventGame ? [] : base.HeadsFor(at, words);

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame or SelfCastOrAttackEventGame && words == OtherCreatures
            ? "CR 400.7, 601.2i: the cast supplies no original permanent to exclude."
        : words != OptionalSource ? null : at.CannotChangeSource
            ?? (at is SelfCastEventGame ? "CR 110.1: the source of a cast trigger is still a spell." : null);

    // Whichever permanent the event names, the fixed placement does not read it.
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        at is SelfCastOrAttackEventGame ? at.Excludes(this, head, words) : null;

    private static CardSubtype? ControlledSubtype(string words)
    {
        const string start = "put a +1/+1 counter on target ", end = " you control";
        return words.StartsWith(start, StringComparison.Ordinal) && words.EndsWith(end, StringComparison.Ordinal)
            && Enum.TryParse<CardSubtype>(words[start.Length..^end.Length], out var subtype) ? subtype : null;
    }

    private static CardSubtype? GroupSubtype(string words)
    {
        const string start = "put a +1/+1 counter on each ", end = " you control";
        if (!words.StartsWith(start, StringComparison.Ordinal) || !words.EndsWith(end, StringComparison.Ordinal)) return null;
        var noun = words[start.Length..^end.Length];
        if (noun.StartsWith("other ", StringComparison.Ordinal)) noun = noun["other ".Length..];
        return Enum.TryParse<CardSubtype>(noun, out var subtype) ? subtype : null;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var subtype = ControlledSubtype(words);
        if (!TargetsCreature(words)) return;
        var fixture = CardDefinition.Creature(Recipient, "", 2, 4);
        if (subtype is { } kind) fixture.WithSubtype(kind);
        var definition = fixture.Build();
        var recipient = game.Place(you, DefinitionBuild.Build(definition, you));
        var foe = Opponents(game, you)[0];
        var opponent = game.Place(foe, DefinitionBuild.Build(definition, foe));
        var other = TriggerEventGame.Creature(game, you);
        game.Script(you).OtherTargets = request =>
        {
            if (request.Effect is not EffectDef.PutCounters)
                return request.LegalCandidates.Take(request.MinTargets).ToArray();
            Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
            Assert.Contains(recipient, request.LegalCandidates);
            Assert.Equal(subtype is null && words != ControlledTarget, request.LegalCandidates.Contains(opponent));
            Assert.Equal(subtype is null, request.LegalCandidates.Contains(other));
            if (words == OtherTarget) Assert.DoesNotContain(source, request.LegalCandidates);
            return [recipient];
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var multiplier = TokenAndCounterMultiplier(you);
        if (words == ColorlessPlacement)
        {
            var uncolored = TriggerEventGame.Creature(game, you);
            var colored = (Permanent)game.Place(you, "Grizzly Bears");
            var opposing = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
            return firings =>
            {
                Assert.Equal(firings * multiplier, Count(uncolored));
                Assert.Equal(0, Count(colored));
                Assert.Equal(0, Count(opposing));
            };
        }
        if (words == OptionalSource)
            return firings => Assert.Equal(2 * firings * multiplier, Count(source));

        if (GroupSubtype(words) is { } kind)
        {
            var receiver = TurnChangeWords.Put(game, you, kind);
            var other = TriggerEventGame.Creature(game, you);
            var foes = Opponents(game, you).Select(seat => TurnChangeWords.Put(game, seat, kind)).ToArray();
            var before = Count(source);
            var sourceMatches = source.IsPresentOnBattlefield && source.Controller == you && source.HasSubtype(kind)
                && !words.Contains("each other ", StringComparison.Ordinal);
            return firings =>
            {
                Assert.Equal(firings * multiplier, Count(receiver));
                Assert.Equal(0, Count(other));
                Assert.All(foes, creature => Assert.Equal(0, Count(creature)));
                Assert.Equal(before + (sourceMatches ? firings * multiplier : 0), Count(source));
            };
        }

        var targets = TargetsCreature(words);
        var yours = targets
            ? you.Zones.Battlefield.CardsView.OfType<Permanent>().Single(permanent => permanent.Name == Recipient)
            : TriggerEventGame.Creature(game, you);
        var opponents = Opponents(game, you).Select(player => TriggerEventGame.Creature(game, player)).ToArray();
        return firings =>
        {
            Assert.Equal(Number(words) * firings * multiplier, Count(yours));
            Assert.All(opponents, creature => Assert.Equal(0, Count(creature)));
            if (words.Contains("each other creature", StringComparison.Ordinal) || targets) Assert.Equal(0, Count(source));
        };
    }

    private static bool TargetsCreature(string words) =>
        words is Target or OtherTarget or ControlledTarget || ControlledSubtype(words) is not null;

    private static int Count(Permanent creature) => creature.Counters.Count(CounterType.PlusOnePlusOne);
}

using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LesserSharedTypeCastInstructionGame : TriggerInstructionGame
{
    internal override string Id => "lesser-shared-type-cast";

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is not YourCastEventGame || YourCastEventGame.CountsSpellTargets(head)
            ? "CR 202.3e, 601.2i: this cast needs the triggering spell's types and mana value; the target-count head supplies a count instead."
            : null;
    internal override IReadOnlyList<string> Words => [LesserSharedTypeCastInAGameTests.Instruction];
    internal override bool DecliningRunsFallback => true;

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var entries = game.Record<CardMovedEvent>();
        return times =>
        {
            var tokens = entries.Where(entry => entry.ToZone == ZoneType.Battlefield).Select(entry => entry.Card)
                .Where(card => card.Name == LesserSharedTypeCastInAGameTests.Token).ToArray();
            Assert.Equal(times, tokens.Length);
            Assert.All(tokens, token => Assert.Same(you, token.Owner));
        };
    }
}

using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CopyCastEffectGame : TriggeredEffectGame
{
    internal override string Id => "copy-cast";
    internal override (string Trigger, string Effect) Example =>
        (LesserSharedTypeCastInAGameTests.Head, CopyCastRow.Words);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == CopyCastRow.Words ? new(trigger, "~", 0, 0, [], null, 0, [])
            { Own = this, CopiedCasts = new() } : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var copies = game.Record<SpellCopiedEvent>();
        words.CopiedCasts!.Check = (you, firings) =>
        {
            Assert.Equal(firings, copies.Count);
            Assert.All(copies, copy => Assert.Same(you, copy.Spell.Controller));
        };
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        words.CopiedCasts!.Check(you, firings);
    }
}

internal sealed class CopiedCastEvidence
{
    internal Action<Player, int> Check { get; set; } = null!;
}

internal sealed partial record TriggeredWords
{
    internal CopiedCastEvidence? CopiedCasts { get; init; }
}

using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class MonstrosityKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^monstrosity (?<count>[0-9]+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "monstrosity";
    internal override Regex Printed => Shape();

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var marked = game.Record<BecameMonstrousEvent>();
        var already = source?.IsMonstrous == true;
        var reference = source?.Ref;
        var counters = source?.Counters.Count(CounterType.PlusOnePlusOne);
        return times =>
        {
            var expected = !already && times > 0 && source is { IsPresentOnBattlefield: true } && source.Ref == reference;
            Assert.Equal(expected ? 1 : 0, marked.Count);
            if (!expected) return;
            Assert.Equal(reference, marked[0].Object);
            Assert.True(source!.IsMonstrous);
            Assert.Equal(counters + words.Count, source.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }
}

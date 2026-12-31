using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SuspectKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^(?:you may )?suspect (?:(?:up to one (?:other )?)?(?<subject>target creature(?: you control| an opponent controls)?)|it|this creature|enchanted creature)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "suspect";
    internal override Regex Printed => Shape();

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var designated = subject ?? throw new InvalidOperationException("Suspect must name a permanent.");
        var identity = designated.Ref;
        return times =>
        {
            var active = times > 0 && designated.Ref == identity && designated.IsPresentOnBattlefield;
            Assert.Equal(active, designated.IsSuspected);
            Assert.Equal(active, CombatAbilities.HasMenace(designated));
            Assert.Equal(active, CombatAbilities.HasCantBlock(designated));
        };
    }
}

internal sealed partial class GoadKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^(?:(?:you may )?goad (?<subject>target creature(?: an opponent controls| defending player controls)?)|(?<unblockable>until your next turn, )(?<subject>target creature an opponent controls) can\x27t be blocked\. Goad that creature)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "goad";
    internal override Regex Printed => Shape();

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var target = Assert.IsAssignableFrom<Permanent>(subject);
        return times =>
        {
            Assert.Equal(times > 0 && target.IsPresentOnBattlefield, game.Game.IsGoadedBy(you, target));
            if (words.AlsoUnblockable)
                Assert.Equal(times > 0, game.Services.Effects.HasRestriction(target, Effects.CombatRestriction.CannotBeBlocked));
        };
    }
}

internal sealed partial class SuspectOrCounterKeywordGame : FixedKeywordGame
{
    [GeneratedRegex(@"^if this creature is suspected, put a \+1/\+1 counter on it\. Otherwise, suspect it$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Shape();

    internal override string Id => "suspect-or-counter";
    internal override Regex Printed => Shape();

    internal override Action<int> Watch(TestGame game, Player you, FixedKeywordWords words, Permanent? source, Permanent? subject)
    {
        var creature = Assert.IsAssignableFrom<Permanent>(source);
        var before = creature.Counters.Count(CounterType.PlusOnePlusOne);
        var wasSuspected = creature.IsSuspected;
        return times =>
        {
            var acts = creature.IsPresentOnBattlefield;
            Assert.Equal(acts && (wasSuspected || times > 0), creature.IsSuspected);
            if (acts)
            {
                var multiplier = 1 << you.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season");
                Assert.Equal(before + multiplier * Math.Max(0, times - (wasSuspected ? 0 : 1)), creature.Counters.Count(CounterType.PlusOnePlusOne));
            }
        };
    }
}

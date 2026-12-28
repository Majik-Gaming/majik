using System.Text.RegularExpressions;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ConditionalStepEffectGame : TriggeredEffectGame
{
    private const string Draw = "that player draws a card. If the player is your opponent and has four or more cards in hand, ~ deals 2 damage to that player";

    [GeneratedRegex(@"^that player draws (?<count>a|two) cards?\. If the player is your opponent and has four or more cards in hand, ~ deals (?<damage>\d+) damage to that player$")]
    private static partial Regex DrawDamage();

    [GeneratedRegex(@"^draw (?<count>a|two) cards?\. If you control (?<another>another|a) Hero, you gain (?<life>\d+) life$")]
    private static partial Regex Hero();

    [GeneratedRegex(@"^you gain (?<life>\d+) life\. Then if you control a permanent with an oil counter on it, draw (?<count>a|two) cards?$")]
    private static partial Regex Oil();

    [GeneratedRegex(@"^put a quest counter on ~\. Then if it has four or more quest counters on it, draw (?<count>a|two) cards?$")]
    private static partial Regex Quest();

    internal override string Id => "conditional-step";
    internal override (string Trigger, string Effect) Example => (EachPlayerStepEventGame.End, Draw);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var match = DrawDamage().Match(effect);
        if (!match.Success) match = Hero().Match(effect);
        if (!match.Success) match = Oil().Match(effect);
        var quest = !match.Success && (match = Quest().Match(effect)).Success;
        if (!match.Success) return null;
        var draws = match.Groups["count"].Value == "two" ? 2 : 1;
        return new(trigger, "~", 0, 0, [], quest ? CounterType.Quest : null, quest ? 1 : 0, [])
        {
            Own = this, OwnWords = effect, Draws = draws,
            Gains = ReadNumber(match.Groups["life"]), Damage = ReadNumber(match.Groups["damage"]),
        };
    }

    private static int ReadNumber(Group group) => group.Success
        ? int.Parse(group.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;

    // A board with another Hero witnesses the life gain. Also check whether the source itself is excluded,
    // since that difference is invisible while the other Hero is present (CR 608.2c).
    internal static void CheckCondition(TriggeredWords words, TriggeredAbilityDef frame)
    {
        if (words.OwnWords is not { } printed || Hero().Match(printed) is not { Success: true } hero) return;
        var expected = ObjectFilter.Is(CardSubtype.Hero);
        if (hero.Groups["another"].Value == "another") expected &= ObjectFilter.Other;
        var joined = Assert.IsType<EffectDef.Instructions>(frame.Effect);
        var step = Assert.IsType<EffectDef.Conditional>(joined.Steps[1]);
        Assert.Equal(new ConditionDef.YouControl(expected), step.Condition);
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        if (words.Damage > 0)
        {
            var active = game.Players.Last(seat => seat != you);
            for (var i = active.Zones.Hand.Count; i < 3; i++) game.Place(active, "Island", ZoneType.Hand);
        }
        else if (words.Counter == CounterType.Quest)
            source()!.Counters.Add(CounterType.Quest, 3);
        else if (words.OwnWords!.Contains("oil counter", StringComparison.Ordinal))
        {
            var oil = (Permanent)game.Place(you, "Island");
            oil.Counters.Add(CounterType.Oil);
        }
        else game.Place(you, "Hero in Training");
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var recipient = words.Damage > 0 ? game.Players.Last(seat => seat != you) : you;
        var draws = words.Draws;
        if (words.Counter == CounterType.Quest)
        {
            if (named.Count == 0) draws = 0;
            else Assert.Equal(3 + firings * (words.Doubler == you ? 2 : 1), Assert.Single(named).Counters.Count(CounterType.Quest));
        }
        var index = 0;
        foreach (var seat in game.Players)
        {
            var prior = was[index];
            var current = now[index++];
            Assert.Equal(prior.Hand.Count + (seat == recipient ? firings * draws : 0), current.Hand.Count);
            var life = seat == you ? words.Gains : seat == recipient ? -words.Damage : 0;
            Assert.Equal(prior.Life + firings * life, current.Life);
        }
    }
}

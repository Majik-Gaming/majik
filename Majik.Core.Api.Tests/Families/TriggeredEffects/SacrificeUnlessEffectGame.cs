using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class SacrificeUnlessEffectGame : TriggeredEffectGame
{
    private const string Unless = " unless you pay ";
    internal override string Id => "sacrifice-unless";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "sacrifice it unless you pay {1}");

    [GeneratedRegex(@"^(\w+) creatures get \+(\d+)/\+(\d+)\.$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SharedBonus();

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var cut = effect.IndexOf(Unless, StringComparison.Ordinal);
        return cut >= 0 && effect[..cut] is "sacrifice ~" or "sacrifice it"
            && ManaCostFamily.IsFixedCost(effect[(cut + Unless.Length)..].TrimEnd('.'))
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect, SacrificePaymentQuestions = [] }
            : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var price = Price(words);
        foreach (var (name, count) in new[]
        {
            ("Plains", price.White), ("Island", price.Blue), ("Swamp", price.Black),
            ("Mountain", price.Red), ("Forest", price.Green), ("Wastes", price.Generic + 1),
        })
            for (var i = 0; i < count; i++) game.Place(you, name);
        game.Script(you).OtherDeclarativeYesNoAnswer = question =>
        {
            words.SacrificePaymentQuestions!.Add(question);
            return false;
        };
    }

    private static ManaCost Price(TriggeredWords words)
    {
        var effect = words.OwnWords!;
        return ManaCost.Parse(effect[(effect.IndexOf(Unless, StringComparison.Ordinal) + Unless.Length)..].TrimEnd('.'));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var questions = words.SacrificePaymentQuestions!;
        Assert.Equal(firings, questions.Count);
        var price = Price(words).ToBraceString();
        Assert.All(questions, question => Assert.Contains($"pay {price} or sacrifice ", question));
        questions.Clear();
        foreach (var source in named)
            Assert.Equal(firings == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, source.Zone);
    }

    // CR 611.3b: if the sacrificed source had a printed static bonus, it ends as the source leaves.
    internal override (int Power, int Toughness) UnnamedStatChange(Permanent permanent,
        IReadOnlyCollection<Permanent> named, int firings)
    {
        if (firings == 0 || !permanent.HasType(CardType.Creature)) return default;
        var power = 0;
        var toughness = 0;
        foreach (var source in named)
        {
            var printed = EmbeddedCardRepository.Shared.GetByName(source.Name)?.OracleText ?? "";
            foreach (Match bonus in SharedBonus().Matches(printed))
            {
                if (!Enum.TryParse<ManaColor>(bonus.Groups[1].Value, ignoreCase: true, out var color)
                    || !permanent.GetEffectiveColors().Contains(color)) continue;
                power -= int.Parse(bonus.Groups[2].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
                toughness -= int.Parse(bonus.Groups[3].ValueSpan, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        return (power, toughness);
    }
}

internal sealed partial record TriggeredWords
{
    internal List<string>? SacrificePaymentQuestions { get; init; }
}

using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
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

    // The printed words read here by themselves, so that a line the product misreads doesn't agree with itself.
    [GeneratedRegex(@"^(\w+) creatures get \+(\d+)/\+(\d+)\.$", RegexOptions.CultureInvariant)]
    private static partial Regex SharedBonus();

    [GeneratedRegex(@"^Each untapped creature you control gets \+(\d+)/\+(\d+) as long as it's not attacking\.$", RegexOptions.CultureInvariant)]
    private static partial Regex UntappedBonus();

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

    // CR 611.3b: the sacrifice removes the source's printed static size bonuses.
    internal override (int Power, int Toughness) UnnamedStatChange(Permanent permanent, Player you,
        IReadOnlyCollection<Permanent> named, int firings)
    {
        if (firings == 0 || !permanent.IsEffectivelyCreature()) return default;
        var power = 0;
        var toughness = 0;
        foreach (var source in named)
        {
            if (EmbeddedCardRepository.Shared.GetByName(source.Name) is not { } row) continue;
            foreach (var line in PrintedLines.Of(row))
            {
                if (SharedBonus().Match(line.Text) is { Success: true } shared
                    && Enum.TryParse<ManaColor>(shared.Groups[1].Value, ignoreCase: true, out var color))
                {
                    if (permanent.GetEffectiveColors().Contains(color)) Lose(shared.Groups[2], shared.Groups[3]);
                }
                else if (UntappedBonus().Match(line.Text) is { Success: true } untapped)
                {
                    if (permanent.Controller == you && !permanent.IsTapped && !CombatStatus.IsAttacking(permanent))
                        Lose(untapped.Groups[1], untapped.Groups[2]);
                }
                else
                {
                    Assert.False(StaticClause.ReadGroupBonus(line.Text) is { Size: not null },
                        $"{source.Name}: this game has no expectation of its own for \"{line.Text}\"");
                }
            }
        }
        return (power, toughness);

        void Lose(Group byPower, Group byToughness)
        {
            power -= int.Parse(byPower.ValueSpan, CultureInfo.InvariantCulture);
            toughness -= int.Parse(byToughness.ValueSpan, CultureInfo.InvariantCulture);
        }
    }
}

internal sealed partial record TriggeredWords
{
    internal List<string>? SacrificePaymentQuestions { get; init; }
}

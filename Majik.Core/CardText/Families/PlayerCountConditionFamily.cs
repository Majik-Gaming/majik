using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Definitions;
using static Majik.Core.Definitions.ConditionDef;

namespace Majik.Core.CardText.Families;

/// <summary>Hand and life bounds use the same comparison at the moment the condition is asked (CR 119.1, 402.3, 608.2h).</summary>
public sealed partial class PlayerCountConditionFamily : INodeFamily<PlayerCount>
{
    private const string InHand = " in hand";
    private const string InYourHand = " in your hand";
    private const string Life = " life";
    private const string Poison = " poison counters";
    private const string Cards = " cards";
    private const string SingleCard = " card";

    [GeneratedRegex(@"^(?<who>You have |An opponent has |That player has |The player has |The player is your opponent and has |Each player has |A player has (?=no cards in hand$))(?<amount>.+)$")]
    private static partial Regex Words();

    public string Id => "condition.player-count";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(PlayerCount);
    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 119.1", "CR 402.3", "CR 603.4", "CR 608.2h"],
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462426",
        Form = ProofForm.PerCardGames,
    };

    public PlayerCount? Read(Phrase phrase, IGrammar grammar)
    {
        if (phrase.Text == "An opponent is poisoned") return new(CountSubject.AnOpponent, CountMeasure.Poison, CountComparison.AtLeast, 1);
        if (Words().Match(phrase.Text) is not { Success: true } match) return null;
        var who = match.Groups["who"].Value switch
        {
            "You have " => CountSubject.You,
            "An opponent has " => CountSubject.AnOpponent,
            "That player has " => CountSubject.ThatPlayer,
            "The player has " => CountSubject.ThePlayer,
            "Each player has " => CountSubject.EachPlayer,
            "A player has " => CountSubject.APlayer,
            _ => CountSubject.TheOpposingPlayer,
        };
        var text = match.Groups["amount"].Value;
        var yourHand = text.EndsWith(InYourHand, StringComparison.Ordinal);
        if (yourHand && who != CountSubject.You) return null;
        if (yourHand || text.EndsWith(InHand, StringComparison.Ordinal))
        {
            var amount = text[..^(yourHand ? InYourHand.Length : InHand.Length)];
            if (amount == "a card") return new(who, CountMeasure.Hand, CountComparison.ACard, 1, yourHand);
            if (amount == "no cards") return new(who, CountMeasure.Hand, CountComparison.None, 0, yourHand);
            var singular = amount.EndsWith(SingleCard, StringComparison.Ordinal);
            if (!singular && !amount.EndsWith(Cards, StringComparison.Ordinal)) return null;
            if (ReadComparison(amount[..^(singular ? SingleCard.Length : Cards.Length)], " or fewer")
                    is not var (word, comparison)
                || singular != (word == "one" && comparison == CountComparison.Exactly)) return null;
            var count = word == "one" ? 1 : CardCount.Read(word + Cards, extended: true);
            return count is { } cards ? new(who, CountMeasure.Hand, comparison, cards, yourHand) : null;
        }

        if (who == CountSubject.AnOpponent && text.EndsWith(Poison, StringComparison.Ordinal))
        {
            var amount = text[..^Poison.Length];
            var count = amount.EndsWith(" or more", StringComparison.Ordinal)
                ? CardCount.Read(amount[..^8] + Cards, extended: true) : null;
            return count is { } poison ? new(who, CountMeasure.Poison, CountComparison.AtLeast, poison) : null;
        }
        if (!text.EndsWith(Life, StringComparison.Ordinal)) return null;
        var life = text[..^Life.Length];
        if (life == "no") return new(who, CountMeasure.Life, CountComparison.None, 0);
        return ReadComparison(life, " or less") is var (number, bound)
            && int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? new(who, CountMeasure.Life, bound, value) : null;
    }

    private static (string Number, CountComparison Bound)? ReadComparison(string amount, string less) =>
        amount.StartsWith("exactly ", StringComparison.Ordinal) ? (amount[8..], CountComparison.Exactly)
        : amount.EndsWith(" or more", StringComparison.Ordinal) ? (amount[..^8], CountComparison.AtLeast)
        : amount.EndsWith(less, StringComparison.Ordinal) ? (amount[..^less.Length], CountComparison.AtMost)
        : null;

    public string Render(PlayerCount node, IRenderer renderer)
    {
        if (node.Measure == CountMeasure.Poison)
            return node.Count == 1 ? "An opponent is poisoned"
                : $"An opponent has {CardCount.Words(node.Count, extended: true)![..^Cards.Length]} or more{Poison}";
        var who = node.Who switch
        {
            CountSubject.You => "You have ",
            CountSubject.AnOpponent => "An opponent has ",
            CountSubject.ThatPlayer => "That player has ",
            CountSubject.ThePlayer => "The player has ",
            CountSubject.TheOpposingPlayer => "The player is your opponent and has ",
            CountSubject.EachPlayer => "Each player has ",
            CountSubject.APlayer => "A player has ",
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };
        var hand = node.Measure == CountMeasure.Hand;
        var noun = hand ? (node.Count == 1 && node.Comparison == CountComparison.Exactly ? SingleCard : Cards)
            + (node.InYourHand ? InYourHand : InHand) : Life;
        if (node.Comparison == CountComparison.ACard)
            return who + "a card" + (node.InYourHand ? InYourHand : InHand);
        if (node.Comparison == CountComparison.None) return who + "no" + noun;
        var count = hand
            ? node.Count == 1 ? "one" : CardCount.Words(node.Count, extended: true)![..^Cards.Length]
            : node.Count.ToString(CultureInfo.InvariantCulture);
        return node.Comparison switch
        {
            CountComparison.Exactly => who + "exactly " + count + noun,
            CountComparison.AtLeast => who + count + " or more" + noun,
            CountComparison.AtMost => who + count + (hand ? " or fewer" : " or less") + noun,
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };
    }
}

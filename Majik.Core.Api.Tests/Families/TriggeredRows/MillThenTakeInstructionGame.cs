using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The controller mills, then takes one eligible card of those milled into their hand (CR 701.17c).</summary>
internal sealed class MillThenTakeInstructionGame : TriggerInstructionGame
{
    internal override string Id => "mill-then-take";

    internal override IReadOnlyList<string> Words =>
    [
        "mill three cards. You may put a land card from among them into your hand",
        "mill four cards. You may put an artifact, creature, or land card from among the milled cards into your hand",
        "mill two cards, then you may put a creature or land card from among the cards milled this way into your hand",
    ];

    private static readonly string[] OtherPrintedPicks =
    [
        "a land card from among them", "a land card from among the cards milled this way",
        "a Plains card or a creature card with mana value 3 or less from among the cards milled this way",
        "a noncreature, nonland card from among the cards milled this way",
        "a creature card from among the cards milled this way", "an artifact card from among the cards milled this way",
    ];

    internal bool Plays(string words) => Words.Contains(words)
        || words == "mill three cards. Put a land card from among the milled cards into your hand. If you can't, create a Treasure token"
        || words == "mill three cards. You may put an artifact creature card or Vehicle card from among the cards milled this way into your hand"
        || OtherPrintedPicks.Any(noun => words == $"mill three cards. You may put {noun} into your hand. If you don't, put a +1/+1 counter on ~");

    internal static async Task<bool?> AskedAfterAttack(CardEntity card, string line)
    {
        const string head = "Whenever this attacks";
        const string start = head + ", ";
        if (!StaticClause.TryStripLabel(line, out var body, out _) || !body.StartsWith(start, StringComparison.Ordinal))
            return null;
        var words = body[start.Length..].TrimEnd('.');
        if (!new MillThenTakeInstructionGame().Plays(words)) return null;

        using var game = new TestGame();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, card.Name);
        MillHandWitness.Stock(game, you, words);
        var asked = false;
        game.Script(you).QueueFromRevealed((_, eligible) =>
        {
            asked = eligible.Count > 0;
            return eligible[0];
        });
        await new SelfAttackEventGame().Cause(game, you, source, head, () => MillHandWitness.Watch(game, you, words));
        return asked;
    }

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        MillHandWitness.Stock(game, you, words);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        MillHandWitness.Watch(game, you, words);
}

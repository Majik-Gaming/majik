using Majik.Core.CardText.Families.SpellInstructionRows;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;
using PrintedCohort = Majik.Core.Api.Tests.Families.FixedCreatureTokenSpellInAGameTests.PrintedCohort;

namespace Majik.Core.Api.Tests.Families;

internal sealed class OpponentCreatureTokensSpellGame : BoardSpellGame
{
    internal override string Row => OpponentCreatureTokensSpellRow.Partition;
    internal override string Words => "for each opponent, you create a 2/1 black Villain creature token with menace";

    internal override IEnumerable<string> OtherWords =>
    [
        Words.Replace("each opponent,", "each opponent who attacked you,", StringComparison.Ordinal),
        Words + " tapped and attacking that opponent",
        Words.Replace("you create", "that player creates", StringComparison.Ordinal),
    ];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var body = words[(words.IndexOf("create ", StringComparison.Ordinal) + "create ".Length)..];
        var suffix = body.IndexOf(" for each opponent", StringComparison.Ordinal);
        if (suffix >= 0) body = body[..suffix];
        var cohort = PrintedCohort.Read("Create " + body + ".");
        var before = game.Players.SelectMany(OpponentTokenBatchInAGameTests.Tokens).ToHashSet();
        var opponents = game.Players.Count - 1;
        return new(() =>
        {
            var entrants = game.Players.SelectMany(OpponentTokenBatchInAGameTests.Tokens)
                .Where(card => !before.Contains(card)).ToArray();
            foreach (var caster in casters.Distinct())
            {
                var owned = entrants.Where(card => ReferenceEquals(card.Owner, caster)).ToArray();
                cohort.Compare(caster, owned, casters.Count(player => ReferenceEquals(player, caster)) * cohort.Count * opponents);
                Assert.All(owned, card =>
                    Assert.All(cohort.Keywords, keyword => Assert.True(card.HasEffectiveKeyword(keyword), keyword)));
            }
            return entrants.Length.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }, (casters.Count * cohort.Count * opponents).ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

using Majik.Bot.Search;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Heuristic;

/// <summary>Both bots judge the form a kicker announces (CR 601.2b, 702.33e), not the printed card.</summary>
public sealed class KickedFormBotTests
{
    // Each announced form is judged by its own sweep: unkicked it takes only the bot's own side.
    [Theory]
    [InlineData("Desolation Angel", "Forest", "BBBBBWW")]
    [InlineData("Desolation Giant", "Grizzly Bears", "RRRRWW")]
    public void ABot_DoesNotSweepOnlyItsOwnSide(string name, string swept, string mana)
    {
        foreach (var ownSide in new[] { true, false })
        {
            using var game = new TestGame();
            var you = game.Alice;
            if (ownSide) game.Place(you, swept);
            // A land of its own counts several times one of theirs.
            for (var count = 0; count < 9; count++) game.Place(game.Bob, swept);
            var card = game.Place(you, name, ZoneType.Hand);
            game.SetTurn(you);
            game.AddMana(you, mana);
            var context = game.Context(you);

            Assert.Equal(!ownSide, EntryReturnPolicy.WorthCasting(card, you, context));
            var proposed = LegalActionEnumerator.ForPriority(context, you).OfType<PriorityAction.CastSpell>()
                .Where(cast => ReferenceEquals(cast.Card, card)).ToArray();
            Assert.Contains(proposed, IsKicked);
            Assert.Equal(!ownSide, proposed.Any(cast => !IsKicked(cast)));
        }

        static bool IsKicked(PriorityAction.CastSpell cast) => cast.AdditionalCosts?.Any(cost => cost is KickerAdditionalCost) == true;
    }

    // CR 400.2: a bot pays to put a land in when it holds one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABot_KicksJointExplorationForALandInHand(bool holdsLand)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, "Joint Exploration", ZoneType.Hand);
        if (holdsLand) game.Place(you, "Forest", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "UUG");

        Assert.Equal(holdsLand, CastJudge.WorthKicking(game.Context(you), card, [PrintedCastCosts.Kicker(card)!]));
        Assert.Equal(holdsLand, KickedSpellWorth.Payable(card, null, game.Context(you)) is not null);
    }
}

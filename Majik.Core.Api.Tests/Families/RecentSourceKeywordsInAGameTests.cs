using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.TestSupport;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(RecentSourceKeywordFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class RecentSourceKeywordsInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        await Play(name, 2);
        await Play(name, 4);
    });

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task AnAuraLosesItsTemporaryHexproofOnTheNextTurn(int seats) => Play("Shardmage's Rescue", seats);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task NewlyCreatedSoldiersHaveHasteWhileTheSourceIsRecent(int seats) => Play("Keldon Strike Team", seats);

    private static async Task Play(string name, int seats)
    {
        var extra = seats == 4 ? new TestSeat() : null;
        var generated = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        using var game = new TestGame(carol: extra, dave: extra, playersGame: true);
        var you = game.Alice;
        var foe = game.Players[^1];
        var host = (Permanent)game.Place(you, "Grizzly Bears");
        var opposing = (Permanent)game.Place(foe, "Grizzly Bears");
        var source = (Permanent)game.Place(you, name, ZoneType.Hand);
        var attached = source.HasSubtype(CardSubtype.Aura);
        var keyword = attached ? "hexproof" : "haste";
        game.Place(you, "Forest", ZoneType.Library);
        if (attached)
        {
            game.AddMana(you, "W");
            Assert.True(await game.CastAsync(you, source, host), string.Join(". ", game.Script(you).ActionsReversed));
        }
        else
        {
            var kicker = Assert.IsType<KickerAdditionalCost>(PrintedCastCosts.Kicker(source));
            game.AddMana(you, "3RW");
            Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(source, [], AdditionalCosts: [kicker])));
        }
        await game.ResolveAsync();

        Assert.True(host.HasEffectiveKeyword(keyword));
        Assert.False(opposing.HasEffectiveKeyword(keyword));
        if (attached)
        {
            Assert.Same(host, source.AttachedTo);
            Assert.Equal(3, host.GetEffectivePower());
        }
        else
        {
            var soldiers = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(2, soldiers.Length);
            Assert.All(soldiers, soldier => Assert.True(soldier.HasEffectiveKeyword("haste")));
        }

        await game.RunTurnAsync(you);
        Assert.False(host.HasEffectiveKeyword(keyword));
    }
}

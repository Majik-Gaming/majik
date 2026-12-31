using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(PricedGraveyardCastFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed class PricedGraveyardCastInAGameTests
{
    private const string Name = "Demilich";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    public static IPlaysLine LineGame => CardLineGame.OfCard(async name =>
    {
        if (name != Name)
        {
            await GraveyardPriceLineGames.Play(name);
            return;
        }
        await new PricedGraveyardCastInAGameTests().DemilichPaysFourInstantsOrSorceries(false, false);
        await new PricedGraveyardCastInAGameTests().DemilichPaysFourInstantsOrSorceries(true, false);
    });

    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name)?.Faces[0].Abilities
        .Any(frame => frame is CastWayDef { From: ZoneType.Graveyard }) == true;

    public static TheoryData<string> Cards() => FamilyRegistry.LineFamily(PricedGraveyardCastFamily.FamilyName).Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public Task EveryClaimedCardPaysForItsPrintedWay(string name) =>
        name == Name ? DemilichPaysFourInstantsOrSorceries(false, false) : GraveyardPriceLineGames.Play(name);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DemilichPaysFourInstantsOrSorceries(bool fourSeats, bool countered)
    {
        using var game = WithDefinition(fourSeats);
        var you = game.Alice;
        game.SetTurn(you);
        game.AddMana(you, "UUUU");
        var card = game.Place(you, Name, ZoneType.Graveyard);
        var land = game.Place(you, "Island", ZoneType.Graveyard);
        var paid = new List<Card>();
        foreach (var spell in new[] { "Opt", "Ponder", "Preordain" })
            paid.Add(game.Place(you, spell, ZoneType.Graveyard));
        Assert.Empty(Offers());

        paid.Add(game.Place(you, "Lightning Bolt", ZoneType.Graveyard));
        var offer = Assert.Single(Offers());
        Assert.Equal(ManaCost.Parse("{U}{U}{U}{U}"), offer.ManaCost);
        Assert.True(await game.ActAsync(you, new PriorityAction.CastSpell(card, [], AlternativeCost: offer.Alternative)
        {
            ZonePermissionId = offer.ZonePermissionId,
        }));
        Assert.All(paid, payment => Assert.Equal(ZoneType.Exile, payment.Zone));
        Assert.Equal(ZoneType.Graveyard, land.Zone);
        if (countered)
        {
            var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
            game.AddMana(game.Bob, "UU");
            Assert.True(await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!));
        }
        await game.ResolveAsync();
        Assert.Equal(countered ? ZoneType.Graveyard : ZoneType.Battlefield, card.Zone);
        Assert.All(paid, payment => Assert.Equal(ZoneType.Exile, payment.Zone));

        CastOption[] Offers()
        {
            var context = game.Context();
            var dryRun = new OfferDryRun(context, game.Services.Effects);
            return [.. CastOptions.Candidates(you, context)
                .Where(way => ReferenceEquals(way.Card, card) && way.ZonePermissionId == PlayPermissions.GraveyardPrintedWayId)
                .Select(dryRun.Offer).OfType<CastOption>()];
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheAttackCopyCanBeCastForItsCostOrDeclined(bool fourSeats, bool accepts)
    {
        using var game = WithDefinition(fourSeats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var creature = (Permanent)game.Place(you, Name);
        var bolt = game.Place(you, "Lightning Bolt", ZoneType.Graveyard);
        var wrongType = game.Place(you, "Island", ZoneType.Graveyard);
        var wrongOwner = game.Place(opponent, "Lightning Bolt", ZoneType.Graveyard);
        game.Script(you).OtherTargets = request =>
        {
            if (!request.LegalCandidates.Contains(bolt)) return [opponent];
            Assert.DoesNotContain(wrongType, request.LegalCandidates);
            Assert.DoesNotContain(wrongOwner, request.LegalCandidates);
            return [bolt];
        };
        game.Script(you).QueueYesNo(accepts);
        game.Script(you).QueueAttackers(new CombatPlan([new(creature, opponent)]));
        game.Place(you, "Mountain");
        var life = opponent.LifeTotal;
        await game.RunTurnAsync(you);
        Assert.Equal(ZoneType.Exile, bolt.Zone);
        Assert.Equal(life - 4 - (accepts ? 3 : 0), opponent.LifeTotal);
        Assert.Single(you.Zones.Exile.GetCards());
    }

    private static TestGame WithDefinition(bool fourSeats)
    {
        var generated = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(Name)!);
        Assert.True(generated.Card is not null, string.Join("; ", generated.Refusals));
        var seat = new TestSeat(Deck: ["Mountain", "Island"]);
        var extra = fourSeats ? seat : null;
        return new TestGame(seat, seat, extra, dave: extra,
            definitions: new Dictionary<string, CardDefinition> { [Name] = generated.Card!.Definition });
    }
}

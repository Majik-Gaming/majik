using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[PlaysFamily(OptionalCastPriceFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed partial class OptionalCastPriceInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();
    private static readonly WholeLineFamily Family = new OptionalCastPriceFamily();

    public static bool Selects(CardEntity row) => NamedCardFactory.DeclaredDefinitionOf(row.Name) is { } definition
        && definition.Faces.Any(face => OptionalCastPriceDef.Of(face) is not null);

    internal static bool PlaysPrice(CardEntity card, PrintedLine line) => Selects(card) && Family.Read(card, line) is not null;

    public static TheoryData<string> Cards() => Family.Cards();
    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new OptionalCastPriceInAGameTests().PlaysTheOptionalPrice(name));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task PlaysTheOptionalPrice(string name)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        if (face.Spell?.Effect is EffectDef.Modal && OptionalCastPriceDef.Of(face)?.Kind != OptionalPriceKind.Teamwork)
        {
            await ModalSpellInAGameTests.PlayPaid(name);
            return;
        }

        foreach (var seats in new[] { 2, 4 }) await PlayPrice(name, seats);
    }

    internal static Task PlayPrice(string name, int seats, bool playersGame = false) =>
        OptionalCastPriceDef.Of(NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0])?.Kind switch
        {
            OptionalPriceKind.Bargain => LinkedCastInAGameTests.PlayBargain(name, seats, playersGame),
            OptionalPriceKind.Teamwork => TeamworkInAGameTests.Play(name, seats, playersGame),
            OptionalPriceKind.Additional => SingleOptionalPriceInAGameTests.Play(name, seats, playersGame),
            _ => PlayBuyback(name, seats, playersGame),
        };

    internal static bool IsBargain(string name) =>
        NamedCardFactory.DeclaredDefinitionOf(name) is { } definition
        && OptionalCastPriceDef.Of(definition.Faces[0])?.Kind == OptionalPriceKind.Bargain;

    internal static bool IsBargainReduction(CardEntity card, PrintedLine line) =>
        IsBargain(card.Name) && FamilyRegistry.Reader<OwnSpellCostFamily>().Read(card, line) is { } reading
        && FamilyRegistry.Reader<OwnSpellCostFamily>().DefineOn(card, reading) is
            [CostModifierDef { LinkedAdditionalPrice: OptionalPriceKind.Bargain }];

    private static async Task PlayBuyback(string name, int seats, bool playersGame = false)
    {
        var face = NamedCardFactory.DeclaredDefinitionOf(name)!.Faces[0];
        var price = OptionalCastPriceDef.Of(face)!;
        var seat = new TestSeat(Deck: ["Island", "Swamp", "Forest", "Plains"]);
        var extraSeat = seats == 4 ? seat : null;
        using var game = new TestGame(seat, seat, extraSeat, dave: extraSeat, playersGame: playersGame);
        Table.Count();
        var you = game.Alice;
        game.SetTurn(you);
        game.Place(game.Bob, "Grizzly Bears");
        game.Place(game.Bob, "Memnite");
        game.Place(game.Bob, "Glorious Anthem");
        game.Place(game.Bob, "Forest");
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var card = game.Place(you, name, ZoneType.Hand);
        var payment = Supply(game, you, price.Costs);
        if (face.Spell?.Targets.Any(target => target.Filter is Targeting.SpellSelector) == true)
            game.PushSpell(game.Bob, game.Place(game.Bob, "Opt", ZoneType.Hand));
        game.Script(you).OtherTargets = request => request.LegalCandidates.Take(request.MinTargets).ToArray();
        var mana = ManaCost.Parse(face.Printed.ManaCost!);
        if (mana.HasX)
        {
            game.Script(you).QueueX(1);
            mana = mana.WithXPaid(1);
        }
        if (price.Costs is [CostDef.Mana extra]) mana = mana.Combine(ManaCost.Parse(extra.Cost));
        game.AddMana(you, KeywordLines.Mana(mana.ToBraceString()));
        var way = PaidWay(game, card);

        Assert.True(await game.ActAsync(you, Action(way)), string.Join(" ", game.Script(you).ActionsReversed));
        payment.Check();
        Assert.True(you.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Contains(card, you.Zones.Hand.GetCards());
    }

    internal static RequiredCastPaymentFixture Supply(TestGame game, Player payer, Seq<CostDef> parts, int times = 1)
    {
        var fixture = RequiredCastPaymentFixture.Supply(game, payer,
            new Seq<CostDef>(Enumerable.Range(0, times).SelectMany(_ => parts).Where(cost => cost is not CostDef.Mana)));
        fixture.PreferReturnsAndSacrifices();
        return fixture;
    }

    internal static CastOption PaidWay(TestGame game, Card card, int times = 1)
    {
        var context = game.Context();
        var offered = new OfferDryRun(context, game.Services.Effects);
        return Assert.Single(CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, card)
                && way.Additional?.Any(cost => cost is OptionalCastPayment paid && paid.Times == times) == true)
            .Select(offered.Offer).OfType<CastOption>());
    }

    internal static PriorityAction.CastSpell Action(CastOption option) =>
        new(option.Card, [], AlternativeCost: option.Alternative, AdditionalCosts: option.Additional, MdfcBackFace: option.BackFace)
        { ZonePermissionId = option.ZonePermissionId, LibraryHaste = option.LibraryHaste, PermissionOfferId = option.Id };

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(2, true, true)]
    [InlineData(4, true, true)]
    public async Task CapsizeReturnsOnlyWhenBoughtBackAndResolved(int seats, bool buyback, bool loseTarget)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var target = game.Place(game.Players[^1], "Grizzly Bears");
        var capsize = game.Place(game.Alice, "Capsize", ZoneType.Hand);
        game.AddMana(game.Alice, "3UU");

        var context = game.Context();

        CastOption[] Offers() => [.. CastOptions.Candidates(game.Alice, context)
            .Where(way => ReferenceEquals(way.Card, capsize))
            .Select(new OfferDryRun(context, game.Services.Effects).Offer).OfType<CastOption>()];

        Assert.Equal("{1}{U}{U}", Assert.Single(Offers()).ManaCost.ToBraceString());
        game.AddMana(game.Alice, "1");
        var options = Offers();
        Assert.Equal(new[] { "{1}{U}{U}", "{4}{U}{U}" },
            options.Select(way => way.ManaCost.ToBraceString()).Order());
        var chosen = options.Single(way => way.ManaCost.ToBraceString() == (buyback ? "{4}{U}{U}" : "{1}{U}{U}"));
        game.Script(game.Alice).QueueTargets([target]);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(capsize, [],
            AlternativeCost: chosen.Alternative, AdditionalCosts: chosen.Additional)));
        var spell = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Equal(buyback ? 6 : 3, spell.ManaSpent.Total);
        if (loseTarget) game.Leave(target, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(loseTarget ? ZoneType.Exile : ZoneType.Hand, target.Zone);
        Assert.Equal(buyback && !loseTarget ? ZoneType.Hand : ZoneType.Graveyard, capsize.Zone);
    }
}

using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Keywords;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Independent target and price witnesses for the released cards")]
public sealed class TargetSpellPriceInAGameTests
{
    [Theory]
    [InlineData(2, 0, false)]
    [InlineData(2, 1, false)]
    [InlineData(4, 2, false)]
    [InlineData(4, 3, false)]
    [InlineData(4, 3, true)]
    [Validates("Blinding Flare", 1)]
    [Validates("Blinding Flare", 2)]
    public async Task BlindingFlarePaysForEveryTargetAfterTheFirst(int seats, int count, bool free)
    {
        using var game = WithSeats(seats);
        var spell = Put(game, game.Alice, "Blinding Flare", free ? ZoneType.Exile : ZoneType.Hand);
        var blockers = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        var attacker = (Permanent)game.Place(game.Alice, "Hill Giant");
        var paid = Math.Max(0, count - 1) + (free ? 0 : 1);
        if (paid > 0) game.AddMana(game.Alice, new string('R', paid));
        if (free) ExilePlayPermission.Grant(spell, game.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var option = Assert.Single(CastOptions.Candidates(game.Alice, game.Context()), option => option.Card == spell);
        Assert.Equal(free ? "{0}" : "{R}", option.ManaCost.ToBraceString());

        game.Script(game.Alice).QueueTargets(blockers.Take(count).Cast<object>().ToArray());
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [], AlternativeCost: option.Alternative)));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        Assert.All(blockers, blocker => Assert.Equal(count == 0, BlockLegality.CanBlock(blocker, attacker, game.Services.Effects)));
    }

    private static readonly (string Name, string Reduced, string Printed, ZoneType Destination)[] TapCases =
    [
        ("Ajani's Response", "1W", "4W", ZoneType.Graveyard),
        ("Banish from Edoras", "2W", "4W", ZoneType.Exile),
        ("Grounded for Life", "1W", "4W", ZoneType.Graveyard),
        ("Luminous Rebuke", "1W", "4W", ZoneType.Graveyard),
        ("Quicksand Whirlpool", "2W", "5W", ZoneType.Exile),
        ("Seized from Slumber", "1W", "4W", ZoneType.Graveyard),
    ];

    public static TheoryData<string, string, string, ZoneType> TapPrices()
    {
        var data = new TheoryData<string, string, string, ZoneType>();
        foreach (var row in TapCases) data.Add(row.Name, row.Reduced, row.Printed, row.Destination);
        return data;
    }

    internal static bool CoversOwnPrice(string name) =>
        name is "Blinding Flare" or "Out of Air" || TapCases.Any(row => row.Name == name);

    internal static Task OwnPrice(string name)
    {
        var game = new TargetSpellPriceInAGameTests();
        if (name == "Blinding Flare") return game.BlindingFlarePaysForEveryTargetAfterTheFirst(4, 2, false);
        if (name == "Out of Air") return game.OutOfAirPricesTheSpellItWillCounter(4, true);
        var row = TapCases.Single(row => row.Name == name);
        return game.TappedCreatureCostsLess(name, row.Reduced, row.Printed, row.Destination);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(TapPrices))]
    [Validates("Ajani's Response", 1)]
    [Validates("Ajani's Response", 2)]
    [Validates("Banish from Edoras", 1)]
    [Validates("Banish from Edoras", 2)]
    [Validates("Grounded for Life", 1)]
    [Validates("Grounded for Life", 2)]
    [Validates("Luminous Rebuke", 1)]
    [Validates("Luminous Rebuke", 2)]
    [Validates("Quicksand Whirlpool", 1)]
    [Validates("Quicksand Whirlpool", 2)]
    [Validates("Seized from Slumber", 1)]
    [Validates("Seized from Slumber", 2)]
    public async Task TappedCreatureCostsLess(string name, string reduced, string printed, ZoneType destination)
    {
        foreach (var seats in new[] { 2, 4 })
        foreach (var tapped in new[] { true, false })
        {
            using var game = WithSeats(seats);
            var spell = Put(game, game.Alice, name);
            var target = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
            if (tapped) target.Tap();
            var full = Majik.Core.ValueObjects.ManaCost.Parse(tapped ? reduced : printed);
            game.Place(game.Alice, "Plains");
            for (var i = 0; i < full.Generic; i++) game.Place(game.Alice, "Wastes");
            Assert.Null(new OfferDryRun(game.Context(), game.Services.Effects).WhyNotCast(spell, null, null));
            Assert.Equal(Majik.Core.ValueObjects.ManaCost.Parse(printed), Assert.Single(
                CastOptions.Candidates(game.Alice, game.Context()), o => o.Card == spell).ManaCost);
            var reversals = game.Record<CastReversedEvent>();
            Assert.True(await game.CastAsync(game.Alice, spell, target), string.Join("\n", reversals.Select(e => e.Reason).Concat(game.Script(spell.Owner!).ActionsReversed)));
            Assert.True(game.Alice.ManaPool.IsEmpty);
            Assert.Equal(full, Assert.Single(game.Script(game.Alice).PaymentsAsked).Mana);
            await game.ResolveAsync();
            Assert.Equal(destination, target.Zone);
        }
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    [Validates("Out of Air", 1)]
    [Validates("Out of Air", 2)]
    public async Task OutOfAirPricesTheSpellItWillCounter(int seats, bool creature)
    {
        using var game = WithSeats(seats);
        var spell = Put(game, game.Bob, "Out of Air");
        var other = game.Place(game.Alice, creature ? "Grizzly Bears" : "Divination", ZoneType.Hand);
        game.AddMana(game.Alice, creature ? "1G" : "2U");
        Assert.True(await game.CastAsync(game.Alice, other));
        game.AddMana(game.Bob, creature ? "UU" : "2UU");
        var reversals = game.Record<CastReversedEvent>();
        Assert.True(await game.CastAsync(game.Bob, spell, game.Services.Stack.Top!), string.Join("\n", reversals.Select(e => e.Reason).Concat(game.Script(spell.Owner!).ActionsReversed)));
        Assert.True(game.Bob.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, other.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Boreal Elemental", 1)]
    [Validates("Boreal Elemental", 2)]
    public async Task BorealElementalTaxesSpellsAimedAtIt(int seats)
    {
        using var game = WithSeats(seats);
        var source = (Permanent)Put(game, game.Players[^1], "Boreal Elemental", ZoneType.Battlefield);
        Assert.True(source.HasEffectiveKeyword("Flying"));
        var spell = game.Place(game.Alice, "Murder", ZoneType.Hand);
        game.AddMana(game.Alice, "1BB");
        Assert.NotNull(new OfferDryRun(game.Context(), game.Services.Effects).WhyNotCast(spell, null, null));
        Assert.Null(spell.PendingCastTargets);
        game.AddMana(game.Alice, "2");
        Assert.True(await game.CastAsync(game.Alice, spell, source));
        Assert.True(game.Alice.ManaPool.IsEmpty);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, source.Zone);
    }

    [Fact]
    public async Task CancellingAnAffordableStriveChoiceLeavesNoTargetsOrPayment()
    {
        using var game = WithSeats(4);
        var spell = Put(game, game.Alice, "Blinding Flare");
        var candidates = Enumerable.Range(0, 100).Select(_ => game.Place(game.Bob, "Grizzly Bears")).ToArray();
        game.AddMana(game.Alice, "RR");
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Equal(candidates.Length, request.LegalCandidates.Count);
            Assert.Equal(2, request.MaxTargets);
            throw new CastCancelledException();
        });
        var cast = new PriorityAction.CastSpell(spell, []);
        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActAsync(game.Alice, cast));
        Assert.Equal(ZoneType.Hand, spell.Zone);
        Assert.Null(spell.PendingCastTargets);
        Assert.Equal(2, game.Alice.ManaPool.Units.Count());

        game.Script(game.Alice).QueueTargets(candidates.Take(2).Cast<object>().ToArray());
        Assert.True(await game.ActAsync(game.Alice, cast));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }

    private static TestGame WithSeats(int seats) => Table.New(Variant.Plain, atLeast: seats);

    private static Card Put(TestGame game, Player player, string name, ZoneType zone = ZoneType.Hand)
    {
        if (NamedCardFactory.DeclaredDefinitionOf(name) is not null) return game.Place(player, name, zone);
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var result = DefinitionGenerator.GenerateReplacing(row);
        Assert.True(result.Card is not null, string.Join("\n", result.Refusals));
        var card = (Card)DefinitionBuild.Build(result.Card!.Definition, player);
        game.Place(player, card, zone);
        return card;
    }
}

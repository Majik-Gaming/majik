using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[OwnCardRows("which cast options warn about spending a permanent and name a lone sacrifice when a graveyard permission adds the cost")]
public partial class CastOptionsInAGameTests
{
    [Fact]
    public void ASecondEligibleSacrificeEndsTheSearchForALoneName()
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, "Deadly Dispute", ZoneType.Hand);
        for (var i = 0; i < 12; i++) game.Place(game.Alice, "Savannah Lions");
        game.AddMana(game.Alice, "1B");

        // CR 601.2b. An offer can tell there is a choice without ranking every creature
        // as it would for the payment prompt. Count distinct visits across the dry run.
        var seen = new HashSet<Guid>();
        var cost = new SacrificeFilteredCost(p => { seen.Add(p.InstanceId); return true; }, "sacrifice a creature");
        var definition = SpellDefinition.Vanilla(_ => []) with { AdditionalCosts = [cost] };
        var option = PriorityLegalActions.Build(game.Context().Casting(spell, definition)).CastOptions!.Single();

        option.SpendsOtherPermanents.Should().BeTrue();
        option.Label.Should().NotContain("Savannah Lions");
        seen.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void DeadlyDispute_TheOfferNamesTheCostAndOnlyALoneSacrifice(int creatures)
    {
        using var game = new TestGame();
        var dispute = game.Place(game.Alice, "Deadly Dispute", ZoneType.Hand);
        for (var i = 0; i < creatures; i++) game.Place(game.Alice, "Savannah Lions");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");

        var option = PriorityLegalActions.Build(game.Context()).CastOptions!.Single(o => o.CardInstanceId == dispute.InstanceId);
        option.SpendsOtherPermanents.Should().BeTrue();
        option.Label.Should().Be("Cast Deadly Dispute — Sacrifice an artifact or creature"
            + (creatures == 1 ? " (Savannah Lions)" : ""));
        dispute.Zone.Should().Be(ZoneType.Hand);
        game.Alice.Zones.Battlefield.GetCards().Count(c => c.Name == "Savannah Lions").Should().Be(creatures);
    }

    [Fact]
    public void ACostWithAnAlternativeToSacrifice_RequiresConfirmationButDoesNotNameAVictim()
    {
        using var game = new TestGame();
        var payment = game.Place(game.Alice, "Final Payment", ZoneType.Hand);
        game.Place(game.Alice, "Savannah Lions");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WB");

        var option = PriorityLegalActions.Build(game.Context()).CastOptions!.Single(o => o.CardInstanceId == payment.InstanceId);
        option.SpendsOtherPermanents.Should().BeTrue();
        option.Label.Should().ContainEquivalentOf("pay 5 life or sacrifice a creature or enchantment").And.NotContain("Savannah Lions");
    }

    [Fact]
    public async Task ABorderpost_OnlyTheAlternativeReturnsALand()
    {
        var t = Build(Hand("Fieldmist Borderpost"), [CardSubtype.Plains, CardSubtype.Island, CardSubtype.Forest], Nothing, NoLands);
        var post = t.Find(t.Alice, "Fieldmist Borderpost");
        var options = OptionsFor(await Play(t, 0, 1, (_, _) => null), post);
        options.Single(o => o.Kind == "Normal").SpendsOtherPermanents.Should().BeFalse();
        var price = options.Single(o => o.Kind == "Alternative");
        price.SpendsOtherPermanents.Should().BeTrue();
        price.Label.Should().Contain("return a basic land");
    }

    // CR 118.8, 601.2b, 709.3, 712.3, 716.3. A permission adds a cost to each spell it
    // permits. The very same face / kicker in hand has no such cost.
    [Theory]
    [InlineData("Lovestruck Beast", "adventure")]
    [InlineData("Beck // Call", "split-left")]
    [InlineData("Beck // Call", "split-right")]
    [InlineData("Birgi, God of Storytelling", "back-face")]
    [InlineData("Orim's Chant", "kicked")]
    public async Task AGrantedSacrifice_BelongsToTheWayCastFromTheGraveyard(string name, string way)
    {
        var t = Build([(name, ZoneType.Hand), (name, ZoneType.Graveyard), ("Savannah Lions", ZoneType.Battlefield)],
            [CardSubtype.Forest, CardSubtype.Forest, CardSubtype.Plains, CardSubtype.Plains, CardSubtype.Mountain, CardSubtype.Island],
            Nothing, NoLands);
        var hand = t.Find(t.Alice, name);
        var grave = t.Alice.Zones.Graveyard.GetCards().Single();
        var token = new object();
        var prompts = await Play(t, 0, 1, (_, _) => null, (prompt, me) =>
        {
            if (me == t.Alice && prompt.ExpectedKinds.Contains(nameof(MulliganCommand)))
                ZonePlayPermissions.Add(token, me, new ZonePlayPermission
                {
                    From = ZoneType.Graveyard,
                    Spells = static _ => true,
                    AdditionalCost = static () => new SacrificeACreatureAdditionalCost(),
                });
            return null;
        });
        var own = OptionsFor(prompts, hand).Single(o => o.Id == way);
        own.SpendsOtherPermanents.Should().BeFalse();
        own.Label.Should().NotContain("Savannah Lions");
        var granted = OptionsFor(prompts, grave).Single(o => o.Id.EndsWith(way, StringComparison.Ordinal));
        granted.SpendsOtherPermanents.Should().BeTrue();
        granted.Label.Should().ContainEquivalentOf("sacrifice a creature").And.Contain("Savannah Lions");
    }

    [Fact]
    public void AFaceDownSacrifice_TheOfferDoesNotDiscloseTheCard()
    {
        using var game = new TestGame();
        var dispute = game.Place(game.Alice, "Deadly Dispute", ZoneType.Hand);
        ((Permanent)game.Place(game.Alice, "Savannah Lions")).MarkFaceDown();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "1B");
        var option = PriorityLegalActions.Build(game.Context()).CastOptions!.Single(o => o.CardInstanceId == dispute.InstanceId);
        option.SpendsOtherPermanents.Should().BeTrue();
        option.Label.Should().Be("Cast Deadly Dispute — Sacrifice an artifact or creature");
    }

    [Theory]
    [InlineData("Guardian of Vitu-Ghazi", "Watchwolf", "6GW")]
    [InlineData("Kappa Cannoneer", "Ornithopter", "5U")]
    public void OptionalTapsToHelpPayMana_DoNotCommitThePlayerToSpendingAPermanent(string name, string helper, string mana)
    {
        using var game = new TestGame();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, helper);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        var option = PriorityLegalActions.Build(game.Context()).CastOptions!.Single(o => o.CardInstanceId == spell.InstanceId);
        option.SpendsOtherPermanents.Should().BeFalse();
    }

    [Fact]
    public async Task AFreeExileCast_StillIncludesTheSpellsAdditionalCost()
    {
        var t = Build([("Deadly Dispute", ZoneType.Exile), ("Savannah Lions", ZoneType.Battlefield)], NoLands, Nothing, NoLands);
        var card = (Card)t.Find(t.Alice, "Deadly Dispute");
        card.GrantRuntimeExileCast(t.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var option = Assert.Single(OptionsFor(await Play(t, 0, 1, (_, _) => null), card));
        option.SpendsOtherPermanents.Should().BeTrue();
        option.Label.Should().Contain("Savannah Lions");
    }
}

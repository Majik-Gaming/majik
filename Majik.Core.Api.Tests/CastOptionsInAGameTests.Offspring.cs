using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class CastOptionsInAGameTests
{
    [Fact]
    public void ManifoldMouse_HasBothTheBaseAndTheOffspringPrice()
    {
        using var game = new TestGame();
        var mouse = game.Place(game.Alice, "Manifold Mouse", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRRR");

        var options = CastOptions.Candidates(game.Alice, game.Context(game.Alice))
            .Where(option => option.Card == mouse).ToList();

        options.Should().ContainSingle(option => option.Kind == "Normal" && CastOptions.Braces(option.ManaCost) == "{1}{R}");
        options.Should().ContainSingle(option => option.Kind == "Offspring" && CastOptions.Braces(option.ManaCost) == "{3}{R}");
    }

    [Fact]
    [Validates("Manifold Mouse", 1)]
    [Validates("Splash Lasher", 1)]
    [Validates("Thundertrap Trainer", 1)]
    public async Task ThreePrintedOffspringCostsArePaidThroughTheClientOffer()
    {
        await OffspringChoice("Manifold Mouse", "Mountain", 4, 2, pay: true, "{3}{R}");
        await OffspringChoice("Splash Lasher", "Island", 6, 4, pay: true, "{4}{U}{U}");
        await OffspringChoice("Thundertrap Trainer", "Island", 6, 2, pay: true, "{5}{U}");
    }

    [Theory]
    [InlineData(4, "{3}{R}")]
    [InlineData(2, null)]
    public Task APlainCastDeclinesOffspring(int available, string? offeredPrice) =>
        OffspringChoice("Manifold Mouse", "Mountain", available, 2, pay: false, offeredPrice);

    private static async Task OffspringChoice(
        string name, string land, int mana, int printedMana, bool pay, string? offeredPrice)
    {
        var table = LiveTable.Create(new Seat(Hand: [name], Battlefield: Enumerable.Repeat(land, mana).ToArray()), new Seat());
        using var facade = table.Facade;
        var card = (Card)table.In(table.Alice, ZoneType.Hand, name);
        var option = pay ? "normal-offspring:0" : "normal";
        table.DeclineTargets = name == "Splash Lasher";
        await table.RunAsync(prompt => card.Zone == ZoneType.Hand
            && prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == card.InstanceId && o.Id == option) == true
            ? new CastSpellCommand(card.InstanceId, [], null, null, CastOptionId: option)
            : null);

        table.Problems.Should().BeEmpty();
        var paidOffer = Offered(table.Prompts, card, "Offspring");
        (paidOffer?.ManaCost).Should().Be(offeredPrice);
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.WasOffspringPaid.Should().Be(pay);
        table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped).Should().Be(pay ? mana : printedMana);
        var copies = table.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Where(c => c.Name == name && c.IsToken);
        copies.Should().HaveCount(pay ? 1 : 0).And.OnlyContain(c =>
            c.GetEffectivePower() == 1 && c.GetEffectiveToughness() == 1 && !c.WasOffspringPaid);
    }

    [Fact]
    public async Task ColoredOffspringNeedsItsOwnBlueMana()
    {
        var table = Build([("Splash Lasher", ZoneType.Hand)],
            [CardSubtype.Island, CardSubtype.Mountain, CardSubtype.Mountain, CardSubtype.Mountain,
                CardSubtype.Mountain, CardSubtype.Mountain], [], []);
        using var facade = table.Facade;
        var lasher = table.Find(table.Alice, "Splash Lasher");

        var prompts = await Play(table, 0, 1, (_, _) => null);

        Offered(prompts, lasher, "Normal").Should().NotBeNull();
        Offered(prompts, lasher, "Offspring").Should().BeNull();
    }

    [Fact]
    public async Task CancellingOffspringRestoresTheCardAndAPlainRetryDoesNotPayIt()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Manifold Mouse"],
            Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var mouse = (Card)table.In(table.Alice, ZoneType.Hand, "Manifold Mouse");
        bool cancelled = false;
        bool restored = false;

        table.CancelAt = _ =>
        {
            if (cancelled) return false;
            cancelled = true;
            return true;
        };
        await table.RunAsync(prompt =>
        {
            var choice = cancelled ? "normal" : "normal-offspring:0";
            if (prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == mouse.InstanceId && o.Id == choice) != true)
                return null;
            if (cancelled)
                restored = !mouse.WasOffspringPaid && mouse.Zone == ZoneType.Hand
                    && table.Alice.Zones.Battlefield.GetCards().OfType<Land>().All(l => !l.IsTapped);
            return new CastSpellCommand(mouse.InstanceId, [], null, null, CastOptionId: choice);
        });

        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        restored.Should().BeTrue();
        mouse.Zone.Should().Be(ZoneType.Battlefield);
        mouse.WasOffspringPaid.Should().BeFalse();
        table.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Should().ContainSingle();
    }

    [Theory]
    [InlineData("wrong price")]
    [InlineData("wrong card")]
    [InlineData("wrong instance")]
    [InlineData("duplicate")]
    public async Task ForgedOffspringIsRefusedBeforePayment(string fault)
    {
        var table = Build([("Manifold Mouse", ZoneType.Hand), ("Pawpatch Recruit", ZoneType.Hand)],
            Enumerable.Repeat(CardSubtype.Mountain, 8).ToArray(), [], []);
        using var facade = table.Facade;
        var mouse = (Card)table.Find(table.Alice, "Manifold Mouse");
        var cost = new OffspringAdditionalCost(fault == "wrong card" ? table.Find(table.Alice, "Pawpatch Recruit") : mouse,
            ManaCost.Parse(fault == "wrong price" ? "{1}" : "{2}"), fault == "wrong instance" ? 1 : 0);

        await AssertCastRefused(table, mouse, ZoneType.Hand, additional: fault == "duplicate" ? [cost, cost] : [cost]);

        mouse.WasOffspringPaid.Should().BeFalse();
        table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Should().OnlyContain(l => !l.IsTapped);
    }

    [Fact]
    public async Task BotOfferAndReplayDistinguishSamePriceOffspringInstances()
    {
        using var game = new TestGame();
        var mouse = (Permanent)game.Place(game.Alice, "Manifold Mouse", ZoneType.Hand);
        OffspringAbility.Attach(mouse, game.Services.Triggers, ManaCost.Parse("{2}"), instance: 1);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "5R");
        var context = game.Context(game.Alice);
        var offers = OfferedPriorityActions.For(context).OfType<PriorityAction.CastSpell>().Where(c => c.Card == mouse).ToArray();
        offers.Select(o => o.OffspringOfferId).Should().Equal(null, "normal-offspring:0", "normal-offspring:1", "normal-offspring:0,1");
        var payBoth = offers[^1];
        var encoded = BotDecisionCodec.EncodePriority(payBoth);
        var payload = JsonSerializer.Deserialize<BotDecisionPayload>(JsonSerializer.Serialize(encoded))!;
        var replay = (PriorityAction.CastSpell)BotDecisionCodec.DecodePriority(payload, context, game.Alice);

        replay.AdditionalCosts!.OfType<OffspringAdditionalCost>().Select(c => c.Instance).Should().Equal(0, 1);
        (await game.ActAsync(game.Alice, replay)).Should().BeTrue();
        await game.ResolveAsync();

        game.Alice.Zones.Battlefield.GetCards().OfType<Creature>().Where(c => c.IsToken).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("evoke")]
    [InlineData("evoke pitch")]
    [InlineData("blitz")]
    [InlineData("plain")]
    [InlineData("exile free")]
    [InlineData("exile paid")]
    [InlineData("graveyard")]
    [InlineData("other graveyard")]
    [InlineData("escape")]
    [InlineData("citadel")]
    public async Task CopiesKeepTheOffspringDecisionOnEachCastRoute(string route)
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var bob = game.Bob;
        var zone = route switch
        {
            "blitz" or "citadel" => ZoneType.Library,
            "exile free" or "exile paid" => ZoneType.Exile,
            "graveyard" or "other graveyard" or "escape" => ZoneType.Graveyard,
            _ => ZoneType.Hand,
        };
        var mouse = (Permanent)game.Place(route == "other graveyard" ? bob : alice, "Manifold Mouse", zone);
        var price = ManaCost.Parse("{R}");
        Card? pitched = null;
        switch (route)
        {
            case "blitz":
                LibraryTopPlayPermissions.AddGrant(mouse, alice, TopPlayFilter.Creatures,
                    topCastAltCostFactory: () => PrintedAlternativeCost.For(TurnCastPrice.Of(AlternativePriceKeyword.Blitz)!.Price(price)));
                break;
            case "citadel":
                game.Place(alice, "Bolas's Citadel");
                break;
            case "exile free":
                mouse.GrantRuntimeExileCast(alice, PermittedCastPrice.WithoutPayingItsManaCost);
                break;
            case "exile paid":
                mouse.GrantRuntimeExileCast(alice, PermittedCastPrice.ItsManaCost);
                break;
            case "graveyard":
                mouse.GrantRuntimeGraveyardCast();
                break;
            case "other graveyard":
                mouse.GrantRuntimeGraveyardNonOwnerCast(alice);
                break;
            case "escape":
                game.Place(alice, "Mountain", ZoneType.Graveyard);
                mouse.GrantRuntimeEscape(1);
                break;
            case "evoke":
                mouse.SetPrintedTurnPrice(PrintedAlternativeCostParser.TryParseKeyword("Evoke {R}"));
                break;
            case "evoke pitch":
                mouse.SetPrintedTurnPrice(PrintedAlternativeCostParser.TryParseKeyword("Evoke—Exile a red card from your hand."));
                pitched = game.Place(alice, "Lightning Bolt", ZoneType.Hand);
                break;
        }
        game.SetTurn(alice);
        game.AddMana(alice, "3R");
        var paysAnAlternative = route is not ("plain" or "exile paid" or "graveyard" or "other graveyard");
        var cast = OfferedPriorityActions.For(game.Context(alice)).OfType<PriorityAction.CastSpell>()
            .Should().ContainSingle(c => c.Card == mouse && c.OffspringOfferId != null
                && (c.AlternativeCost != null) == paysAnAlternative, route).Which;

        (await game.ActAsync(alice, cast)).Should().BeTrue();
        if (pitched is not null) pitched.Zone.Should().Be(ZoneType.Exile);
        var original = game.Services.Stack.GetAll().OfType<Spell>().Single();
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, bob);
        var copy = game.Services.Stack.GetAll().OfType<Spell>().Single(s => s.IsCopy);
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, copy, bob);
        await game.ResolveAsync();

        var copies = bob.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
        copies.Should().HaveCount(4).And.OnlyContain(c => c.IsToken && c.Name == mouse.Name);
        copies.Count(c => c.WasOffspringPaid).Should().Be(2);
        copies.Where(c => c.WasOffspringPaid).Should().OnlyContain(c =>
            c.PricePaid == (route.StartsWith("evoke", StringComparison.Ordinal) ? AlternativePriceKeyword.Evoke
                : route == "blitz" ? AlternativePriceKeyword.Blitz : null));
        copies.Count(c => !c.WasOffspringPaid && c.GetEffectivePower() == 1 && c.GetEffectiveToughness() == 1)
            .Should().Be(2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FreeExilePermissionLeavesTheOffspringCostOptional(bool pay)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Manifold Mouse"], Battlefield: ["Mountain", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var mouse = (Card)table.In(table.Alice, ZoneType.Hand, "Manifold Mouse");
        facade.Zones.MoveCard(mouse, ZoneType.Hand, ZoneType.Exile);
        mouse.GrantRuntimeExileCast(table.Alice, PermittedCastPrice.WithoutPayingItsManaCost);
        var option = pay ? "exile-offspring:0" : "exile";
        await table.RunAsync(prompt =>
            prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == mouse.InstanceId && o.Id == option) == true
                ? new CastSpellCommand(mouse.InstanceId, [], null, null, CastOptionId: option)
                : null);

        table.Problems.Should().BeEmpty();
        Offered(table.Prompts, mouse, "Offspring")!.ManaCost.Should().Be("{2}");
        mouse.Zone.Should().Be(ZoneType.Battlefield);
        mouse.WasOffspringPaid.Should().Be(pay);
        table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped).Should().Be(pay ? 2 : 0);
    }

    [Fact]
    public async Task FacadeReplayKeepsTheExactOffspringSelectionWhenPricesAreEqual()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(new Seat(Hand: ["Manifold Mouse"],
                Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]), new Seat());
            table.KeepOpeningHands = true;
            var mouse = (Permanent)table.In(table.Alice, ZoneType.Hand, "Manifold Mouse");
            OffspringAbility.Attach(mouse, table.Facade.Game.Services.Triggers, ManaCost.Parse("{2}"), instance: 1);
            return table;
        }

        var table = Position();
        using var facade = table.Facade;
        var mouse = (Card)table.In(table.Alice, ZoneType.Hand, "Manifold Mouse");
        await table.RunAsync(prompt =>
        {
            var offers = prompt.LegalActions?.CastOptions?
                .Where(o => o.CardInstanceId == mouse.InstanceId && o.Kind == "Offspring").ToList();
            if (offers is not { Count: > 0 }) return null;
            offers.Select(o => o.ManaCost).Should().Equal("{3}{R}", "{3}{R}");
            return new CastSpellCommand(mouse.InstanceId, [], null, null, CastOptionId: "normal-offspring:1");
        });

        table.Problems.Should().BeEmpty();
        mouse.CastOfThisObject.OffspringPaid.Select(p => p.Instance).Should().Equal(1);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var replayedMouse = replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Should().ContainSingle(c => c.Name == mouse.Name && !c.IsToken).Which;
        replayedMouse.CastOfThisObject.OffspringPaid.Select(p => p.Instance).Should().Equal(1);
        replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(c => c.Name == mouse.Name && c.IsToken).Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CascadeLeavesTheOffspringCostOptionalWhileResolving(bool pay)
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Bloodbraid Elf"], Library: ["Manifold Mouse"],
                Battlefield: ["Forest", "Mountain", "Mountain", "Mountain", "Forest", "Forest"]), new Seat());
        using var facade = table.Facade;
        var elf = table.In(table.Alice, ZoneType.Hand, "Bloodbraid Elf");
        var mouse = (Card)table.In(table.Alice, ZoneType.Library, "Manifold Mouse");
        table.ModeAnswer = pay ? 1 : 0;
        var copied = false;
        await table.RunAsync(table.InMain(() => LiveTable.Cast(elf)), _ =>
        {
            if (!copied && facade.LiveStack.Top is Spell original && original.Card == mouse)
            {
                SpellCopier.PushCopyOfTopSpell(facade.LiveStack, original, table.Bob);
                copied = true;
            }
            return null;
        });

        table.Problems.Should().BeEmpty();
        copied.Should().BeTrue();
        table.Bob.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Count(c => c.IsToken && c.Name == mouse.Name).Should().Be(pay ? 2 : 1);
        table.Prompts.Should().Contain(prompt => prompt.ModeOptions != null
            && prompt.ModeOptions.Any(o => o.Text.Contains("Offspring {2}")));
        mouse.Zone.Should().Be(ZoneType.Battlefield);
        mouse.WasOffspringPaid.Should().Be(pay);
        table.Alice.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped).Should().Be(pay ? 6 : 4);
    }
}

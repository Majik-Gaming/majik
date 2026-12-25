using FluentAssertions;
using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>Project item 348708897: a bot judges a tax to attack or block (CR 508.1g-j, 509.1d-f) as it declares. It
/// declares only what it will pay for, so no declaration is reversed for non-payment (both bots, real games).</summary>
[Trait("Category", "Guard")]
public sealed class BotAttackTaxTests
{
    public static TheoryData<bool> Bots => new() { true, false };

    private static TestGame Seated(bool clientBot, int seats = 2)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Enormous Baloth", 20)]);
        var game = new TestGame(alice: deck, bob: deck,
            carol: seats > 2 ? deck : null, dave: seats > 3 ? deck : null);
        foreach (var player in game.Players)
            game.SetAgent(player, clientBot
                ? new BotPlayerAgent(player, new BotConfig("Default"))
                : new HeuristicBotAgent());
        return game;
    }

    private static List<Permanent> Board(TestGame game, Player player, params string[] names) =>
        names.Select(n => (Permanent)game.Place(player, n, ZoneType.Battlefield)).ToList();

    private static int TappedLands(Player player) =>
        player.Zones.Battlefield.GetCards().OfType<Land>().Count(l => l.IsTapped);

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnAffordableTax_IsPaid_AndTheCreatureAttacks(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Hill Giant", "Wastes", "Wastes");
        Board(game, game.Bob, "Propaganda");
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(17, "Hill Giant attacked");
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ATaxItCannotPay_KeepsTheCreatureHome(bool clientBot)
    {
        using var game = Seated(clientBot);
        var giant = Board(game, game.Alice, "Hill Giant", "Wastes")[0];
        Board(game, game.Bob, "Propaganda", "Ghostly Prison");
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
        giant.IsTapped.Should().BeFalse();
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ManaForOneOfTwo_PaysForTheStrongerOne(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Grizzly Bears", "Hill Giant", "Wastes", "Wastes", "Wastes");
        Board(game, game.Bob, "Propaganda");
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(17, "the Giant alone attacked for its {2}");
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AtATable_TheUntaxedPlayerIsAttacked(bool clientBot)
    {
        using var game = Seated(clientBot, seats: 4);
        Board(game, game.Alice, "Hill Giant");
        Board(game, game.Bob, "Propaganda");
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(20);
        game.Players.Skip(2).Sum(p => 20 - p.LifeTotal).Should().Be(3, "Hill Giant attacked a player who asks nothing");
    }

    /// <summary>CR 508.1b — Propaganda does not protect its controller's planeswalker.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AnUntaxedPlaneswalker_IsAttackedInsteadOfItsController(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Hill Giant");
        var walker = (Permanent)game.Enter(game.Bob, "Jace Beleren");
        Board(game, game.Bob, "Propaganda");
        var reversals = game.Record<DeclarationReversedEvent>();
        var attacked = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        attacked.Should().ContainSingle().Which.DefendingPlayerOrPlaneswalker.Should().BeSameAs(walker);
    }

    /// <summary>A kill is taken before an untaxed attack elsewhere (the client bot's table attack finds it).</summary>
    [Fact]
    public async Task ATaxedDefenderItCanKill_IsStillAttacked_AtATable()
    {
        using var game = Seated(clientBot: true, seats: 4);
        Board(game, game.Alice, "Hill Giant", "Wastes", "Wastes");
        Board(game, game.Bob, "Propaganda");
        game.Bob.LoseLife(game.Bob.LifeTotal - 3);
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().BeLessThanOrEqualTo(0, "the {2} buys the kill");
    }

    /// <summary>What else the mana would do: the {4} for two damage is paid when nothing else wants it, not when it is
    /// the bot's Counterspell, and always when it kills.</summary>
    [Theory]
    [InlineData(true, false, 20, 18)]
    [InlineData(false, false, 20, 18)]
    [InlineData(true, true, 20, 20)]
    [InlineData(false, true, 20, 20)]
    [InlineData(true, true, 2, 0)]
    [InlineData(false, true, 2, 0)]
    public async Task ATollThatCostsAnInstant_IsPaidOnlyWhenItIsWorthIt(bool clientBot, bool holds, int life, int after)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Grizzly Bears", "Island", "Island", "Island", "Island");
        Board(game, game.Bob, "Propaganda", "Ghostly Prison");
        if (holds) game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.Bob.LoseLife(game.Bob.LifeTotal - life);
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(after);
    }

    /// <summary>CR 508.1h — a counted tax is read from the board: Sphere of Safety and Collective Restraint.</summary>
    [Theory]
    [InlineData(true, "Sphere of Safety", 17)]
    [InlineData(false, "Sphere of Safety", 17)]
    [InlineData(true, "Collective Restraint", 20)]
    [InlineData(false, "Collective Restraint", 20)]
    public async Task ACountedTax_IsJudgedByWhatItCostsNow(bool clientBot, string tax, int after)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Hill Giant", "Wastes");
        Board(game, game.Bob, tax, "Island", "Mountain");
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(after);
    }

    /// <summary>CR 732.1 — after a payment that was not made, the judge declares nothing it would have to pay for.</summary>
    [Fact]
    public void AfterAnUnpaidCost_NoTaxedAttackIsDeclaredAgain()
    {
        using var game = Seated(clientBot: false);
        var giant = Board(game, game.Alice, "Hill Giant", "Wastes", "Wastes")[0];
        Board(game, game.Bob, "Propaganda");
        var request = new AttackRequest(game.Alice, [giant], game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);
        var plan = new CombatPlan([new AttackerDeclaration(giant, game.Bob)]);

        TollJudge.Attacks(context, plan).Attackers.Should().ContainSingle();
        TollJudge.Attacks(context, plan).Attackers.Should().ContainSingle("asking twice changes nothing");
        request.Unpaid = true;

        TollJudge.Attacks(context, plan).Attackers.Should().BeEmpty();
    }

    /// <summary>CR 509.1d — no playable card asks a cost to block yet, so the engine's own mechanism is registered.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABlockTax_IsPaidWhenTheBlockSavesTheBot(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Grizzly Bears");
        Board(game, game.Bob, "Hill Giant", "Wastes", "Wastes");
        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(_ => 2));
        game.Bob.LoseLife(game.Bob.LifeTotal - 2);
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(2, "the Giant blocked");
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABlockTaxItCannotPay_DeclaresNoBlock(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Grizzly Bears");
        Board(game, game.Bob, "Hill Giant", "Wastes");
        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(_ => 2));
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
    }
}

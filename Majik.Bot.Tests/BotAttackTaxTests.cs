using System.Reflection;
using FluentAssertions;
using Majik.Bot.Combat;
using Majik.Core.Api.BotReplay;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Payments;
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

    /// <summary>CR 508.1h-j. Only one creature needs to attack for lethal. Paying for the entire team is impossible.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task AWinningSubset_IsPaidEvenWhenTheWholeAttackIsTooExpensive(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Grizzly Bears", "Savannah Lions", "Island", "Island", "Island", "Island");
        Board(game, game.Bob, "Propaganda", "Ghostly Prison");
        game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.Bob.LoseLife(18);
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().ContainSingle();
        game.Bob.LifeTotal.Should().Be(0);
    }

    /// <summary>The recorded yes or no must stay between the declaration and the mana choice in a replay.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ADeclarationPayment_StillRecordsItsAnswer(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Hill Giant", "Plains", "Plains");
        Board(game, game.Bob, "Ghostly Prison");
        var script = new List<BotDecisionRecord>();
        game.SetAgent(game.Alice, new RecordingPlayerAgent(
            clientBot ? new BotPlayerAgent(game.Alice, new BotConfig("Default")) : new HeuristicBotAgent(),
            record =>
            {
                script.Add(record);
                return Task.CompletedTask;
            }));

        await game.RunTurnAsync(game.Alice);

        var declaration = script.FindIndex(record => record.Kind == BotDecisionKind.Attackers);
        declaration.Should().BeGreaterThanOrEqualTo(0);
        script[declaration + 1].Payload.Should().Be(new YesNoPayload(true));
        game.Bob.LifeTotal.Should().Be(17);
    }

    /// <summary>CR 508.1d. With only taxed defenders even an affordable attack is optional.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ARequirement_DoesNotForceTheBotToSpendItsCounterspell(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Crazed Goblin", "Island", "Island");
        Board(game, game.Bob, "Propaganda");
        game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().BeEmpty();
        reversals.Should().BeEmpty();
        TappedLands(game.Alice).Should().Be(0);
    }

    /// <summary>The reported stall at four seats with 36 untapped Plains, even when every opponent is taxed.</summary>
    [Fact]
    public async Task ALongGameWithManaToSpare_PaysOncePerCombat()
    {
        using var game = Seated(clientBot: false, seats: 4);
        Board(game, game.Alice, "Hill Giant");
        Board(game, game.Alice, [.. Enumerable.Repeat("Plains", 36)]);
        foreach (var opponent in game.Players.Skip(1)) Board(game, opponent, "Ghostly Prison");
        var attacks = game.Record<CreatureAttacksEvent>();
        var reversals = game.Record<DeclarationReversedEvent>();

        for (var turn = 0; turn < 3; turn++)
        {
            await game.RunTurnAsync(game.Alice);
            TappedLands(game.Alice).Should().Be(2);
        }

        attacks.Should().HaveCount(3);
        reversals.Should().BeEmpty();
    }

    [Fact]
    public void NoTax_AWideAttackAllocatesOnlyTheOrdinaryLegalityCheck()
    {
        using var game = Seated(clientBot: true);
        var army = Board(game, game.Alice, [.. Enumerable.Repeat("Grizzly Bears", 64)]);
        var request = new AttackRequest(game.Alice, army, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        var context = game.Context(game.Alice).Declaring(request);
        var plan = new CombatPlan(army.Select(c => new AttackerDeclaration(c, game.Bob)).ToArray());
        LegalAttacks.Ensure(context, plan).Should().BeSameAs(plan);

        static long Allocated(Action run)
        {
            run();
            var least = long.MaxValue;
            for (var i = 0; i < 10; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                run();
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }
            return least;
        }

        var ordinary = Allocated(() => request.Check(plan));
        Allocated(() => LegalAttacks.Ensure(context, plan)).Should().Be(ordinary);
    }

    [Fact]
    public void RepairCannotBringBackAnUnpaidAttack()
    {
        using var game = Seated(clientBot: true);
        var giant = Board(game, game.Alice, "Hill Giant", "Wastes", "Wastes")[0];
        Board(game, game.Bob, "Ghostly Prison");
        var request = new AttackRequest(game.Alice, [giant], game.Players, game.Services.Effects, game.Services.AttackRestrictions)
            { Unpaid = true };
        // A stale defender is repaired to the only legal player, who asks a cost.
        var stale = new CombatPlan([new AttackerDeclaration(giant, game.Alice)]);

        LegalAttacks.Ensure(game.Context(game.Alice).Declaring(request), stale).Attackers.Should().BeEmpty();
    }

    private static void AttackIntoBlocker(TestGame game)
    {
        var bear = Board(game, game.Alice, "Grizzly Bears")[0];
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(bear, game.Bob)]));
        game.SetAgent(game.Alice, script);
    }

    /// <summary>CR 732.1. Backing out at the mana step tests the whole retry, including the held attack tap.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task CancellingTheManaChoice_LeavesNoSecondTaxedDeclaration(bool clientBot, bool blocking)
    {
        using var game = Seated(clientBot);
        var payer = blocking ? game.Bob : game.Alice;
        var giant = Board(game, payer, "Hill Giant", "Wastes", "Wastes")[0];
        if (blocking)
        {
            AttackIntoBlocker(game);
            game.Bob.LoseLife(18);
            game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(_ => 2));
        }
        else Board(game, game.Bob, "Ghostly Prison");
        IPlayerAgent bot = clientBot ? new BotPlayerAgent(payer, new BotConfig("Default")) : new HeuristicBotAgent();
        var proxy = SeatProxies.Over<CancelMana>(bot);
        ((CancelMana)proxy).Inner = bot;
        game.SetAgent(payer, proxy);
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().ContainSingle();
        TappedLands(payer).Should().Be(0);
        giant.IsTapped.Should().BeFalse();
        game.Bob.LifeTotal.Should().Be(blocking ? 0 : 20);
    }

    public class CancelMana : DispatchProxy
    {
        internal IPlayerAgent Inner = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args) =>
            method!.Name == nameof(IPlayerAgent.ChoosePaymentAsync)
                ? Task.FromResult(PaymentAnswer.Cancelled)
                : method.Invoke(Inner, args);
    }

    /// <summary>CR 508.1f, 508.1i. An attacking Elf cannot also leave an Island free for the instant.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ACreatureTappingToAttack_DoesNotAlsoCountAsSpareMana(bool clientBot)
    {
        using var game = Seated(clientBot);
        Board(game, game.Alice, "Llanowar Elves", "Island", "Island");
        Board(game, game.Bob, "Propaganda");
        game.Place(game.Alice, "Dispel", ZoneType.Hand);
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        attacks.Should().BeEmpty();
        TappedLands(game.Alice).Should().Be(0);
    }

    /// <summary>CR 509.1d — no playable card asks a cost to block yet, so the engine's own mechanism is registered.</summary>
    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABlockTax_IsPaidWhenTheBlockSavesTheBot(bool clientBot)
    {
        using var game = Seated(clientBot);
        AttackIntoBlocker(game);
        Board(game, game.Bob, "Hill Giant", "Wastes", "Wastes");
        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(_ => 2));
        game.Bob.LoseLife(game.Bob.LifeTotal - 2);
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        reversals.Should().BeEmpty();
        TappedLands(game.Bob).Should().Be(2);
        game.Bob.LifeTotal.Should().Be(2, "the Giant blocked");
    }

    [Theory]
    [MemberData(nameof(Bots))]
    public async Task ABlockTaxItCannotPay_DeclaresNoBlock(bool clientBot)
    {
        using var game = Seated(clientBot);
        AttackIntoBlocker(game);
        Board(game, game.Bob, "Hill Giant", "Wastes");
        game.Services.AttackRestrictions.Register(BlockCost.PerBlocker(_ => 2));
        var reversals = game.Record<DeclarationReversedEvent>();

        await game.RunTurnAsync(game.Alice);

        game.Bob.LifeTotal.Should().Be(18);
        TappedLands(game.Bob).Should().Be(0);
        reversals.Should().BeEmpty();
    }
}

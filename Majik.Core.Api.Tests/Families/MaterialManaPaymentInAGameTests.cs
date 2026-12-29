using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MaterialManaPaymentInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task RemovingBelloStopsTheSunFromPayingTheNextSacrifice(int seats, bool named)
    {
        using var game = Table(seats);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var bello = game.Place(game.Alice, "Bello, Bard of the Brambles");
        var sun = (Permanent)game.Place(game.Alice, "Caged Sun");
        Assert.True(CurrentCharacteristics.HasType(sun, CardType.Creature));

        await Cast(game, "{R}{R}", Sacrifice(altar, 3, sun), Sacrifice(altar, 3, bello), named);

        Assert.Equal(ZoneType.Graveyard, sun.Zone);
        Assert.Equal(ZoneType.Graveyard, bello.Zone);
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(4, false, true)]
    [InlineData(2, true, false)]
    [InlineData(4, true, true)]
    public async Task ASecondSacrificeReadsWhoControlsTheCreatureAfterTheKeeperLeaves(int seats, bool returns, bool named)
    {
        using var game = Table(seats);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var tower = (Permanent)game.Place(game.Alice, "Phyrexian Tower");
        var keeper = game.Place(game.Alice, "Hill Giant");
        var creature = (Permanent)game.Place(returns ? game.Alice : game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(creature, returns ? game.Bob : game.Alice, keeper));
        Assert.Same(returns ? game.Bob : game.Alice, creature.Controller);

        var first = returns ? keeper : creature;
        var second = returns ? creature : keeper;
        await Cast(game, "{R}{B}{B}", Sacrifice(altar, 3, first), Sacrifice(tower, 1, second), named,
            Sacrifice(altar, 3, second), Sacrifice(tower, 1, first));

        Assert.True(tower.IsTapped);
        Assert.Equal(ZoneType.Graveyard, keeper.Zone);
        Assert.Equal(ZoneType.Graveyard, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheDrumCanTapACreatureThatReturnsDuringPayment(int seats)
    {
        using var game = Table(seats);
        var tower = game.Place(game.Alice, "Phyrexian Tower");
        var drum = (Permanent)game.Place(game.Alice, "Springleaf Drum");
        var keeper = (Permanent)game.Place(game.Alice, "Hill Giant");
        keeper.Tap();
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(creature, game.Bob, keeper));
        Assert.Same(game.Bob, creature.Controller);

        await Cast(game, "{U}{B}{B}", Sacrifice(tower, 1, keeper), Sacrifice(drum, 1, creature), named: false);

        Assert.True(drum.IsTapped);
        Assert.True(creature.IsTapped);
        Assert.Same(game.Alice, creature.Controller);
        Assert.Equal(ZoneType.Graveyard, keeper.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSearchAgreesWithEverySacrificeOrderOnSeededControlBoards(int seats)
    {
        var random = new System.Random(359227232 + seats);
        for (var board = 0; board < 20; board++)
        {
            using var game = Table(seats);
            var altar = game.Place(game.Alice, "Phyrexian Altar");
            var keepers = Enumerable.Range(0, 2).Select(_ => game.Place(game.Alice, "Hill Giant")).ToArray();
            var guests = Enumerable.Range(0, 3).Select(_ => (Keeper: random.Next(keepers.Length), Returns: random.Next(2) == 0))
                .ToArray();
            foreach (var guest in guests)
            {
                var creature = (Permanent)game.Place(guest.Returns ? game.Alice : game.Bob, "Grizzly Bears");
                game.Services.Effects.Register(ControlEffects.GainWhileOnBattlefield(creature,
                    guest.Returns ? game.Bob : game.Alice, keepers[guest.Keeper]));
            }

            var needed = random.Next(2, 7);
            var cost = string.Concat(Enumerable.Repeat("{R}", needed));
            var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);
            var request = TestPayments.Request(game.Alice, cost, spell);
            var sources = Enumerable.Repeat(altar, needed).ToArray();
            var answer = request.AnswerFrom(sources);
            var payable = CanPay(needed, spent: 0);
            Assert.Equal(payable, request.Check(answer) is null);
            Assert.Equal(payable, TestPayments.CanPayCast(game.Alice, spell));
            if (payable)
            {
                game.Script(game.Alice).QueueMana(payment => payment.AnswerFrom(sources));
                Assert.True(await game.CastAsync(game.Alice, spell));
                Assert.True(game.Alice.ManaPool.IsEmpty);
            }

            bool CanPay(int left, int spent)
            {
                if (left == 0) return true;
                for (var i = 0; i < keepers.Length + guests.Length; i++)
                {
                    var bit = 1 << i;
                    if ((spent & bit) != 0) continue;
                    if (i >= keepers.Length)
                    {
                        var guest = guests[i - keepers.Length];
                        if (guest.Returns != ((spent & (1 << guest.Keeper)) != 0)) continue;
                    }
                    if (CanPay(left - 1, spent | bit)) return true;
                }
                return false;
            }
        }
    }

    private static TestGame Table(int seats)
    {
        var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice, turn: 2);
        return game;
    }

    private static ManaAbilityUse Sacrifice(ICard source, int line, ICard victim) =>
        ManaAbilityUse.Of(source, line) with { CostObjects = [victim] };

    private static async Task Cast(TestGame game, string cost, ManaAbilityUse first, ManaAbilityUse second, bool named,
        ManaAbilityUse? illegalFirst = null, ManaAbilityUse? illegalSecond = null)
    {
        var spell = game.Place(game.Alice, new Artifact("Payment fixture", cost), ZoneType.Hand);
        var request = TestPayments.Request(game.Alice, cost, spell);
        var wrong = request.PlanWith([illegalFirst ?? second, illegalSecond ?? first]);
        Assert.NotNull(request.Check(PaymentAnswer.Of(wrong)));
        var right = request.PlanWith([first, second]);
        Assert.Null(request.Check(PaymentAnswer.Of(right)));
        var sources = new[] { first.Source, second.Source }
            .Select(reference => game.Alice.Zones.Battlefield.CardsView.Single(card => ((Card)card).Ref == reference)).ToArray();
        var proposal = request.PlanFrom(sources);
        Assert.Null(request.Check(PaymentAnswer.Of(proposal)));
        Assert.Equal(first.CostObjects!.Concat(second.CostObjects!),
            proposal.Activations.SelectMany(step => step.CostObjects!));
        game.Script(game.Alice).QueueMana(payment => named
            ? PaymentAnswer.Of(payment.PlanWith([first, second])) : payment.AnswerFrom(sources));

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.True(game.Alice.ManaPool.IsEmpty);
    }
}

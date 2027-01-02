using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GiveGroupControlInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Bilbo's Burglaring", 1)]
    [Validates("Tempted by the Oriq", 1)]
    public async Task EachOpponentSuppliesTheirOwnOptionalTargetAndPrintedLimits(int seats)
    {
        foreach (var artifacts in new[] { true, false })
        {
            using var game = EnteredThisTurnInAGameTests.NewGame(seats);
            var foe = game.Players[^1];
            var target = Put(game, foe, artifacts ? "Mind Stone" : "Grizzly Bears");
            var wrongType = Put(game, foe, "Forest");
            var secondary = Put(game, game.Bob, artifacts ? "Ornithopter" : "Llanowar Elves");
            var high = Put(game, foe, "Craw Wurm");
            var own = Put(game, game.Alice, artifacts ? "Mind Stone" : "Grizzly Bears");
            var madeChoices = 0;
            game.SetTurn(game.Alice);
            game.Script(game.Alice).OtherTargets = request =>
            {
                Assert.Equal(0, request.MinTargets);
                Assert.Equal(1, request.MaxTargets);
                Assert.DoesNotContain(own, request.LegalCandidates);
                Assert.DoesNotContain(high, request.LegalCandidates);
                Assert.DoesNotContain(wrongType, request.LegalCandidates);
                if (!request.LegalCandidates.Contains(target)) return [];
                if (seats == 4) Assert.DoesNotContain(secondary, request.LegalCandidates);
                madeChoices++;
                return [target];
            };
            await Cast(game, artifacts ? "Bilbo's Burglaring" : "Tempted by the Oriq", artifacts ? "4UU" : "1UUU");

            Assert.Equal(1, madeChoices);
            Assert.Same(game.Alice, target.Controller);
            Assert.Same(game.Bob, secondary.Controller);
            Assert.Same(foe, wrongType.Controller);
            Assert.Same(foe, high.Controller);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Blatant Thievery", 1)]
    public async Task ARequiredTargetMustExistForEveryOpponentAndSurvivingPicksResolve(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var spell = game.Place(game.Alice, "Blatant Thievery", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "4UUU");
        Assert.False(await game.CastAsync(game.Alice, spell));
        var targets = game.Players.Skip(1).Select(seat => Put(game, seat, "Forest")).ToArray();
        foreach (var target in targets)
            game.Script(game.Alice).QueueTargetChoice(request =>
            {
                Assert.Equal(1, request.MinTargets);
                Assert.Same(target, Assert.Single(request.LegalCandidates));
                return [target];
            });
        Assert.True(await game.CastAsync(game.Alice, spell));
        if (seats > 2) targets[0].ChangeController(game.Players[^1]);
        await game.ResolveAsync();

        Assert.Same(seats > 2 ? game.Players[^1] : game.Alice, targets[0].Controller);
        Assert.All(targets.Skip(1), target => Assert.Same(game.Alice, target.Controller));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Mass Manipulation", 1)]
    public async Task ExactlyXCreaturesAndPlaneswalkersCanBeChosen(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var planeswalker = Put(game, foe, "Jace Beleren");
        var creature = Put(game, foe, "Craw Wurm");
        var unchanged = Put(game, foe, "Grizzly Bears");
        var artifact = Put(game, foe, "Mind Stone");
        game.SetTurn(game.Alice);
        game.Script(game.Alice).QueueX(2);
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Equal(2, request.MinTargets);
            Assert.Equal(2, request.MaxTargets);
            Assert.Contains(unchanged, request.LegalCandidates);
            Assert.DoesNotContain(artifact, request.LegalCandidates);
            return [creature, planeswalker];
        });
        await Cast(game, "Mass Manipulation", "4UUUU");

        Assert.Same(game.Alice, planeswalker.Controller);
        Assert.Same(game.Alice, creature.Controller);
        Assert.Same(foe, unchanged.Controller);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates("Subjugate the Hobbits", 1)]
    public async Task OnlyNoncommandersInThePrintedManaRangeChangeHands(int seats)
    {
        using var game = EnteredThisTurnInAGameTests.NewGame(seats);
        var foe = game.Players[^1];
        var commander = WitchsClinicInAGameTests.PutCommander(game, foe);
        var bear = Put(game, foe, "Grizzly Bears");
        var wolf = Put(game, foe, "Wyluli Wolf");
        var giant = Put(game, foe, "Hill Giant");
        var land = Put(game, foe, "Forest");
        game.SetTurn(game.Alice);
        await Cast(game, "Subjugate the Hobbits", "5UU");

        Assert.Same(game.Alice, bear.Controller);
        Assert.Same(game.Alice, wolf.Controller);
        Assert.Same(foe, commander.Controller);
        Assert.Same(foe, giant.Controller);
        Assert.Same(foe, land.Controller);
    }
}

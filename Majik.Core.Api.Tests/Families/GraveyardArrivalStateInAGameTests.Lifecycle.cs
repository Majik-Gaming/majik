using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GraveyardArrivalStateInAGameTests
{
    // CR 514.3a: state-based actions give players priority during this cleanup.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADeathInCleanupCanBeReturnedDuringThatCleanup(int seats)
    {
        using var game = Table(seats);
        var creature = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var reward = game.Place(game.Alice, "Faith's Reward", ZoneType.Hand);
        game.Services.Effects.Register(PtEffects.BecomesPt(creature, 0, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(creature, 1, 1));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Cleanup, _ =>
        {
            Assert.Equal(ZoneType.Graveyard, creature.Zone);
            game.AddMana(game.Alice, "3W");
            return new PriorityAction.CastSpell(reward, []);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Graveyard, reward.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnExtraTurnCountsOnlyItsOwnGraveyardArrivals(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var earlier = game.Place(game.Alice, "Grizzly Bears");
        var recent = game.Place(game.Alice, "Hill Giant");
        var reward = game.Place(game.Alice, "Faith's Reward", ZoneType.Hand);
        ScenarioKit.Leave(game, earlier);
        using (game.Game.EnterScope()) game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            ScenarioKit.Leave(game, recent);
            game.AddMana(game.Alice, "3W");
            return new PriorityAction.CastSpell(reward, []);
        });

        await game.PlayOnAsync(game.Alice, 1, 2);

        Assert.Equal(ZoneType.Graveyard, earlier.Zone);
        Assert.Equal(ZoneType.Battlefield, recent.Zone);
    }

    // CR 800.4a: cards belonging to a departing player leave the game before the spell resolves.
    [Theory]
    [InlineData("Second Sunrise", "1WW")]
    [InlineData("Thrilling Encore", "4B")]
    public async Task AConcedingPlayersCardCannotReturn(string spell, string mana)
    {
        using var game = Table(4);
        var staying = game.Place(game.Alice, "Grizzly Bears");
        var leaving = game.Place(game.Carol, "Hill Giant");
        ScenarioKit.Leave(game, staying);
        ScenarioKit.Leave(game, leaving);
        var moves = game.Record<CardMovedEvent>();
        await ScenarioKit.Cast(game, game.Alice, spell, mana);
        var concession = game.Game.ConcedeWhenNextChecked(game.Carol);

        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        Assert.Same(game.Carol, Assert.Single(game.Game.Departures).Player);
        Assert.Equal(ZoneType.Battlefield, staying.Zone);
        Assert.DoesNotContain(moves, move => move.ArrivedCard == leaving && move.ToZone == ZoneType.Battlefield);
    }

    // CR 702.26b, 702.26d: the phased-out creature leaves no arrival record and keeps its identity.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedCreatureIsAbsentFromTheGraveyardReturn(int seats)
    {
        using var game = Table(seats);
        var phased = (Permanent)game.Place(game.Alice, "Hill Giant");
        var present = game.Place(game.Alice, "Grizzly Bears");
        var original = phased.Ref;
        game.Script(game.Alice).QueueTargets([phased]);
        await ScenarioKit.Cast(game, game.Alice, "U.S.S. Defiant, Mirror Migrant", "2");
        await game.ResolveAsync();
        Assert.True(phased.IsPhasedOut);
        var moved = game.Record<CardMovedEvent>();

        await ScenarioKit.Cast(game, game.Alice, "Wrath of God", "2WW");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, present.Zone);
        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, present.Zone);
        Assert.True(phased.IsPhasedOut);
        await game.RunTurnAsync(game.Alice);
        Assert.True(phased.IsPresentOnBattlefield);
        Assert.Equal(original, phased.Ref);
        Assert.DoesNotContain(moved, move => move.ArrivedCard == phased);
    }

    // CR 903.9a: a commander can die and then leave the graveyard before the return spell resolves.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task OnlyACommanderStillInTheGraveyardCanReturn(int seats, bool sendToCommand)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library, Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null,
            format: GameFormat.Commander, dave: seats == 4 ? seat : null);
        var commander = game.Enter(game.Alice, Assert.Single(game.CommandersOf(game.Alice)));
        game.Script(game.Alice).QueueYesNo(sendToCommand);

        await ScenarioKit.Cast(game, game.Bob, "Doom Blade", "1B", commander);
        await game.ResolveAsync();
        Assert.Equal(sendToCommand ? ZoneType.Command : ZoneType.Graveyard, commander.Zone);

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        Assert.Equal(sendToCommand ? ZoneType.Command : ZoneType.Battlefield, commander.Zone);
    }

    [Fact]
    public async Task SecondSunriseMakesEntryChoicesInTurnOrderBeforeTheGroupEnters()
    {
        using var game = Table(4);
        game.SetTurn(game.Carol);
        var aliceCopy = game.Place(game.Alice, "Ezri Dax, Newly Joined");
        var aliceBody = game.Place(game.Alice, "Grizzly Bears");
        var carolCopy = game.Place(game.Carol, "Ezri Dax, Newly Joined");
        var carolBody = game.Place(game.Carol, "Hill Giant");
        var aura = game.Place(game.Bob, "Pacifism");
        var last = game.Players[^1];
        var clone = game.Place(last, "Clone");
        foreach (var card in new[] { aliceCopy, aliceBody, carolCopy, carolBody, aura, clone })
            ScenarioKit.Leave(game, card);

        var choices = new List<Guid>();
        game.Script(game.Alice).QueueFromPile(options =>
        {
            Assert.Contains(aliceBody, options);
            choices.Add(game.Alice.Id);
            return aliceBody;
        });
        game.Script(game.Carol).QueueFromPile(options =>
        {
            Assert.Contains(carolBody, options);
            choices.Add(game.Carol.Id);
            return carolBody;
        });
        game.Script(last).QueueFromPile(_ => throw new InvalidOperationException("Clone has no battlefield choices"));

        await ScenarioKit.Cast(game, game.Alice, "Second Sunrise", "1WW");
        await game.ResolveAsync();

        Assert.Equal(new[] { game.Carol.Id, game.Alice.Id }, choices);
        Assert.Equal(2, ((Permanent)aliceCopy).GetEffectivePower());
        Assert.Equal(3, ((Permanent)carolCopy).GetEffectivePower());
        Assert.Equal(ZoneType.Battlefield, aliceBody.Zone);
        Assert.Equal(ZoneType.Battlefield, carolBody.Zone);
        Assert.Equal(ZoneType.Graveyard, aura.Zone);
        Assert.Equal(ZoneType.Graveyard, clone.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APrintedBodyCanDeclineAWeakerBattlefieldCopy(bool clientBot)
    {
        using var game = Table(2);
        game.SetAgent(game.Alice, Bot(game.Alice, clientBot));
        game.Place(game.Alice, "Ornithopter");
        const string fixture = "Fixture copyist";
        var definition = CardDefinition.Creature(fixture, "3U", 3, 3)
            .WithAbility(new EntersAsCopyDef(fixture, ZoneType.Battlefield, CopyFrom.You, Seq.Of(new CopyKind(CardType.Creature))));
        var copyist = (Permanent)game.Place(game.Alice, DefinitionBuild.Build(definition.Build(), game.Alice), ZoneType.Hand);

        game.AddMana(game.Alice, "3U");
        Assert.True(await game.CastAsync(game.Alice, copyist));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, copyist.Zone);
        Assert.Equal(3, copyist.GetEffectivePower());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsValueTheSizeExceptionWhenChoosingABattlefieldCopy(bool clientBot)
    {
        using var game = Table(2);
        game.SetAgent(game.Alice, Bot(game.Alice, clientBot));
        game.Place(game.Alice, "Ornithopter");

        var giant = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Quicksilver Gargantuan", "5UU");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, giant.Zone);
        Assert.Equal(7, giant.GetEffectivePower());
        Assert.True(giant.HasEffectiveKeyword("Flying"));
    }

    // CR 604.3: "*" is a size, and what the copier has itself counts as much as what the copy would have.
    [Theory]
    [InlineData("Ezri Dax, Newly Joined", "Tarmogoyf", "Tarmogoyf", 5)]
    [InlineData("Voq, Torchbearer", "Tarmogoyf", "Tarmogoyf", 5)]
    [InlineData("Voq, Torchbearer", "Llanowar Elves", "Voq, Torchbearer", 4)]
    [InlineData("Malleable Impostor", "Llanowar Elves", "Malleable Impostor", 1)]
    [InlineData("Malleable Impostor", "Craw Wurm", "Craw Wurm", 6)]
    public async Task BothBotsWeighACopyAgainstTheCopiersOwnBody(string copier, string offered, string kept, int power)
    {
        foreach (var clientBot in new[] { false, true })
        {
            using var game = Table(2);
            var other = game.Place(copier == "Malleable Impostor" ? game.Bob : game.Alice, offered);
            if (copier != "Malleable Impostor") ScenarioKit.Leave(game, other);
            foreach (var name in new[] { "Plains", "Lightning Bolt", "Mind Stone", "Glorious Anthem", "Divination" })
                game.Place(game.Bob, name, ZoneType.Graveyard);
            game.SetAgent(game.Alice, Bot(game.Alice, clientBot));

            var entered = (Permanent)await game.EnterAsync(game.Alice, copier);
            await game.ResolveAsync();

            var expected = copier.StartsWith("Ezri", StringComparison.Ordinal) ? copier : kept;
            Assert.Equal(expected, game.Services.Effects.Compute(entered).Name);
            Assert.Equal(power, entered.GetEffectivePower());
        }
    }
}

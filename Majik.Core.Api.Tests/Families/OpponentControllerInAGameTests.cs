using System.Collections.Immutable;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("The rows compare controller scope in two-seat, free-for-all, and team games.")]
public sealed class OpponentControllerInAGameTests
{
    [Theory]
    [InlineData("Blazing Volley", 2, false)]
    [InlineData("Blazing Volley", 4, false)]
    [InlineData("Blazing Volley", 4, true)]
    [InlineData("Fulminous Forte", 2, false)]
    [InlineData("Fulminous Forte", 4, false)]
    [InlineData("Fulminous Forte", 4, true)]
    public async Task SweepDamageUsesTheControllerAtResolution(string spell, int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var secondSeat = Put(game, game.Bob, "Grizzly Bears");
        var stolen = Put(game, game.Alice, "Grizzly Bears");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Grizzly Bears")).ToArray();
        var damage = game.Record<DamageDealtEvent>();

        if (spell == "Fulminous Forte") game.Script(game.Alice).QueueMode(0);
        await Cast(game, spell);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        await game.ResolveAsync();

        var expected = teams ? otherSeats : [secondSeat, stolen, .. otherSeats];
        Assert.Equal(expected.Length, damage.Count);
        Assert.All(expected, permanent => Assert.Equal(1, Assert.Single(damage, hit => hit.TargetCard == permanent).Amount));
    }

    [Theory]
    [InlineData("Ruinous Ultimatum", 2, false, true)]
    [InlineData("Ruinous Ultimatum", 4, false, true)]
    [InlineData("Ruinous Ultimatum", 4, true, false)]
    [InlineData("Plague Wind", 2, false, true)]
    [InlineData("Plague Wind", 4, false, true)]
    [InlineData("Plague Wind", 4, true, true)]
    public async Task SweepRemovalDistinguishesOpponentsAndPermanentsYouDoNotControl(
        string spell, int seats, bool teams, bool includesSecondSeat)
    {
        using var game = Table(seats, teams);
        var secondSeat = Put(game, game.Bob, "Grizzly Bears");
        var stolen = Put(game, game.Alice, "Grizzly Bears");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Grizzly Bears")).ToArray();

        await Cast(game, spell);
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        await game.ResolveAsync();

        var expected = includesSecondSeat ? ZoneType.Graveyard : ZoneType.Battlefield;
        Assert.Equal(expected, secondSeat.Zone);
        Assert.Equal(expected, stolen.Zone);
        Assert.All(otherSeats, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task StaticBonusUsesTheCurrentController(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        await Cast(game, "Elesh Norn, Grand Cenobite");
        await game.ResolveAsync();
        var secondSeat = Put(game, game.Bob, "Hill Giant");
        var stolen = Put(game, game.Alice, "Hill Giant");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Hill Giant")).ToArray();

        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        Assert.Equal(teams ? 3 : 1, secondSeat.GetEffectiveToughness());
        Assert.Equal(teams ? 3 : 1, stolen.GetEffectiveToughness());
        Assert.All(otherSeats, creature => Assert.Equal(1, creature.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ChosenTypeBonusFollowsTheControllerOfAStolenPermanent(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var stolen = Put(game, game.Alice, "Grizzly Bears");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Grizzly Bears")).ToArray();
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        game.Script(game.Alice).QueueChoice(options => [options.Single(option => option.ToString() == "Bear")]);
        await game.EnterAsync(game.Alice, "Plague Engineer");
        await game.ResolveAsync();

        Assert.Equal(teams ? 2 : 1, stolen.GetEffectiveToughness());
        Assert.All(otherSeats, creature => Assert.Equal(1, creature.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task LegacySweepDebuffUsesTheSameOpposingControllerTerm(int seats, bool teams)
    {
        // The card's spell route is built, and its incomplete record keeps it out of strict admission.
        using var game = Table(seats, teams, playersGame: false);
        var stolen = Put(game, game.Alice, "Hill Giant");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Hill Giant")).ToArray();

        await Cast(game, "Hampering Snare");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        await game.ResolveAsync();

        Assert.Equal(teams ? 3 : 1, stolen.GetEffectivePower());
        Assert.All(otherSeats, creature => Assert.Equal(1, creature.GetEffectivePower()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TokenFightsUseTheControllerAtResolution(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var secondSeat = Put(game, game.Bob, "Hill Giant");
        var stolen = Put(game, game.Alice, "Hill Giant");
        var otherSeats = game.Players.Skip(2).Select(player => Put(game, player, "Hill Giant")).ToArray();

        await Cast(game, "Ezuri's Predation");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        await game.ResolveAsync();

        var expected = teams ? ZoneType.Battlefield : ZoneType.Graveyard;
        Assert.Equal(expected, secondSeat.Zone);
        Assert.Equal(expected, stolen.Zone);
        Assert.All(otherSeats, creature => Assert.Equal(ZoneType.Graveyard, creature.Zone));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BlockDeclarationUsesTheCurrentController(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        Put(game, game.Alice, "Spitting Dilophosaurus");
        var blocker = Put(game, game.Alice, "Hill Giant");
        blocker.Counters.Add(CounterType.MinusOneMinusOne, 1);
        game.Services.Effects.Register(ControlEffects.Gain(blocker, game.Bob));
        var attacking = teams ? game.Carol : game.Alice;
        var attacker = Put(game, attacking, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.SetTurn(attacking, StepStateType.PreCombatMain);

        Assert.Equal(teams, BlockingPairInAGameTests.Allowed(game, attacker, blocker));
        if (teams)
        {
            var opposingBlocker = Put(game, game.Carol, "Hill Giant");
            opposingBlocker.Counters.Add(CounterType.MinusOneMinusOne, 1);
            Assert.False(BlockingPairInAGameTests.Allowed(game, Put(game, game.Alice, "Grizzly Bears"), opposingBlocker));
        }

        var life = game.Bob.LifeTotal;
        game.Script(attacking).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        if (teams) game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, attacker)]));
        await game.RunTurnAsync(attacking);

        Assert.Equal(teams ? life : life - 2, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task OpponentTargetsAreRecheckedAfterAControlChange(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var secondSeat = Put(game, game.Bob, "Grizzly Bears");
        var opposingSeat = teams ? game.Carol : game.Bob;
        var stolen = Put(game, opposingSeat, "Hill Giant");
        var spell = game.Place(game.Alice, "Stern Dismissal", ZoneType.Hand);
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = request => { offered = request.LegalCandidates; return [stolen]; };
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, spell));

        Assert.Contains(stolen, offered);
        Assert.Equal(!teams, offered.Contains(secondSeat));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, teams ? game.Bob : game.Alice));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, stolen.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task DifferentControllerTargetsIncludeTeammates(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var mine = Put(game, game.Alice, "Hill Giant");
        var stolen = Put(game, game.Alice, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        var spell = game.Place(game.Alice, "Prey Upon", ZoneType.Hand);
        game.AddMana(game.Alice, "G");
        game.SetTurn(game.Alice);

        Assert.True(await game.CastAsync(game.Alice, spell, mine, stolen));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, stolen.Zone);
        Assert.Equal(2, mine.MarkedDamage);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task HexproofDependsOnTheTargetsCurrentController(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var stolen = Put(game, game.Alice, "Slippery Bogle");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = request =>
        {
            offered = request.LegalCandidates;
            return [teams ? stolen : game.Bob];
        };

        await Cast(game, "Lightning Bolt");
        await game.ResolveAsync();

        Assert.Equal(teams, offered.Contains(stolen));
        Assert.Equal(teams ? ZoneType.Graveyard : ZoneType.Battlefield, stolen.Zone);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ExertTargetsOnlyCreaturesTheOpposingSideControls(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var vizier = Put(game, game.Alice, "Vizier of the True");
        var stolen = Put(game, game.Alice, "Hill Giant");
        var opposingSeat = teams ? game.Carol : game.Bob;
        var opposing = Put(game, opposingSeat, "Grizzly Bears");
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Bob));
        IReadOnlyList<object> offered = [];
        game.Script(game.Alice).OtherTargets = request => { offered = request.LegalCandidates; return [opposing]; };
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(vizier, opposingSeat)]));

        await game.RunTurnAsync(game.Alice, turn: 2);

        Assert.Contains(opposing, offered);
        Assert.Equal(!teams, offered.Contains(stolen));
        Assert.True(opposing.IsTapped);
        Assert.False(stolen.IsTapped);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ATriggerAndItsCopyBothDealDamageOnlyToOpponents(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var original = Put(game, game.Alice, "Impact Tremors");
        game.Script(game.Alice).QueueFromPile(original);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Copy Enchantment");
        Assert.Equal(original.Name, copy.GetEffectiveName());
        await game.EnterAsync(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();

        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(teams ? 20 : 18, game.Bob.LifeTotal);
        Assert.All(game.Players.Skip(2), player => Assert.Equal(18, player.LifeTotal));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SpectacleChecksWhoseLifeTheEarlierSpellTook(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        var skewer = game.Place(game.Alice, "Skewer the Critics", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "RRR");
        await Bolt(game.Bob);

        var spectacle = PrintedCastCosts.Spectacle(skewer, game.Alice, game.Players);
        Assert.NotNull(spectacle);
        Assert.Equal(!teams, spectacle.CanCastFor(skewer, game.Alice));
        Assert.Equal(!teams, SpectacleOffers().Any());
        if (teams)
        {
            var proposed = new SpectacleAlternativeCost(spectacle.AlternativeManaCost, [game.Bob]);
            Assert.False(await game.ActAsync(game.Alice,
                new PriorityAction.CastSpell(skewer, [], AlternativeCost: proposed)));
            await Bolt(game.Carol);
        }

        var opposingSeat = teams ? game.Carol : game.Bob;
        game.Script(game.Alice).QueueTargets([opposingSeat]);
        Assert.True(await game.ActAsync(game.Alice, Assert.Single(SpectacleOffers())));
        await game.ResolveAsync();
        Assert.Equal(14, opposingSeat.LifeTotal);

        IEnumerable<PriorityAction.CastSpell> SpectacleOffers() =>
            OfferedPriorityActions.For(game.Context(game.Alice)).OfType<PriorityAction.CastSpell>()
                .Where(cast => cast.Card == skewer && cast.AlternativeCost is SpectacleAlternativeCost);

        async Task Bolt(Player target)
        {
            var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
            Assert.True(await game.CastAsync(game.Alice, bolt, target));
            await game.ResolveAsync();
        }
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task StaticActivationRestrictionTracksWhoControlsTheArtifact(int seats, bool teams)
    {
        using var game = Table(seats, teams);
        Put(game, game.Alice, "Karn, the Great Creator");
        var artifact = Put(game, game.Alice, "Sol Ring");
        game.Services.Effects.Register(ControlEffects.Gain(artifact, game.Bob));
        Assert.Equal(teams, await TryTapForMana(game.Bob, artifact));
        foreach (var opponent in game.Players.Skip(2))
            Assert.False(await TryTapForMana(opponent, Put(game, opponent, "Sol Ring")));

        Task<bool> TryTapForMana(Player player, Permanent source)
        {
            game.SetTurn(player);
            return game.ActAsync(player, new PriorityAction.ActivateManaAbility(source,
                Assert.Single(source.Abilities.OfType<IManaAbility>())));
        }
    }

    private static TestGame Table(int seats, bool teams, bool playersGame = true)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        var extra = seats == 4 ? seat : null;
        return new(seat, seat, extra, dave: extra, playersGame: playersGame,
            seatTeams: teams ? ImmutableDictionary<int, int>.Empty.Add(0, 0).Add(1, 0).Add(2, 1).Add(3, 1) : null);
    }

    private static Permanent Put(TestGame game, Player owner, string name) => (Permanent)game.Place(owner, name);

    private static async Task Cast(TestGame game, string name)
    {
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, SpellLines.Mana(spell.ManaCost!));
        game.SetTurn(game.Alice);
        Assert.True(await game.CastAsync(game.Alice, spell), CardImplementation.RefusalOf(spell)?.Reason);
    }
}

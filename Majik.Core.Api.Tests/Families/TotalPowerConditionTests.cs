using Majik.Core.Abilities;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Commands;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Creatures you control have total power 8 or greater" as the condition of "Activate only if ..." (CR 602.5b, 109.5, 208.1,
/// 107.1b; #6545 step 2): the powers of the creatures the activating player controls, through the layers, added up, as the
/// ability is offered, activated or paid for. A negative power takes from the sum, an opponent's creature adds nothing, and a
/// permanent that is no creature has no power to add.
/// </summary>
public sealed class TotalPowerConditionTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const string Eight = "if creatures you control have total power 8 or greater";
    private const string Pump = "{1}: Creatures you control get +7/+7 until end of turn.";

    [Fact]
    public async Task IsOfferedOnlyWhileThePowersAddUpToTheThreshold()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Eight));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "3");
        Assert.False(Offered(game, game.Alice, ability));
        await Refused(game, game.Alice, ability);

        // 4 + 3 is 7: no creature has power 8, and no one needs to.
        CountersService.Add(source, CounterType.PlusOnePlusOne, 2);
        Assert.False(Offered(game, game.Alice, ability));
        await Refused(game, game.Alice, ability);

        // 4 + 4 is 8.
        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        Assert.True(Offered(game, game.Alice, ability));
        CountersService.Remove(giant, CounterType.PlusOnePlusOne);
        Assert.False(Offered(game, game.Alice, ability));
        CountersService.Add(giant, CounterType.PlusOnePlusOne, 1);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal(11, source.GetEffectivePower());
    }

    [Fact]
    public void ANegativePowerTakesFromTheTotal_CR107_1b()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        var weak = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "1");
        // 2 + 3 + 3 + 3 is 11.
        Assert.True(Offered(game, game.Alice, ability));
        Assert.Equal(3, giant.GetEffectivePower());
        // A power of -1 makes 7. Counted as zero it would make 8 and offer the ability.
        weak.ActiveEffects!.Register(PtEffects.PumpUntilEndOfTurn(weak, -4, 0));
        Assert.Equal(-1, weak.GetEffectivePower());
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void OnlyTheCreaturesOfThePlayerWhoWouldActivateAreAdded()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var line = Line(Eight);
        var alices = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, line);
        var carols = Install((Permanent)game.Place(game.Carol, "Grizzly Bears"), game.Carol, line);
        foreach (var seat in game.Players) game.AddMana(seat, "2");
        // Alice has 2 + 3, Carol 2 + 3 + 3 and Bob a great deal, and no one counts the others'.
        game.Place(game.Alice, "Hill Giant");
        game.Place(game.Carol, "Hill Giant");
        game.Place(game.Carol, "Hill Giant");
        var bobs = new[] { game.Place(game.Bob, "Hill Giant"), game.Place(game.Bob, "Hill Giant"), game.Place(game.Bob, "Hill Giant") };
        foreach (var active in game.Players)
        {
            game.SetTurn(active);
            Assert.False(Offered(game, game.Alice, alices));
            Assert.True(Offered(game, game.Carol, carols));
        }

        Assert.NotEmpty(bobs);
    }

    [Fact]
    public void ACreatureThatChangesControllerChangesWhoseTotalItIsIn_CR109_5()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        game.Place(game.Alice, "Hill Giant");
        var stolen = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, "1");
        // 2 + 3 is 5 and the opponent's 3 does not count: with it the total would be 8.
        Assert.False(Offered(game, game.Alice, ability));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Alice));
        Assert.Same(game.Alice, stolen.Controller);
        Assert.True(Offered(game, game.Alice, ability));
        game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void ALayerEffectCountsWhileItLasts_CR613_4()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "1");
        Assert.False(Offered(game, game.Alice, ability));
        var anthem = (Permanent)game.Place(game.Alice, "Glorious Anthem");
        game.Services.Effects.Register(PtEffects.Lord(anthem, (CardSubtype?)null));
        // 3 + 3 + 4 is 10.
        Assert.True(Offered(game, game.Alice, ability));
        game.Leave(anthem, ZoneType.Graveyard);
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void ACreatureThatIsNoLongerOneAddsNoPower_CR208_3()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "1");
        // 2 + 3 + 3 is 8.
        Assert.True(Offered(game, game.Alice, ability));
        game.Services.Effects.Register(TypeEffects.NotACreature(giant));
        Assert.False(giant.IsEffectivelyCreature());
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public async Task AVehicleHasNoPowerToAddUntilItIsACreature_CR208_3()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var ability = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        var vehicle = (Permanent)game.Place(game.Alice, "Skysovereign, Consul Flagship");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, "1");
        // 2 + 3 is 5; the Vehicle's printed 6 is no power while it is no creature (CR 301.7).
        Assert.False(Offered(game, game.Alice, ability));
        var crew = vehicle.Abilities.OfType<ActivatedAbility>().First(a => a.Label?.StartsWith("Crew ", StringComparison.Ordinal) == true);
        Assert.True(await game.ActivateAsync(game.Alice, crew));
        await game.ResolveAsync();
        Assert.True(Offered(game, game.Alice, ability));
    }

    [Fact]
    public async Task TheSumIsNotAskedAgainOnceTheAbilityIsOnTheStack_CR602_5b()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var ability = Install(source, game.Alice, Line(Eight));
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(source, CounterType.PlusOnePlusOne, 3);
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        game.Leave(giant, ZoneType.Graveyard);
        Assert.Equal(5, source.GetEffectivePower());
        await game.ResolveAsync();
        Assert.Equal(12, source.GetEffectivePower());
    }

    [Fact]
    public async Task TheCreatureSacrificedAsTheCostIsInTheSumThatMadeItLegal_CR602_2b()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(source, CounterType.PlusOnePlusOne, 2);
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        CountersService.Add(ally, CounterType.PlusOnePlusOne, 1);
        var ability = Install(source, game.Alice, Line(Eight, "Sacrifice this creature" + Pump[3..]));
        // 5 + 4 is 9; without the source it is 4.
        Assert.True(Offered(game, game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        await game.ResolveAsync();
        Assert.Equal(11, ally.GetEffectivePower());
    }

    [Fact]
    public void ACopyAddsUpItsOwnControllersCreatures_CR707_2()
    {
        using var scene = new Scene(3);
        var game = scene.Game;
        const string name = "Copy Probe";
        var frame = Read(Line(Eight), name);
        var definition = CardDefinition.Creature(name, "{1}{G}", 2, 2).WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
        var ability = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        foreach (var _ in Enumerable.Range(0, 2)) game.Place(game.Carol, "Hill Giant");
        game.AddMana(game.Alice, "1");
        game.AddMana(game.Carol, "1");
        Assert.False(Offered(game, game.Alice, ability));
        // The copy is Carol's: 2 + 3 + 3 is 8 for her, and nothing of Alice's counts for her.
        var copy = TokenFactory.CreateCopies(source, game.Carol, 1, game.Services.Zones).Single();
        var copied = Assert.Single(copy.EffectiveAbilities.OfType<ActivatedAbility>());
        Assert.True(Offered(game, game.Carol, copied));
        Assert.False(Offered(game, game.Alice, ability));
    }

    [Fact]
    public void AForkAsksItsOwnBoard()
    {
        using var scene = new Scene();
        var game = scene.Game;
        var source = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        Install(source, game.Alice, Line(Eight));
        game.AddMana(game.Alice, "1");
        var fork = SandboxGame.From(game.Players, new GameRandom(6545), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Context().TurnState, game.Services.Cards);
        var alice = fork.State.Players[0];
        var copied = Assert.Single(fork.State.CardMap[source.InstanceId].Abilities.OfType<ActivatedAbility>());
        using (fork.Driver.Open())
        {
            Assert.False(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
            CountersService.Add((Permanent)fork.State.CardMap[giant.InstanceId], CounterType.PlusOnePlusOne, 3);
            Assert.True(ActivationLegality.Check(copied, alice, fork.Driver.ContextFor(alice)).IsValid);
        }

        // The game the fork came from is untouched.
        Assert.Equal(3, giant.GetEffectivePower());
        Assert.False(Offered(game, game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSumAllocatesOnlyTheScopeOfTheCondition(bool scale)
    {
        using var scene = new Scene();
        var game = scene.Game;
        var plain = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Pump);
        var conditioned = Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line(Eight));
        var many = new List<ActivatedAbility>();
        if (scale)
        {
            // 40 creatures and 30 abilities that ask for them all: the sum never stops early.
            for (var i = 0; i < 40; i++) game.Place(game.Alice, "Grizzly Bears");
            for (var i = 0; i < 30; i++) many.Add(Install((Permanent)game.Place(game.Alice, "Grizzly Bears"), game.Alice, Line("if creatures you control have total power 999 or greater")));
        }

        game.AddMana(game.Alice, "1");
        var ctx = game.Context(game.Alice);
        const int checks = 1024;
        long Measure(IReadOnlyList<ActivatedAbility> abilities) => AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < checks; i++)
                for (var at = 0; at < abilities.Count; at++) _ = abilities[at].CanActivateNow(game.Alice, ctx);
        }) / (checks * abilities.Count);

        var without = Measure([plain]);
        var with = Measure(scale ? many : [conditioned]);
        output.WriteLine($"{(scale ? "30 on 70 creatures" : "one on 3")}: {without} bytes/check without a condition, {with} with the sum.");
        Assert.Equal(0, without);
        Assert.InRange(with, 0, 32);
    }

    [Theory]
    [InlineData(Eight)]
    [InlineData(Eight + " and only as a sorcery")]
    [InlineData("once each turn and only " + Eight)]
    [InlineData("if creatures you control have total power 10 or greater")]
    public void TheWordsComeBackAsTheyWerePrinted(string rider)
    {
        var line = "Formidable — " + Line(rider);
        var frame = Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line,
            new CardEntity { Name = "Probe", TypeLine = "Creature" }, out var session));
        Assert.IsType<ConditionDef.CreaturesYouControlTotalPower>(frame.Timing.If);
        Assert.Equal("Formidable", frame.FlavorWord);
        Assert.Equal(line, session.Render(NodeKind.Ability, frame));
    }

    [Theory]
    [InlineData("if creatures you control have total power 0 or greater")]
    [InlineData("if creatures you control have total power 08 or greater")]
    [InlineData("if creatures you control have total power 8 or less")]
    [InlineData("if creatures you control have total power 8")]
    [InlineData("if creatures you control have total toughness 8 or greater")]
    [InlineData("if attacking creatures you control have total power 8 or greater")]
    [InlineData("if creatures you control have a total power of 8 or greater")]
    [InlineData("if creatures your opponents control have total power 8 or greater")]
    [InlineData("if creatures you control have total power 8 or greater and only if you control a Swamp")]
    public void AnotherSumOrAnotherThresholdStaysUnread(string rider) =>
        Assert.Null(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(Line(rider), new CardEntity { Name = "Probe", TypeLine = "Creature" }, out _));

    [Fact]
    public void ATotalBelowOneIsNoCondition()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ConditionDef.CreaturesYouControlTotalPower(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Majik.Core.Targeting.ObjectFilter.YouControlTotalPower(0));
    }

    private static string Line(string rider, string activation = Pump) => $"{activation} Activate only {rider}.";

    private static ActivatedAbilityDef Read(string line, string name) =>
        Assert.IsType<ActivatedAbilityDef>(Grammar.Engine.ReadAbilitySyntax<ActivatedAbilityDef>(line,
            new CardEntity { Name = name, TypeLine = "Creature" }, out _));

    private static ActivatedAbility Install(Permanent source, Player controller, string line)
    {
        var ability = Read(line, source.Name).Bind(source, controller, line);
        source.AddAbility(ability);
        return ability;
    }

    /// <summary>Whether the ability is offered to the seat, and the same on both routes: the check the engine judges a command
    /// by and the list a person or the bot is offered from.</summary>
    private static bool Offered(TestGame game, Player seat, ActivatedAbility ability)
    {
        var ctx = game.Context(seat);
        var valid = ActivationLegality.Check(ability, seat, ctx).IsValid;
        var legal = PriorityLegalActions.Build(ctx, game.Services.Effects);
        Assert.Equal(valid, legal.ActivatableAbilities.Any(item => item.AbilityId == ability.Id));
        return valid;
    }

    private static async Task Refused(TestGame game, Player player, ActivatedAbility ability)
    {
        var mana = player.ManaPool.Total;
        var stack = game.Services.Stack.GetAll().ToArray();
        Assert.False(await game.ActivateAsync(player, ability));
        Assert.Equal(mana, player.ManaPool.Total);
        Assert.Equal(stack, game.Services.Stack.GetAll().ToArray());
    }
}

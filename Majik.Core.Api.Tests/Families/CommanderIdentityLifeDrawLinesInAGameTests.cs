using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 602.2b, 903.4. The land's activator pays mana, taps and pays life for the combined
/// commander identity before anyone draws. A colorless identity costs no life, and an undefined one
/// prevents activation. The activation stays with its controller after control of the land changes.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(CommanderIdentityLifeDrawFamily))]
[PlaysFamily(CommanderIdentityLifeDrawFamily.FamilyName)]
public sealed class CommanderIdentityLifeDrawLinesInAGameTests
{
    private const string WarRoom = "War Room";
    private const string Colorless = "Kozilek, the Great Distortion";
    private const string ThreeColors = "Tasigur, the Golden Fang";
    private static readonly string[] Deck = ["Forest", "Island"];
    private static readonly string[] Partners = ["Thrasios, Triton Hero", "Tymna the Weaver"];
    private static readonly string[] OverlappingPartners = ["Tymna the Weaver", "Sidar Kondo of Jamuraa"];
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    public static TheoryData<string> Cards() => FamilyRegistry.Reader<CommanderIdentityLifeDrawFamily>().Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task ThePrintedCostsArePaidBeforeTheDraw(string name)
    {
        using var game = Commander([ThreeColors]);
        var land = (Permanent)game.Place(game.Alice, name);
        var top = game.Alice.Zones.Library.GetCards().First();
        await Pay(game, game.Alice, land, 3);

        game.Services.Stack.Count.Should().Be(1);
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        await game.ResolveAsync();

        game.Alice.Zones.Hand.GetCards().Should().Equal(top);
        game.Bob.Zones.Hand.GetCards().Should().BeEmpty();
        game.Bob.LifeTotal.Should().Be(40);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AColorlessCommanderCanDrawEvenIfLifeCannotChange(bool hasCommander)
    {
        using var game = hasCommander ? Commander([Colorless]) : new TestGame(alice: new(Deck: Deck));
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        ProhibitLosingLife(game);

        if (hasCommander)
        {
            await Pay(game, game.Alice, land, 0);
            await game.ResolveAsync();
            game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        }
        else
            await Refused(game, land);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerWhoCannotPayTheLifePaysNothing(bool lifeProtected)
    {
        using var game = Commander([ThreeColors], life: lifeProtected ? 40 : 2);
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        if (lifeProtected) ProhibitLosingLife(game);
        await Refused(game, land);
    }

    [Theory]
    [InlineData(Variant.ControlChange, 4)]
    [InlineData(Variant.Copy, 3)]
    public async Task ThePlayerWhoActivatesPaysForDistinctColorsAcrossTheirOwnCommanders(Variant variant, int life)
    {
        using var game = Table.New(variant, Deck, commanders: [Partners, OverlappingPartners]);
        var table = Table.Of(game);
        var land = table.Put(WarRoom);
        var top = table.You.Zones.Library.GetCards().First();
        await Pay(game, table.You, land, life);
        if (variant == Variant.ControlChange)
        {
            game.Services.Effects.Register(ControlEffects.Gain(land, table.Owner));
            land.Controller.Should().BeSameAs(table.Owner);
        }
        await game.ResolveAsync();

        table.You.Zones.Hand.GetCards().Should().Equal(top);
        table.Foe.Zones.Hand.GetCards().Should().BeEmpty();
        table.Foe.LifeTotal.Should().Be(40);
    }

    [Fact]
    public async Task AGameForkPaysFromItsOwnCommanderIdentityAndPool()
    {
        using var game = Commander([ThreeColors]);
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        game.AddMana(game.Alice, "3");
        var fork = SandboxGame.From(game.Players, new GameRandom(5003), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        var payer = fork.State.Players[0];
        var copied = (Permanent)fork.State.CardMap[land.InstanceId];
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open())
        {
            (await fork.Driver.ActAsync(payer, new PriorityAction.ActivateAbility(Draw(copied), []))).Should().BeTrue();
            copied.IsTapped.Should().BeTrue();
            payer.LifeTotal.Should().Be(37);
            payer.ManaPool.IsEmpty.Should().BeTrue();
            payer.Zones.Hand.GetCards().Should().BeEmpty();
            await fork.Driver.PriorityRoundAsync();
        }
        payer.Zones.Hand.GetCards().Should().ContainSingle().Which.Name.Should().Be("Forest");
        game.Alice.Zones.Hand.GetCards().Should().BeEmpty();
        game.Services.Stack.Count.Should().Be(0);
        game.Alice.LifeTotal.Should().Be(40);
        game.Alice.ManaPool.Total.Should().Be(3);
        land.IsTapped.Should().BeFalse();
    }

    [Fact]
    public async Task PithingNeedlePreventsTheDrawActivation()
    {
        using var game = Commander([ThreeColors]);
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        game.Script(game.Alice).QueueCardName(WarRoom);
        await game.EnterAsync(game.Alice, "Pithing Needle");
        await Refused(game, land);
    }

    [Fact]
    public async Task AHumanMayPayTheirLastLifeWhileTheBotRefuses()
    {
        using var game = Commander([ThreeColors], life: 3);
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        var ability = Draw(land);
        var proposal = new PriorityAction.ActivateAbility(ability, []);
        game.AddMana(game.Alice, "3");

        BotLifePolicy.LifePaidBy(proposal).Should().Be(3);
        BotLifePolicy.Refuses(proposal, game.Alice).Should().BeTrue();
        (await game.ActivateAsync(game.Alice, ability)).Should().BeTrue();
        game.Alice.LifeTotal.Should().Be(0);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ProductionAdmissionBuildsAndPlaysBothLines(int seats)
    {
        CardPlayability.RefusedIn([WarRoom], EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
        using var game = Commander([ThreeColors], fourSeats: seats == 4, playersGame: true);
        var land = (Permanent)game.Place(game.Alice, WarRoom);
        game.Alice.Zones.Battlefield.GetCards().Should().Contain(land);
        land.Definition.Should().NotBeNull();
        var mana = land.Abilities.OfType<ManaAbility>().Should().ContainSingle().Which;
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(land, mana))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("C")));
        land.Untap();
        await Pay(game, game.Alice, land, 3);
        await game.ResolveAsync();
        game.Alice.Zones.Hand.GetCards().Should().ContainSingle();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("C")));
    }

    private static TestGame Commander(string[] commanders, int life = 40, bool fourSeats = false, bool playersGame = false) =>
        new(new(Life: life, Deck: Deck, Commanders: commanders), new(Deck: Deck, Commanders: [Colorless]),
            carol: fourSeats ? new(Deck: Deck, Commanders: [Colorless]) : null,
            dave: fourSeats ? new(Deck: Deck, Commanders: [Colorless]) : null,
            format: GameFormat.Commander, playersGame: playersGame);

    private static IActivatedAbility Draw(Permanent land) =>
        land.Abilities.OfType<IActivatedAbility>().Where(ability => ability is not IManaAbility).Should().ContainSingle().Which;

    private static async Task Pay(TestGame game, Player payer, Permanent land, int life)
    {
        var startingLife = payer.LifeTotal;
        var pool = payer.ManaPool.Counts;
        var payments = game.Record<LifePaidEvent>();
        game.AddMana(payer, "3");
        (await game.ActivateAsync(payer, Draw(land))).Should().BeTrue();
        payer.LifeTotal.Should().Be(startingLife - life);
        payer.ManaPool.Counts.Should().Be(pool);
        land.IsTapped.Should().BeTrue();
        if (life == 0)
            payments.Should().BeEmpty();
        else
        {
            var paid = payments.Should().ContainSingle().Which;
            (paid.Player, paid.Amount, paid.WasCost).Should().Be((payer, life, true));
        }
    }

    private static async Task Refused(TestGame game, Permanent land)
    {
        var life = game.Alice.LifeTotal;
        game.AddMana(game.Alice, "3");
        var pool = game.Alice.ManaPool.Counts;
        (await game.ActivateAsync(game.Alice, Draw(land))).Should().BeFalse();
        land.IsTapped.Should().BeFalse();
        game.Alice.ManaPool.Counts.Should().Be(pool);
        game.Alice.LifeTotal.Should().Be(life);
        game.Services.Stack.Count.Should().Be(0);
    }

    private static void ProhibitLosingLife(TestGame game) => game.Services.Replacements.Register<LifeLossIntent>(
        new LambdaReplacement<LifeLossIntent>((loss, _) => ReferenceEquals(loss.Target, game.Alice), (_, _) => null, prohibition: true));
}

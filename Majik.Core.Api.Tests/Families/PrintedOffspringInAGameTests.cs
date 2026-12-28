using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[Trait("Category", "DeckCardBehaviour")]
[PlaysFamily(PrintedOffspringFamily.FamilyName)]
public sealed class PrintedOffspringInAGameTests
{
    private const string Family = "line." + PrintedOffspringFamily.FamilyName;
    internal const string Bandit = "Prosperous Bandit";
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>();

    internal static bool Selects(CardEntity card) =>
        card.OracleText?.Contains("Offspring {", StringComparison.Ordinal) == true
        && NamedCardFactory.DeclaredDefinitionOf(card.Name)?.Faces
            .Any(face => face.Abilities.Any(ability => ability is PrintedOffspringDef)) == true;

    public static IPlaysLine LineGame { get; } = new CardLineGame(PlayCard);

    // CR 702.175, 607.2i: only the paid cast produces a 1/1 copy.
    private static async Task PlayCard(string name, IReadOnlyList<FoundLine> lines)
    {
        var offspring = ManaCost.Parse(Assert.Single(lines).Reading.Parameters);
        foreach (var pay in new[] { false, true })
        {
            using var game = new TestGame();
            var parent = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var other = game.Place(game.Alice, "Grizzly Bears");
            game.Script(game.Alice).OtherTargets = _ => [other];
            game.AddMana(game.Alice, "8WWUUBBRRGG");
            var basePrice = ManaCost.Parse(parent.ManaCost);
            var offers = CastOptions.Candidates(game.Alice, game.Context()).Where(offer => offer.Card == parent);
            var paid = Assert.Single(offers, offer => offer.Kind == CastOptions.OffspringKind);
            Assert.Equal(basePrice.Combine(offspring).ToBraceString(), CastOptions.Braces(paid.ManaCost));

            await Cast(game, game.Alice, parent, pay);
            await game.ResolveAsync();

            Assert.Equal(pay, parent.WasOffspringPaid);
            var children = Children(game.Alice, name);
            if (!pay)
            {
                Assert.Empty(children);
                continue;
            }
            var child = Assert.Single(children);
            Assert.Equal((1, 1), Stats(child));
            Assert.False(child.WasOffspringPaid);
        }
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline)]
    public async Task EveryPriceUsesItsOwnPaidChoiceAndNeedsItsPrintedLine()
    {
        var proof = ProofRunner.For(new PrintedOffspringProof());
        foreach (var reading in proof.Cases)
        {
            await proof.Baseline(reading);
            Assert.True(await proof.KillsLineRemoval(reading));
            foreach (var mutant in proof.Mutations(reading))
                Assert.True(await proof.Kills(reading, mutant));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [ProvesFamily(Family, Scenario.ControlChange)]
    [ProvesFamily(Family, Scenario.LastKnownInformation)]
    [ProvesFamily(Family, Scenario.ThreeSeats)]
    public async Task AThirdSeatGainsThePaidParentButItsEntrantCreatesTheChild(bool blink)
    {
        using var game = new TestGame(carol: new());
        var card = (Permanent)game.Place(game.Alice, Bandit, ZoneType.Hand);
        game.AddMana(game.Alice, "RRRR");
        await Cast(game, game.Alice, card, pay: true);
        await Enter(game);
        var entrant = card.Ref;
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        game.Services.Effects.Register(ControlEffects.Gain(card, game.Carol));
        Assert.Same(game.Carol, card.Controller);
        if (blink)
        {
            game.Leave(card, ZoneType.Exile);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            Assert.NotEqual(entrant, card.Ref);
            Assert.False(card.WasOffspringPaid);
        }

        await game.ResolveAsync();
        Assert.Equal((1, 1), Stats(Assert.Single(Children(game.Alice, Bandit))));
        Assert.Empty(Children(game.Carol, Bandit));
        Assert.Equal(0, game.Services.Triggers.PendingCount);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Replacement)]
    public async Task ATokenReplacementDoublesOnlyTheOffspring()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Bandit, ZoneType.Hand);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.AddMana(game.Alice, "RRRR");
        await Cast(game, game.Alice, card, pay: true);
        await game.ResolveAsync();
        var children = Children(game.Alice, Bandit);
        Assert.Equal(2, children.Length);
        Assert.All(children, child => Assert.False(child.WasOffspringPaid));
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy)]
    public async Task AHostedCopyUsesTheCopiedNameAndLosesTheTriggerWhenTheCopyEnds()
    {
        using var game = new TestGame();
        var bandit = game.Place(game.Alice, Bandit);
        game.Script(game.Bob).QueueFromPile(bandit);
        var clone = (Permanent)await game.EnterAsync(game.Bob, "Clone");
        await game.ResolveAsync();
        var trigger = Assert.Single(clone.Abilities.OfType<TriggeredAbility>(),
            ability => ability.Program is TriggerProgram.OffspringProgram);
        Assert.Same(clone, trigger.Source);
        var payment = Assert.IsType<TriggerProgram.OffspringProgram>(trigger.Program).Payment;
        Assert.Equal(new OffspringPayment(Bandit, 0, ManaCost.Parse("{1}")), payment);
        Assert.Empty(PrintedCastCosts.Offspring(clone));
        Assert.Empty(Children(game.Bob, Bandit));

        game.Leave(clone, ZoneType.Hand);
        Assert.Equal("Clone", clone.Name);
        Assert.DoesNotContain(clone.Abilities.OfType<TriggeredAbility>(), ability => ability.Program is TriggerProgram.OffspringProgram);
        Assert.Empty(PrintedCastCosts.Offspring(clone));
    }

    internal static async Task Cast(TestGame game, Player player, Permanent card, bool pay)
    {
        game.SetTurn(player);
        var choices = CastOptions.Candidates(player, game.Context(player)).Where(option => option.Card == card);
        var choice = Assert.Single(choices, option => option.Kind == (pay ? "Offspring" : "Normal"));
        Assert.True(await game.ActAsync(player, new PriorityAction.CastSpell(card, [], AdditionalCosts: choice.Additional)
            { OffspringOfferId = pay ? choice.Id : null }));
    }

    internal static Task Enter(TestGame game) =>
        game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());

    internal static Permanent[] Children(Player player, string name) =>
        [.. player.Zones.Battlefield.GetCards().OfType<Permanent>().Where(card => card.Name == name && card.IsToken)];

    internal static (int, int) Stats(Permanent card) => (card.GetEffectivePower(), card.GetEffectiveToughness());
}

public sealed class PrintedOffspringProof : WholeLineProof<PrintedOffspringFamily>
{
    protected override CardEntity Host(LineReading node) =>
        new() { Name = "Offspring Fixture", TypeLine = "Creature", OracleText = Family.TryRender(node) };

    public override void Arrange(LineReading node, Scene scene) => scene.Game.AddMana(scene.You, "8WWUUBBRRGG");

    protected override async Task PlayReading(LineReading node, Scene scene, bool omitLine)
    {
        var game = scene.Game;
        var definition = CardDefinition.Creature(Host(node).Name, "{G}", 3, 3);
        if (!omitLine) definition.WithAbility(Assert.Single(Family.Define(node)!.Value));
        var card = (Permanent)game.Place(scene.You, DefinitionBuild.Build(definition.Build(), scene.You), ZoneType.Hand);
        scene.Facts["parent"] = card;
        game.SetTurn(scene.You);
        var options = CastOptions.Candidates(scene.You, game.Context(scene.You)).Where(option => option.Card == card).ToArray();
        var paid = options.SingleOrDefault(option => option.Kind == CastOptions.OffspringKind);
        scene.Facts["total"] = paid is null ? null : CastOptions.Braces(paid.ManaCost);
        await PrintedOffspringInAGameTests.Cast(game, scene.You, card, pay: paid is not null);
        await game.ResolveAsync();
    }

    public override void Check(LineReading node, Scene scene, Snapshot before, Snapshot after)
    {
        var parent = Assert.IsAssignableFrom<Permanent>(scene.Facts["parent"]);
        var cost = ManaCost.Parse(node.Parameters);
        Assert.Equal(cost.Combine(ManaCost.Parse("{G}")).ToBraceString(), scene.Facts["total"]);
        Assert.True(parent.WasOffspringPaid);
        var child = Assert.Single(PrintedOffspringInAGameTests.Children(scene.You, parent.Name));
        Assert.Equal((1, 1), PrintedOffspringInAGameTests.Stats(child));
        Assert.False(child.WasOffspringPaid);
    }

    protected override IEnumerable<LineReading> ParameterMutations(LineReading node)
    {
        foreach (var price in PrintedReadings.Select(reading => reading.Parameters).Where(price => price != node.Parameters))
            yield return node with { Parameters = price };
    }
}

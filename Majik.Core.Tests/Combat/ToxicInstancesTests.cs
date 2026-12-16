using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.Combat;

/// <summary>
/// CR 702.164b — each toxic ability is an instance of its own, equal numbers too, whether it is printed, typed by a
/// factory, written in a definition or copied.
/// </summary>
[Trait("NotAGuard", "unit tests of how numbered markers are bound")]
public sealed class ToxicInstancesTests
{
    [Theory]
    [InlineData("Toxic 1\nToxic 1", new[] { 1, 1 })]
    [InlineData("Toxic 1\nToxic 2", new[] { 1, 2 })]
    [InlineData("Toxic 2\nToxic 1\nToxic 2", new[] { 1, 2, 2 })]
    public async Task EveryPrintedInstanceIsBound(string text, int[] values)
    {
        using var game = Table();
        var creature = Fixture(game);

        Bind(game, creature, text);
        Bind(game, creature, text);

        Numbers(creature).Should().BeEquivalentTo(values);
        await Attack(game, creature);
        game.Bob.PoisonCounters.Should().Be(values.Sum());
    }

    [Theory]
    [InlineData(new[] { 1 }, "Toxic 1\nToxic 1", new[] { 1, 1 })]
    [InlineData(new[] { 1, 1 }, "Toxic 1\nToxic 1", new[] { 1, 1 })]
    [InlineData(new[] { 2 }, "Toxic 1", new[] { 1 })]
    public void AFactorysMarkerIsOneOfThePrintedInstances(int[] typed, string text, int[] values)
    {
        using var game = Table();
        var creature = Fixture(game);
        foreach (var value in typed)
            creature.AddAbility(new KeywordAbility("toxic", creature, game.Alice, value));

        Bind(game, creature, text);

        Numbers(creature).Should().BeEquivalentTo(values);
    }

    [Fact]
    public void TheKeywordNameListDoesNotReplaceThePrintedNumbers()
    {
        using var game = Table();
        var creature = Fixture(game);
        var row = Row(creature.Name, text: "Toxic 1\nToxic 2");
        row.Keywords = "[\"Toxic\"]";
        using var scope = game.Game.EnterScope();

        KeywordBinder.Bind(creature, row, game.Alice, game.Services.Effects);

        Numbers(creature).Should().BeEquivalentTo(new[] { 1, 2 });
    }

    [Fact]
    public void AGrantedInstanceIsNotCountedAsAPrintedOne()
    {
        using var game = Table();
        var creature = Fixture(game);
        using var scope = game.Game.EnterScope();
        var grant = AbilityEffects.Gains(creature, GrantedAbility.Keyword("Toxic", 1), untilEndOfTurn: false);
        game.Services.Effects.Register(grant);
        grant.Sync();

        Bind(game, creature, "Toxic 1");

        CombatAbilities.GetToxic(creature).Should().Be(2);
        Numbers(creature).Should().BeEquivalentTo(new[] { 1, 1 });
    }

    [Fact]
    public async Task ADefinitionsEqualInstancesAndTheirTokenCopyAllCount()
    {
        using var game = Table();
        var definition = CardDefinition.Creature("Zz Toxic Twice", "{1}", 1, 1)
            .WithKeyword("Toxic", 1).WithKeyword("Toxic", 1).Build();
        Permanent creature, token;
        using (game.Game.EnterScope())
        {
            creature = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));
            token = TokenFactory.CreateCopies(creature, game.Alice).Single();
        }

        CombatAbilities.GetToxic(creature).Should().Be(2);
        CombatAbilities.GetToxic(token).Should().Be(2);
        await Attack(game, creature);
        game.Bob.PoisonCounters.Should().Be(2);
    }

    [Fact]
    public void ANumberedKeywordWithNoNumberIsNotBuilt()
    {
        using var game = Table();
        var definition = CardDefinition.Creature("Zz Toxic Bare", "{1}", 1, 1).WithKeyword("Toxic").Build();
        using var scope = game.Game.EnterScope();

        var build = () => DefinitionBuild.Build(definition, game.Alice);

        build.Should().Throw<NotSupportedException>();
    }

    private static TestGame Table()
    {
        var library = Enumerable.Repeat("Mountain", 10).ToArray();
        return new TestGame(alice: new(Deck: library), bob: new(Deck: library));
    }

    private static Creature Fixture(TestGame game) =>
        game.Place(game.Alice, new Creature("Zz Toxic Fixture", "{1}", 1, 1));

    private static void Bind(TestGame game, Creature creature, string text)
    {
        using var scope = game.Game.EnterScope();
        KeywordBinder.Bind(creature, Row("Zz Toxic Fixture", text: text), game.Alice, game.Services.Effects);
    }

    private static int[] Numbers(Permanent creature) => creature.Abilities.OfType<KeywordAbility>()
        .Where(k => k.Keyword.Equals("Toxic", StringComparison.OrdinalIgnoreCase))
        .Select(k => k.Arg!.Value).ToArray();

    private static async Task Attack(TestGame game, Permanent attacker)
    {
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
    }
}

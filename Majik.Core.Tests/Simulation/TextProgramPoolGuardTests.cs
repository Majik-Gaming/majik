using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// #6048, PR 4 — every triggered ability the Oracle text binder builds from a line of a card's text is a
/// <see cref="TriggerProgram.TextProgram"/>, and a copy of the game that builds the program again over its own bearer
/// makes the ability the card has (CR 113.7a, 603.1, 603.3a): the same condition, zones, description, target
/// requirements and "you may" question. A line that stopped being the whole of its ability would be carried as
/// something it is not, so this fails the day one does.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TextProgramPoolGuardTests(ITestOutputHelper output)
{
    private static IEnumerable<TriggeredAbility> Triggers(Card card) =>
        card.AbilitiesOfEveryFace.Select(ability => ability is ConditionalSelfGrant grant ? grant.Ability : ability).OfType<TriggeredAbility>();

    private static string Describe(TriggeredAbility ability) => string.Join(" ; ", [
        ability.Condition.GetType().FullName!,
        ability.Condition.ZoneTiming.ToString(),
        string.Join(",", ability.ActiveZones.Order()),
        string.Join("/", ability.Effects.Select(effect => effect.Description)),
        string.Join("/", ability.TargetRequests.Select(request =>
            $"{request.Description}|{request.MinTargets}|{request.MaxTargets}|{request.Intent}|{request.Filter}|{request.NotItsSource}")),
        ability.OptionalPrompt is { } may ? $"optional:{may}" : "",
        ability.InterveningIf is null ? "" : "if",
    ]);

    private sealed class Census
    {
        public SortedDictionary<TextWhen, int> Shapes { get; } = [];
        public HashSet<string> Names { get; } = [];
        public int Optional, Targeted;
    }

    /// <summary>One ability the binder built: its program builds the same ability again over the bearer.</summary>
    private static void Check(TestGame game, Census census, string name, TriggeredAbility ability, Card bearer)
    {
        if (ability.Program is not TriggerProgram.TextProgram program) return;
        census.Shapes[program.When] = census.Shapes.GetValueOrDefault(program.When) + 1;
        census.Names.Add(name);
        if (program.Prompt is not null) census.Optional++;
        if (program.Targets > 0) census.Targeted++;
        var because = $"{name}: {program.When} {program.Effect}";
        program.Targets.Should().Be(ability.TargetRequests.Count, because);
        ability.OptionalPrompt.Should().Be(program.Prompt, because);
        TriggerProgram.Select(ability, TriggerSite.Waiting).Should().Be(TriggerCarry.Build, because);

        var stamp = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var again = program.Build((Permanent)bearer, ability.BuiltFor, new TriggerIdentity(Guid.NewGuid(), stamp, 5));
        again.Program.Should().Be(program, because);
        (again.Timestamp, again.ReplayTriggerSlot).Should().Be((stamp, 5), because);
        Describe(again).Should().Be(Describe(ability), because);
        // Selection checks the shape of an announcement. The game cases exercise legality.
        again.SetChosenTargets(again.TargetRequests.Select(request =>
            (IReadOnlyList<object>)Enumerable.Repeat<object>(bearer, request.MinTargets).ToArray()).ToArray());
        TriggerProgram.Select(again, TriggerSite.StackSeated).Should().Be(TriggerCarry.Build, because);
        TriggerProgram.Select(again, TriggerSite.StackSupplied).Should().Be(TriggerCarry.Build, because);
    }

    [Fact]
    public void EveryTextLineOfThePool_IsBuiltAgainAsTheSameAbility_AndSelectedOnEveryRoute()
    {
        using var game = new TestGame();
        var bearer = game.Place(game.Alice, new Creature("Text program bearer", "{1}{G}", 2, 2, subtypes: [CardSubtype.Bear]));
        var census = new Census();
        var lines = 0;
        // Every line of the pool the binder reads, implemented or not: the binder is the one builder of them.
        foreach (var entity in EmbeddedCardRepository.Shared.Search(null, false, int.MaxValue))
            foreach (var ability in OracleTriggeredAbilityBinder.Bind(bearer, entity, game.Alice))
            {
                lines++;
                Check(game, census, entity.Name, ability, bearer);
            }

        foreach (var (shape, count) in census.Shapes) output.WriteLine($"[TEXT] {shape}: {count} lines");
        output.WriteLine($"[TEXT] {lines} lines the binder builds, {census.Shapes.Values.Sum()} of them text programs on {census.Names.Count} cards, {census.Optional} optional, {census.Targeted} targeted");
        census.Shapes.Keys.Should().BeEquivalentTo(Enum.GetValues<TextWhen>(), "every shape of line is on some card, and so is exercised here");
    }

    [Fact]
    public void ImplementedCardsUseStructuredTriggerPrograms()
    {
        using var game = new TestGame();
        var census = new Census();
        var seen = 0;
        foreach (var name in ImplementedCardNames.All.Order(StringComparer.Ordinal))
        {
            Card card;
            try { card = (Card)game.Game.CreateCard(game.Alice, name); }
            catch (ArgumentException) { continue; } // a face name the pool holds only on its card
            seen++;
            foreach (var ability in Triggers(card)) Check(game, census, name, ability, card);
        }

        foreach (var (shape, count) in census.Shapes) output.WriteLine($"[TEXT] implemented {shape}: {count}");
        output.WriteLine($"[TEXT] {seen} implemented cards, {census.Shapes.Values.Sum()} text programs on {census.Names.Count} cards, {census.Optional} optional, {census.Targeted} targeted");
        census.Names.Should().BeEmpty("implemented cards build their triggers from structured definitions");
    }

    [Fact]
    public void EveryTextLineOfAPlayableCard_IsBuiltAgainAsTheSameAbility()
    {
        using var game = new TestGame(playersGame: true);
        using var scope = game.Game.EnterScope();
        var census = new Census();
        var seen = 0;
        // Cards proved by a line family need not appear in ImplementedCardNames (e.g. Growing Ranks).
        foreach (var row in EmbeddedCardRepository.Shared.Search(null, false, int.MaxValue))
        {
            var card = (Card)game.Game.CreateCard(game.Alice, row.Name);
            if (!CardPlayability.Of(card).IsPlayable) continue;
            seen++;
            foreach (var ability in Triggers(card)) Check(game, census, row.Name, ability, card);
        }

        foreach (var (shape, count) in census.Shapes) output.WriteLine($"[TEXT] playable {shape}: {count}");
        output.WriteLine($"[TEXT] {seen} playable cards, {census.Shapes.Values.Sum()} text programs on {census.Names.Count} cards, {census.Optional} optional, {census.Targeted} targeted");
        census.Shapes.Keys.Should().BeEquivalentTo(new[] { TextWhen.EntersSelf, TextWhen.DiesSelf },
            "each playable shape needs a real-card fork witness alongside the eight synthetic cases");
    }
}

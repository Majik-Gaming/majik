using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Targeting;
using Majik.Core.Tests.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6005, CR 602.2b, 601.2h, 113.7a, 400.7, 707.10, 109.5 — every printed
/// "{mana}, {T}, Sacrifice this artifact: Draw N cards." of the pool, whatever built it (a named
/// factory, a JSON record or a typed definition), pays its three costs as it is activated and
/// does only the draw as it resolves. The line is read from the oracle text and the ability from
/// its cost shape, with no list of names: a card the line reaches tomorrow is judged tomorrow.
/// Each ability gets a game of its own, is paid by a seat that does not own the artifact, and
/// then the artifact comes back as a new object before the ability resolves: it must stay
/// where it came back, once sacrificed, and the draw is the paying seat's.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class ArtifactSacrificeDrawGuardTests(ITestOutputHelper output)
{
    // The whole printed line, anchored at both ends. The sacrifice names the card itself.
    [GeneratedRegex(@"^(?<mana>(\{[^{}]+\})+), \{T\}, Sacrifice (this artifact|(?<name>[^:]+)): Draw (?<count>a card|two cards|three cards|four cards|five cards)\.$")]
    private static partial Regex PrintedLine();

    private static int Cards(string word) => word switch
    {
        "a card" => 1, "two cards" => 2, "three cards" => 3, "four cards" => 4, "five cards" => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(word), word, null),
    };

    private sealed record Outcome(bool Built, string? Failure);

    private sealed record Line(string Card, string Mana, int Cards, string Text, CardEntity? Row = null)
    {
        // Faces builds the actual deck route, including modal and transforming backs, for Bob.
        public Permanent? Build(TestGame game)
        {
            if (Row is null) return game.Place(game.Bob, Card) as Permanent;
            var face = CopiedTriggersGuardTests.Faces(game, Row).FirstOrDefault(f => f.Name == Card).Card;
            return face is null ? null : game.Place(game.Bob, face);
        }
    }

    private static IEnumerable<Line> LinesOf(CardEntity row)
    {
        var faces = row.Faces.Count == 0 ? [(row.Name, row.OracleText)] : row.Faces.Select(f => (f.Name, f.OracleText));
        foreach (var (face, text) in faces)
            foreach (var line in (text ?? "").Split('\n'))
                if (PrintedLine().Match(line.Trim()) is { Success: true } match
                    && (!match.Groups["name"].Success || match.Groups["name"].Value == face))
                    yield return new Line(face, match.Groups["mana"].Value, Cards(match.Groups["count"].Value), line.Trim(), row);
    }

    private static readonly string[] Deck =
        ["Forest", "Plains", "Island", "Swamp", "Mountain", "Wastes", "Memnite", "Grizzly Bears", "Hill Giant"];

    private static TestGame NewGame() =>
        new(alice: new TestSeat(Deck: Deck), bob: new TestSeat(Deck: Deck), carol: new TestSeat(Deck: Deck));

    // The three costs of the printed line, in printed order: its mana, {T} on the artifact, sacrificing it.
    private static bool HasTheCostShape(ActivatedAbility ability, Permanent artifact, string mana) =>
        ability.Costs.Count == 3
        && ability.Costs[0] is ManaCostCost paid && paid.Cost.Equals(Majik.Core.ValueObjects.ManaCost.Parse(mana))
        && ability.Costs[1] is AdditionalCost { CostType: AdditionalCostType.Tap } tap && ReferenceEquals(tap.Permanent, artifact)
        && (ability.Costs[2] is AdditionalCost { CostType: AdditionalCostType.Sacrifice } sacrifice && ReferenceEquals(sacrifice.Permanent, artifact)
            || ability.Costs[2] is SacrificeSelfCost self && ReferenceEquals(self.Self, artifact));

    [Theory]
    [InlineData("a card", 1)]
    [InlineData("two cards", 2)]
    [InlineData("three cards", 3)]
    [InlineData("four cards", 4)]
    [InlineData("five cards", 5)]
    public void TheGuardReadsTheFullFixedDrawRangeWithoutAFactoryName(string wording, int cards)
    {
        var row = new CardEntity
        {
            Name = "Test artifact",
            OracleText = "{W/U}{W/U}, {T}, Sacrifice this artifact: Draw " + wording + "."
        };
        var line = LinesOf(row).Should().ContainSingle().Which;
        line.Mana.Should().Be("{W/U}{W/U}");
        line.Cards.Should().Be(cards);
    }

    [Fact]
    public async Task EveryPrintedSelfSacrificeDraw_PaysAsItIsActivatedAndOnlyDrawsAsItResolves()
    {
        var pool = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .OrderBy(row => row.Name, StringComparer.Ordinal).ToList();
        var lines = pool.SelectMany(LinesOf).ToList();
        lines.Select(l => l.Card).Should().Contain(["Hedron Archive", "Mind Stone", "Soul-Guide Lantern", "Vexing Bauble"],
            "the four named factories carry this printed line");

        // Every such line is an ability of its card (#5996): one that no built ability answers, or that two answer, is a defect.
        var results = await GuardSweep.SelectAsync(lines, async line =>
        {
            using (var game = NewGame())
            {
                var artifact = line.Build(game);
                var matches = artifact?.Abilities.OfType<ActivatedAbility>().Where(a => HasTheCostShape(a, artifact, line.Mana)).ToList() ?? [];
                if (matches.Count == 0) return new Outcome(false, null);
                if (matches.Count > 1) return new Outcome(true, $"{line.Card} [{line.Text}]: {matches.Count} built abilities have its cost shape, not one");
            }

            return new Outcome(true, await JudgeAsync(line, Bind: (_, found) => found) is { } failure ? $"{line.Card} [{line.Text}]: {failure}" : null);
        });

        var built = lines.Where((_, i) => results[i].Built).Select(l => l.Card).ToList();
        output.WriteLine($"{lines.Count} printed lines, {built.Count} built and judged: {string.Join(", ", built)}");
        lines.Where((_, i) => !results[i].Built).Select(l => l.Card).Should().BeEmpty("every printed line of the pool is built as an ability");
        var failures = results.Select(r => r.Failure).OfType<string>().ToList();
        foreach (var failure in failures) output.WriteLine(failure);
        failures.Should().BeEmpty();
    }

    /// <summary>Plays the ability out. <paramref name="Bind"/> may replace the built ability with another that
    /// has the same costs, to show that the judge fails a bad one. Null when the ability is right.</summary>
    private static async Task<string?> JudgeAsync(Line line, Func<Permanent, ActivatedAbility, ActivatedAbility> Bind)
    {
        using var game = NewGame();
        var (owner, payer, bystander) = (game.Bob, game.Carol, game.Alice);
        game.SetAgent(owner, new LegalAnswers());
        var artifact = line.Build(game)!;
        var found = artifact.Abilities.OfType<ActivatedAbility>().Single(a => HasTheCostShape(a, artifact, line.Mana));
        var ability = Bind(artifact, found);
        var original = artifact.Ref;
        // CR 108.3, 110.2 — the seat that pays does not own the artifact, so "you" is told from its owner.
        ((Card)artifact).ChangeController(payer);

        var sacrificed = game.Record<PermanentSacrificedEvent>();
        var drawn = game.Record<CardDrawnEvent>();
        var top = payer.Zones.Library.GetCards().Take(line.Cards).ToList();
        game.AddMana(payer, "WWUUBBRRGGCCCC");

        if (!await game.ActivateAsync(payer, ability)) return "the activation was refused with the mana to pay it";
        // CR 602.2b, 601.2h — all three costs are paid before any player has priority.
        if (artifact.Zone != ZoneType.Graveyard) return $"the artifact is in {artifact.Zone} once the cost was paid";
        if (sacrificed.Count != 1 || sacrificed[0].SacrificingPlayer != payer || sacrificed[0].SacrificedCard != artifact)
            return $"{sacrificed.Count} sacrifices once the cost was paid, by {string.Join("+", sacrificed.Select(s => s.SacrificingPlayer.Name))}";

        if (!sacrificed[0].Cause.IsCost || sacrificed[0].Move?.DepartingObject != original ||
            !owner.Zones.Graveyard.GetCards().Contains(artifact)) return "the payment did not move the original object to its owner's graveyard";
        if (drawn.Count != 0) return "a draw occurred before resolution";

        // CR 400.7 — the card comes back before the ability resolves: a new object it knows nothing about. What the
        // new object does as it enters (Spare Supplies draws) is another ability and is not judged here (CR 603.2).
        var entry = new object();
        game.Services.Triggers.AddSourceSuppression(entry, source => ReferenceEquals(source, artifact));
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(artifact, ZoneType.Graveyard, ZoneType.Battlefield, owner);
        game.Services.Triggers.RemoveSourceSuppression(entry);
        var back = artifact.Ref;
        if (back == original) return "the returned object has the original Ref";
        await game.ResolveAsync();

        var holding = game.Game.Players.SelectMany(p => Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None)
            .Where(z => p.Zones.GetZone(z)?.GetCards().Any(c => ReferenceEquals(c, artifact)) == true)).ToList();
        if (artifact.Ref != back || artifact.Zone != ZoneType.Battlefield || holding.Count != 1)
            return $"the returned artifact ended in {artifact.Zone}, held by {string.Join("+", holding)}, moved {artifact.Ref.Incarnation - back.Incarnation} more times";
        if (sacrificed.Count != 1) return $"{sacrificed.Count} sacrifices in all, not one";
        if (owner.Zones.Battlefield.GetCards().Count(c => c == artifact) != 1) return "the owner's battlefield must hold the returned artifact exactly once";
        if (artifact.Controller != owner) return "the returned artifact is not under its owner's control";

        // CR 109.5, 121.2 — the seat that controls the ability draws, in library order.
        if (!payer.Zones.Hand.GetCards().SequenceEqual(top)) return $"the paying seat holds {payer.Zones.Hand.GetCards().Count()} cards, not the top {line.Cards} in order";
        if (drawn.Count != line.Cards || drawn.Any(d => d.Player != payer)) return "a draw was made by another seat or in another number";
        if (owner.Zones.Hand.GetCards().Any() || bystander.Zones.Hand.GetCards().Any()) return "a seat that did not control the ability drew";
        return null;
    }

    // ---- The judge fails what the pool's abilities must not do. ----

    /// <summary>A helper with a name that says nothing of sacrificing.</summary>
    private static async Task Tidy(Permanent thing, ResolutionContext rc) => await Fx.MoveToGraveyardAsync(thing, rc);

    [Theory]
    [InlineData("Mind Stone", "{1}", 1, "an indirect call")]
    [InlineData("Hedron Archive", "{2}", 2, "an indirect call")]
    [InlineData("Mind Stone", "{1}", 1, "a guard by zone")]
    [InlineData("Mind Stone", "{1}", 1, "the owner draws")]
    public async Task TheJudgeFailsAnAbilityThatMovesItsSourceAgainOrDrawsForTheWrongSeat(string card, string mana, int cards, string how)
    {
        var line = new Line(card, mana, cards, "");
        var failure = await JudgeAsync(line, (artifact, built) =>
        {
            var effect = how switch
            {
                "an indirect call" => new Effect("bad", async rc =>
                {
                    await Tidy(artifact, rc);
                    await Fx.DrawCardsAsync(rc.YouOf(artifact.Owner!), cards, rc);
                }),
                "a guard by zone" => new Effect("bad", async rc =>
                {
                    if (artifact.Zone == ZoneType.Battlefield) await Fx.MoveToGraveyardAsync(artifact, rc);
                    await Fx.DrawCardsAsync(rc.YouOf(artifact.Owner!), cards, rc);
                }),
                _ => new Effect("bad", async rc => await Fx.DrawCardsAsync(artifact.Owner!, cards, rc)),
            };
            var bad = new ActivatedAbility(source: artifact, controller: artifact.Owner!, costs: built.Costs.ToArray(), effects: new IEffect[] { effect });
            artifact.AddAbility(bad);
            return bad;
        });
        failure.Should().Contain(how == "the owner draws" ? "paying seat holds" : "returned artifact ended");
        output.WriteLine($"{card} [{how}]: {failure}");
    }

    /// <summary>CR 400.7, 701.21a - the artifact that came back is a new object: "sacrifice it" leaves it be.</summary>
    [Fact]
    public async Task ASecondSacrificeOfTheReturnedArtifact_DoesNothing()
    {
        var failure = await JudgeAsync(new Line("Mind Stone", "{1}", 1, ""), (artifact, built) =>
        {
            var again = new Effect("again", async rc =>
            {
                (await Fx.SacrificeAsync(artifact, rc)).Should().BeFalse();
                await Fx.DrawCardsAsync(rc.YouOf(artifact.Owner!), 1, rc);
            });
            var ability = new ActivatedAbility(source: artifact, controller: artifact.Owner!, costs: built.Costs.ToArray(), effects: new IEffect[] { again });
            artifact.AddAbility(ability);
            return ability;
        });
        failure.Should().BeNull();
    }

    // Answers what it is asked with what is legal; priority is passed.
    private sealed class LegalAnswers : StubAgent, IPlayerAgent
    {
        Task<PriorityAction> IPlayerAgent.ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult<PriorityAction>(new PriorityAction.PassAction());

        Task<IReadOnlyList<object>> IPlayerAgent.ChooseTargetsAsync(GameContext ctx, TargetRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>(request.LegalCandidates.Take(request.MaxTargets).ToList());

        Task<IReadOnlyList<ITriggeredAbility>> IPlayerAgent.OrderTriggersAsync(GameContext ctx, IReadOnlyList<ITriggeredAbility> mine, CancellationToken ct) =>
            Task.FromResult(mine);

        Task<int> IPlayerAgent.ChooseModeAsync(GameContext ctx, IReadOnlyList<string> modes, IReadOnlyList<BotIntent>? modeIntents, CancellationToken ct) => Task.FromResult(0);

        Task<int> IPlayerAgent.ChooseXAsync(GameContext ctx, ICard source, CancellationToken ct) => Task.FromResult(0);
    }
}

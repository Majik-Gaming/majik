using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ParleyInstructionGame : TriggerInstructionGame
{
    internal const string Reveal = "each player reveals the top card of their library";
    internal const string Charge = Reveal + ". For each nonland card revealed this way, you create a 3/3 green Elephant creature token. Then each player draws a card";
    internal override string Id => "parley";
    internal override IReadOnlyList<string> Words => [Charge];
    internal override bool IsControllerOnlyInstruction(string words) => true;

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is PlayerDrawsEventGame ? PlayerDrawsEventGame.DrawAgain(head, drawsForOtherPlayers: true)
            : at is WatchedEntryEventGame ? WatchedEntryEventGame.TokenEntersAgain(head) : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) => ParleyObservation.Stock(game);

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) =>
        new ParleyObservation(game, [you], words).Check;
}

internal sealed class ParleyEffectGame : TriggeredEffectGame
{
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<TestGame, ParleyObservation> _games = new();

    internal override string Id => "parley";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", ParleyInstructionGame.Charge);

    internal override TriggeredWords? Read(string trigger, string effect) => effect == ParleyRow.LifeAndHand
        || effect.StartsWith(ParleyInstructionGame.Reveal + ". For each nonland card revealed this way, ", StringComparison.Ordinal)
        && ParleyObservation.Token(effect) is not null
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        ParleyObservation.Stock(game);
        _games.AddOrUpdate(game, new(game, [you], words.OwnWords!));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings) =>
        _games.GetValue(game, _ => throw new InvalidOperationException("No arranged parley.")).Check(firings);
}

internal sealed class ParleySpellGame : BoardSpellGame
{
    internal override string Row => "parley";
    internal override string Words => "parley — Each" + ParleyInstructionGame.Charge["each".Length..];
    internal override IEnumerable<string> OtherWords => [Words.Replace("nonland", "noncreature", StringComparison.Ordinal)];
    internal override bool SharesItsBoardWithMutants => true;

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        ParleyObservation.Stock(game);
        var observation = new ParleyObservation(game, casters.Reverse().ToArray(), words);
        return new(() => "observed", "observed") { Then = () =>
        {
            observation.Check(casters.Count);
            return Task.CompletedTask;
        } };
    }
}

internal sealed class ParleyObservation
{
    private readonly TestGame _game;
    private readonly IReadOnlyList<Player> _controllers;
    private readonly string? _token;
    private readonly bool _tapped;
    private readonly TriggeredCreatureToken? _creature;
    private readonly List<CardRevealedEvent> _reveals;
    private readonly List<CardDrawnEvent> _draws;
    private readonly List<LifeChangedEvent> _life;
    private readonly Dictionary<Player, int> _previousTokens;
    private readonly List<int> _tokensAtDraw = [];

    internal ParleyObservation(TestGame game, IReadOnlyList<Player> controllers, string words)
    {
        _game = game;
        _controllers = controllers;
        _token = Token(words);
        _tapped = words.Contains("you create a tapped ", StringComparison.Ordinal);
        var start = words.IndexOf("you create ", StringComparison.Ordinal);
        if (start >= 0)
        {
            var text = words[(start + "you ".Length)..].Split('.')[0];
            _creature = TriggeredCreatureToken.Read(text);
        }
        _reveals = game.Record<CardRevealedEvent>();
        _draws = game.Record<CardDrawnEvent>();
        _life = game.Record<LifeChangedEvent>();
        _previousTokens = game.Players.ToDictionary(seat => seat, Tokens);
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
        {
            if (_reveals.Count < game.Players.Count) return;
            var batch = (_reveals.Count - 1) / game.Players.Count;
            _tokensAtDraw.Add(Tokens(Controller(batch)));
        });
    }

    internal static string? Token(string words)
    {
        foreach (var name in new[] { "Treasure", "Map", "Spirit", "Elephant" })
            if (words.Contains(" " + name + " ", StringComparison.Ordinal)) return name;
        return words.Contains("you investigate", StringComparison.Ordinal) ? "Clue" : null;
    }

    internal static void Stock(TestGame game)
    {
        foreach (var (player, index) in game.Players.Select((seat, index) => (seat, index)))
        {
            var name = index % 2 == 0 ? "Air Elemental" : "Island";
            LookAndTakeEffectGame.Stock(game, player, [name]);
            var library = (Zone)player.Zones.Library;
            library.ReorderLibraryTop(library.CardsView.OrderByDescending(card => card.Name == name).ToArray());
        }
    }

    internal void Check(int times)
    {
        var seats = _game.Players.Count;
        var expected = _previousTokens.ToDictionary(pair => pair.Key, pair => pair.Value);
        Assert.Equal(times * seats, _reveals.Count);
        for (var batch = 0; batch < times; batch++)
        {
            var reveals = _reveals.Skip(batch * seats).Take(seats).ToArray();
            Assert.Equal(seats, reveals.Select(reveal => reveal.Player).Distinct().Count());
            Assert.All(reveals, reveal => Assert.Null(reveal.Viewers));
            Assert.Equal((seats + 1) / 2, reveals.Count(r => r.Card.Name == "Air Elemental"));
            if (_token is null)
            {
                Assert.All(reveals, reveal => Assert.Equal(ZoneType.Hand, reveal.Card.Zone));
                continue;
            }
            var controller = Controller(batch);
            expected[controller] += ((seats + 1) / 2) * (1 << controller.Zones.Battlefield.CardsView.Count(card => card.Name == "Doubling Season"));
            Assert.All(_tokensAtDraw.Skip(batch * seats).Take(seats), count => Assert.Equal(expected[controller], count));
        }
        if (_token is null)
        {
            Assert.Empty(_draws);
            Assert.Equal(times * ((seats + 1) / 2), _life.Count);
        }
        else
        {
            Assert.Equal(_reveals.Select(reveal => reveal.Card), _draws.TakeLast(times * seats).Select(draw => draw.Card));
            Assert.Equal(times * seats, _tokensAtDraw.Count);
            foreach (var (seat, count) in expected)
            {
                var tokens = TokenPermanents(seat).ToArray();
                Assert.Equal(count, tokens.Length);
                var created = tokens.Skip(_previousTokens[seat]).ToArray();
                Assert.All(created, token => Assert.Equal(_tapped, token.IsTapped));
                _creature?.Compare(seat, created, count - _previousTokens[seat]);
            }
        }
    }

    private IEnumerable<Permanent> TokenPermanents(Player seat) => _token is null ? []
        : seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken && card.Name == _token + " Token");

    private int Tokens(Player seat) => TokenPermanents(seat).Count();
    private Player Controller(int batch) => _controllers[Math.Min(batch, _controllers.Count - 1)];
}

[Trait("Category", "Guard")]
public sealed class ParleySpellProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = "parley";
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public Task CreatesTokensBeforeDrawing() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task MakesTokensForTheSpellsController() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task RevealsAndDrawsAtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task ACopyCountsItsOwnReveal() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task ACounteredSpellDoesNotReveal() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public Task GraveyardReplacementKeepsTheDraws() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}

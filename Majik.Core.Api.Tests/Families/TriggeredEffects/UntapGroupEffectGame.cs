using System.Runtime.CompilerServices;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Untap all lands you control" and its sibling groups, with or without an additional combat phase after it (CR
/// 500.8, 701.26b): everything is tapped, then exactly the group the words name untaps. An opponent's permanents stay
/// tapped.</summary>
internal sealed class UntapGroupEffectGame : TriggeredEffectGame
{
    private const string Combat = ". After this phase, there is an additional combat phase";
    private readonly ConditionalWeakTable<TestGame, Before> _before = [];
    private readonly ConditionalWeakTable<Snapshot, After> _after = [];
    private sealed record Before(Permanent[] Cards, int Combats);
    private sealed record After(IReadOnlySet<Permanent> Tapped, int Combats);

    internal override string Id => "untap-group";

    internal override (string Trigger, string Effect) Example =>
        ("At the beginning of your end step", "untap all lands you control");

    internal override TriggeredWords? Read(string trigger, string effect) =>
        (effect.EndsWith(Combat, StringComparison.Ordinal) ? effect[..^Combat.Length] : effect)
            is "untap all lands you control" or "untap all nonland permanents you control"
            or "untap each creature you control" or "untap all creatures you control"
            ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
            : null;

    // A land and a permanent that is neither a land nor a creature, so that each group differs from the others.
    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var seat in game.Players) game.Place(seat, "Island");
        game.Place(you, "Sol Ring");
    }

    private static int Combats(TestGame game)
    {
        using var scope = game.Game.EnterScope();
        return AdditionalCombatRegistryProvider.Current.Pending;
    }

    private static Permanent[] Permanents(TestGame game) =>
        [.. game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()];

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var cards = Permanents(game);
        foreach (var card in cards.Where(card => !card.IsTapped)) card.Tap();
        _before.AddOrUpdate(game, new(cards, Combats(game)));
    }

    internal override void Observe(TestGame game, Snapshot seats) =>
        _after.AddOrUpdate(seats, new(Permanents(game).Where(card => card.IsTapped).ToHashSet(), Combats(game)));

    // Everything was tapped after the games looked, so Check says what each permanent is.
    internal override bool ChangesUnnamed(Permanent permanent) => true;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        Assert.True(_before.TryGetValue(game, out var before));
        // The cast-trigger game hands a snapshot it took itself: the board is still as the ability left it.
        if (!_after.TryGetValue(now, out var after))
        {
            Observe(game, now);
            Assert.True(_after.TryGetValue(now, out after));
        }

        var effect = words.OwnWords!;
        foreach (var card in before!.Cards.Where(card => card.IsPresentOnBattlefield))
        {
            var group = effect.StartsWith("untap all lands", StringComparison.Ordinal) ? card.HasType(CardType.Land)
                : effect.StartsWith("untap all nonland", StringComparison.Ordinal) ? !card.HasType(CardType.Land)
                : card.IsEffectivelyCreature();
            Assert.True(after!.Tapped.Contains(card) != (firings > 0 && group && card.Controller == you), card.Name);
        }

        Assert.Equal(before.Combats + (effect.EndsWith(Combat, StringComparison.Ordinal) ? firings : 0), after!.Combats);
    }
}

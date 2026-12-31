using System.Runtime.CompilerServices;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class KinshipInstructionGame : TriggerInstructionGame
{
    internal const string Example = KinshipRow.Start + "you gain 4 life";
    internal override string Id => "kinship";
    internal override IReadOnlyList<string> Words => [Example];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is AttachedDamageEventGame or AttachedCombatDamageEventGame or AttachedAttackEventGame or EnchantedPlayerAttackedEventGame
            ? "CR 301.5f, 303.4m: the source is the attachment. Kinship needs a creature source." : null;


    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        source.AddSubtype(CardSubtype.Elf);
        Stock(game, you, words);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var life = Life(game, p => p == you ? 4 : 0);
        var revealed = game.Record<CardRevealedEvent>();
        return times =>
        {
            life(times);
            Assert.Equal(times, revealed.Count(e => e.Viewers is null));
        };
    }

    internal static void Stock(TestGame game, Player you, string words)
    {
        foreach (var player in game.Players)
        {
            var name = player == you ? "Woodland Changeling" : "Forest";
            LookAndTakeEffectGame.Stock(game, player, [name]);
            if (player == you)
            {
                var library = (Zone)player.Zones.Library;
                library.ReorderLibraryTop(library.CardsView.OrderByDescending(card => card.Name == name).ToArray());
            }
            if (words.Contains("discards", StringComparison.Ordinal)) game.Place(player, "Island", ZoneType.Hand);
        }
        for (var i = 0; i < 8; i++)
        {
            game.Script(you).QueueYesNo(true);
            game.Script(you).QueueLibraryPick(offered => offered.SingleOrDefault());
        }
    }
}

internal sealed class KinshipEffectGame : TriggeredEffectGame
{
    internal override string Id => "kinship";
    internal override (string Trigger, string Effect) Example => ("At the beginning of your upkeep", KinshipInstructionGame.Example);

    private static readonly string CanonicalStart = KinshipRow.Start.Replace("this creature", "~", StringComparison.Ordinal);

    internal static bool Reads(string words) => StartOf(words) is not null;

    private static string? StartOf(string words) => words.StartsWith(CanonicalStart, StringComparison.Ordinal) ? CanonicalStart
        : words.StartsWith(KinshipRow.Start, StringComparison.Ordinal) ? KinshipRow.Start : null;

    internal override TriggeredWords? Read(string trigger, string effect) => StartOf(effect) is { } start
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect[start.Length..] }
        : null;

    private const string Flying = "each creature you control gains flying until end of turn";
    private readonly ConditionalWeakTable<TestGame, Observation> _games = new();
    private readonly ConditionalWeakTable<Permanent, Observation> _grantedFlying = new();
    private readonly FixedGroupDamageEffectGame _damage = new();

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var effect = words.OwnWords!;
        KinshipInstructionGame.Stock(game, you, effect);
        var damage = _damage.Read(words.Trigger, effect);
        if (damage is not null) _damage.Arrange(game, you, damage, source);
        _games.AddOrUpdate(game, new(you, source, game.Record<CardRevealedEvent>(), game.Record<DamageDealtEvent>(), damage));
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var watch = Watch(game);
        if (watch.Damage is { } damage) _damage.Prepare(game, damage, named);
        if (TriggeredCreatureToken.Read(words.OwnWords!) is not null)
            watch.TokensBefore = CreaturesOf(watch.Controller).Where(card => card.IsToken).ToHashSet();
        if (words.OwnWords == Flying)
            foreach (var creature in CreaturesOf(watch.Controller))
                _grantedFlying.AddOrUpdate(creature, watch);
    }

    internal override bool ChangesUnnamed(Permanent permanent) =>
        _damage.ChangesUnnamed(permanent) || _grantedFlying.TryGetValue(permanent, out _);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var watch = Watch(game);
        var reveals = watch.Reveals.Where(e => e.Viewers is null).ToArray();
        Assert.Equal(firings, reveals.Length);
        Assert.All(reveals, reveal => Assert.Equal("Woodland Changeling", reveal.Card.Name));
        if (firings == 0) return;
        var effect = words.OwnWords!;
        if (watch.Damage is { } damage)
        {
            _damage.Check(game, you, damage, named, was, now, firings);
            return;
        }

        Assert.Empty(watch.Hits);
        var source = watch.Source();
        for (var seat = 0; seat < game.Players.Count; seat++)
        {
            var opponent = game.Players[seat] != you;
            var lifeChange = effect switch
            {
                "you gain 4 life" when !opponent => 4,
                "each opponent loses 2 life" when opponent => -2,
                _ => 0,
            };
            Assert.Equal(was[seat].Life + lifeChange * firings, now[seat].Life);
            if (effect == "each opponent mills three cards")
                Assert.Equal(was[seat].Library - (opponent ? 3 * firings : 0), now[seat].Library);
            if (effect == "each opponent discards a card")
                Assert.Equal(was[seat].Hand.Count - (opponent ? firings : 0), now[seat].Hand.Count);
            if (effect == "each player discards their hand, then draws four cards")
            {
                Assert.Equal(4, now[seat].Hand.Count);
                Assert.Equal(was[seat].Library - 4 * firings, now[seat].Library);
            }
        }

        var multiplier = words.Doubler == you ? 2 : 1;
        if (TriggeredCreatureToken.Read(effect) is { } token)
            token.Compare(you, CreaturesOf(you).Where(card => card.IsToken && !watch.TokensBefore.Contains(card)),
                firings * token.Count * multiplier);
        if (source?.Zone == ZoneType.Battlefield)
        {
            if (effect == "put a +1/+1 counter on ~")
                Assert.Equal(firings * multiplier, source.Counters.Count(CounterType.PlusOnePlusOne));
            if (source is Creature creature && effect.Contains("gets +", StringComparison.Ordinal))
            {
                var boost = effect.Contains("+2/+2", StringComparison.Ordinal) ? 2 : 1;
                Assert.Equal(creature.BasePower + firings * boost, source.GetEffectivePower());
                Assert.Equal(creature.BaseToughness + firings * boost, source.GetEffectiveToughness());
                if (boost == 2)
                {
                    Assert.True(source.HasEffectiveKeyword("Flying"));
                    Assert.True(source.HasEffectiveKeyword("Vigilance"));
                }
            }
        }
        if (effect == Flying)
            Assert.All(CreaturesOf(you), creature => Assert.True(creature.HasEffectiveKeyword("Flying")));
    }

    private Observation Watch(TestGame game) =>
        _games.GetValue(game, _ => throw new InvalidOperationException("No kinship observer."));

    private static IEnumerable<Permanent> CreaturesOf(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsEffectivelyCreature());

    private sealed record Observation(Player Controller, Func<Permanent?> Source, List<CardRevealedEvent> Reveals,
        List<DamageDealtEvent> Hits, TriggeredWords? Damage)
    {
        internal HashSet<Permanent> TokensBefore { get; set; } = [];
    }
}

using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"create [a creature token]" (CR 111.2, 111.3, 111.4, 701.7a). Every token has the name, size, colours, types
/// and keywords written out beside its wording, and "you" alone gets one.</summary>
internal sealed class CreatureTokensInstructionGame : TriggerInstructionGame
{
    private const string OptionalController = "its controller may ";
    private const string May = "you may ";
    private const string OptionalToken = "you may create a 1/1 blue Merfolk Wizard creature token";
    private const string TappedBatch = "create that many tapped 2/2 black Zombie creature tokens";
    private const string AttachThen = "create a 1/1 white Soldier creature token, then attach this Equipment to it";
    private const string AttachAnd = "create a 2/2 colorless Robot artifact creature token and attach this Equipment to it";
    internal const string PaidBearer = "create a 1/1 green Elf Warrior creature token, then attach this Equipment to it";
    private const string Insects = "create that many 1/1 green Insect creature tokens with flying and deathtouch";

    private sealed record Token(int Count, string Name, int Power, int Toughness, ManaColor[] Colors, CardSubtype[] Subtypes,
        bool Artifact, string[] Keywords, bool TemporaryHaste = false, bool PerOpponent = false, bool Tapped = false);

    private static readonly Dictionary<string, Token> Wordings = new(StringComparer.Ordinal)
    {
        [OptionalToken] = new(1, "Merfolk Wizard Token", 1, 1, [ManaColor.Blue], [CardSubtype.Merfolk, CardSubtype.Wizard],
            false, []),
        ["create a 1/1 white Monk creature token with prowess"] =
            new(1, "Monk Token", 1, 1, [ManaColor.White], [CardSubtype.Monk], false, ["Prowess"]),
        ["create that many 1/1 white Monk creature tokens with prowess"] =
            new(0, "Monk Token", 1, 1, [ManaColor.White], [CardSubtype.Monk], false, ["Prowess"]),
        ["create a 2/2 green Wolf creature token"] =
            new(1, "Wolf Token", 2, 2, [ManaColor.Green], [CardSubtype.Wolf], false, []),
        ["create a 1/1 green Insect creature token"] =
            new(1, "Insect Token", 1, 1, [ManaColor.Green], [CardSubtype.Insect], false, []),
        ["create a 2/2 black Zombie creature token"] =
            new(1, "Zombie Token", 2, 2, [ManaColor.Black], [CardSubtype.Zombie], false, []),
        [TappedBatch] = new(0, "Zombie Token", 2, 2, [ManaColor.Black], [CardSubtype.Zombie], false, [], Tapped: true),
        ["create that many 1/1 green Insect creature tokens"] =
            new(0, "Insect Token", 1, 1, [ManaColor.Green], [CardSubtype.Insect], false, []),
        [Insects] = new(0, "Insect Token", 1, 1, [ManaColor.Green], [CardSubtype.Insect], false, ["Flying", "Deathtouch"]),
        ["for each opponent, you create a 2/1 black Villain creature token with menace"] =
            new(1, "Villain Token", 2, 1, [ManaColor.Black], [CardSubtype.Villain], false, ["Menace"], PerOpponent: true),
        ["create a 1/1 colorless Soldier artifact creature token"] =
            new(1, "Soldier Token", 1, 1, [], [CardSubtype.Soldier], true, []),
        ["create a 1/1 colorless Thopter artifact creature token with flying. That token gains haste until end of turn"] =
            new(1, "Thopter Token", 1, 1, [], [CardSubtype.Thopter], true, ["Flying"], TemporaryHaste: true),
        ["create a 1/1 red Elemental creature token"] =
            new(1, "Elemental Token", 1, 1, [ManaColor.Red], [CardSubtype.Elemental], false, []),
        ["create two 4/4 white and blue Angel Warrior creature tokens with flying and vigilance"] =
            new(2, "Angel Warrior Token", 4, 4, [ManaColor.White, ManaColor.Blue], [CardSubtype.Angel, CardSubtype.Warrior],
                false, ["Flying", "Vigilance"]),
    };

    internal override string Id => "creature-tokens";

    internal override bool MakesDamageCountedTokens(string words) =>
        words.StartsWith("create that many ", StringComparison.Ordinal);

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        (DeathTokenBatchEffectGame.ReadBatch(words) is { Graveyard: false } && at is not SelfDeathEventGame
            ? "CR 603.10a, 608.2h: this count is proved for a creature's own death." : null)
        ?? (MakesDamageCountedTokens(words) && at is not (PlayerDiscardsEventGame or LifeGainEventGame)
            ? at.NoDamageAmount(head)
            : null)
        ?? (words.Contains(" creature token", StringComparison.Ordinal) && at is WatchedEntryEventGame
            ? WatchedEntryEventGame.TokenEntersAgain(head) : null)
        ?? (words == ExileCreatedTokensEffectGame.VariableWords && at is not YourCastEventGame
            ? "CR 106.1, 601.2h: the instruction needs the mana paid for the actual cast." : null)
        ?? (words == AttackingTokenBatchInAGameTests.Words && at is not YouAttackEventGame
            ? "CR 508.6, 508.8: this batch is proved after its controller declares attackers and adds to their attack history." : null)
        ?? (words == OptionalToken && at is not (BecomesTappedEventGame or WatchedCombatDamageEventGame)
            ? "CR 603.5: no other event has a game of this offer yet." : null);

    internal override IReadOnlyList<string> Words =>
        [.. Wordings.Keys, AttachThen, AttachAnd, AttackingTokenBatchInAGameTests.Words,
            ExileCreatedTokensEffectGame.FixedWords, ExileCreatedTokensEffectGame.VariableWords,
            ExileCreatedTokensEffectGame.HastySacrifice, CreatedTokenFateInAGameTests.StargazerToken,
            DeathTokenBatchInAGameTests.TribbleWords, DeathTokenBatchInAGameTests.BorgWords,
            DeathTokenBatchInAGameTests.SquirrelWords, DeathTokenBatchInAGameTests.SpiritWords,
            DeathTokenBatchInAGameTests.SquidWords, DeathTokenBatchReleasedCardsInAGameTests.VampireWords];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) =>
        words is AttachThen or AttachAnd
            ? at is SelfEntryEventGame ? ["When this Equipment enters"] : []
            : base.HeadsFor(at, words);

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words.StartsWith(OptionalController, StringComparison.Ordinal))
            for (var i = 0; i < 2; i++) game.Script(you).QueueYesNo(true);
        if (words == DeathTokenBatchInAGameTests.SpiritWords
            && (head is "Whenever you cast a historic spell" or "Whenever you cast a legendary spell"
                || WatchedDepartureEventGame.WatchesReturnsToHand(head)))
            TriggerEventGame.Creature(game, you, ZoneType.Graveyard);
        if (words != DeathTokenBatchInAGameTests.SquidWords) return;
        using var scope = game.Game.EnterScope();
        source.Counters.Add(CounterType.PlusOnePlusOne, 3);
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (at is not WatchedDepartureEventGame || WatchedDepartureEventGame.WatchesReturnsToHand(head)
            || DeathTokenBatchEffectGame.ReadBatch(words) is not { Graveyard: true } batch)
            return Watch(game, you, source, words);

        var before = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
        var counts = new List<int>();
        var watchesOpponent = head.Contains("an opponent controls", StringComparison.Ordinal);
        var watchesDeath = head.EndsWith("dies", StringComparison.Ordinal);
        // The departure game resolves each trigger before causing the next departure.
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Battlefield && (!watchesDeath || move.ToZone == ZoneType.Graveyard)
                && (move.LkiController != you) == watchesOpponent && move.Card != source
                && move.Card.CardTypes.Contains(CardType.Creature))
                counts.Add(DeathTokenBatchEffectGame.GraveyardCreatures(you));
        });
        return times =>
        {
            Assert.Equal(times, counts.Count);
            batch.Compare(you, DeathTokenBatchEffectGame.Tokens(game).Where(token => !before.Contains(token)), counts.Sum());
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words.StartsWith(OptionalController, StringComparison.Ordinal)) words = words[OptionalController.Length..];
        if (words.StartsWith("you may create ", StringComparison.Ordinal)) words = words["you may ".Length..];
        var multiplier = TokenAndCounterMultiplier(you);
        if (words is AttachThen or AttachAnd or PaidBearer)
        {
            var creation = words[..words.LastIndexOf(words == AttachAnd ? " and " : ", then ", StringComparison.Ordinal)];
            var expectedBearer = TriggeredCreatureToken.Read(creation)!;
            var beforeTokens = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            return times =>
            {
                var entrants = DeathTokenBatchEffectGame.Tokens(game).Where(token => !beforeTokens.Contains(token)).ToArray();
                expectedBearer.Compare(you, entrants, times * multiplier);
                if (times == 0 || !source.IsPresentOnBattlefield) Assert.Null(source.AttachedTo);
                else Assert.Contains(source.AttachedTo, entrants);
            };
        }
        if (AttackingTokensEffectGame.TokenOf(words) is { } attacking) return WatchAttacking(game, you, attacking);
        if (QuotedTokenEvidence.Read(words) is { } quoted)
        {
            var beforeQuoted = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            return times => quoted.Check(you, DeathTokenBatchEffectGame.Tokens(game)
                .Where(token => !beforeQuoted.Contains(token)).ToArray(), times * quoted.Token.Count * multiplier);
        }
        if (DeathTokenBatchEffectGame.ReadBatch(words) is { } death)
        {
            var beforeDeathTokens = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            var savedCount = death.Graveyard ? 0
                : death.Counters ? 3 : source.PrintedPowerToughness!.Value.Power;
            return times =>
            {
                var count = death.Graveyard ? DeathTokenBatchEffectGame.GraveyardCreatures(you) : savedCount;
                death.Compare(you, DeathTokenBatchEffectGame.Tokens(game)
                    .Where(token => !beforeDeathTokens.Contains(token)), times * count);
            };
        }
        if (MakesDamageCountedTokens(words))
        {
            const string prefix = "create that many ";
            const string tapped = "tapped ";
            var description = words[prefix.Length..];
            var entersTapped = description.StartsWith(tapped, StringComparison.Ordinal);
            var printed = "create two " + (entersTapped ? description[tapped.Length..] : description);
            var quote = QuotedTokenEvidence.Read(printed);
            var creature = quote?.Token ?? TriggeredCreatureToken.Read(printed)
                ?? throw new NotSupportedException($"No token evidence for '{words}'.");
            var beforeBatch = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
            var amount = SavedCount(game, source) * multiplier;
            return times =>
            {
                var made = DeathTokenBatchEffectGame.Tokens(game).Where(token => !beforeBatch.Contains(token)).ToArray();
                var expectedCount = times > 0 ? amount : 0;
                if (quote is null) creature.Compare(you, made, expectedCount);
                else quote.Check(you, made, expectedCount);
                // CR 614.12: under an opponent's Thalia, Heretic Cathar (the replacement scenario) your creatures enter tapped.
                var heldTapped = game.Players.Any(seat => seat != you
                    && seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
                Assert.All(made, token => Assert.Equal(entersTapped || heldTapped, token.IsTapped));
            };
        }
        if (!Wordings.TryGetValue(words, out var token))
        {
            if (TriggeredCreatureToken.Read(words) is { } fixedToken)
            {
                var beforeFixed = DeathTokenBatchEffectGame.Tokens(game).ToHashSet();
                return times => fixedToken.Compare(you, DeathTokenBatchEffectGame.Tokens(game)
                    .Where(token => !beforeFixed.Contains(token)), times * fixedToken.Count * multiplier);
            }
            var usesPayment = words == ExileCreatedTokensEffectGame.VariableWords;
            var payments = usesPayment
                ? game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
                    .OfType<TriggeredAbility>().Where(firing => firing.Source == source)
                    .Select(firing => firing.TriggeringCastManaSpent!.Value).Order().ToArray()
                : [];
            return times =>
            {
                var delayed = ExileCreatedTokensEffectGame.Waiting(game, you).ToArray();
                Assert.Equal(times, delayed.Length);
                if (usesPayment) Assert.Equal(times, payments.Length);
                if (!usesPayment)
                {
                    var printed = ExileCreatedTokensEffectGame.TokenOf(words)!;
                    var actual = delayed.SelectMany(firing => firing.About.StillThere).Cast<Permanent>().ToArray();
                    ExileCreatedTokensEffectGame.CheckBatch(you, words, printed, actual, times * printed.Count);
                }
                else
                {
                    var actual = delayed.Select(firing => Assert.IsAssignableFrom<Permanent>(Assert.Single(firing.About.StillThere)))
                        .OrderBy(entrant => entrant.GetEffectivePower()).ToArray();
                    for (var index = 0; index < actual.Length; index++)
                        ExileCreatedTokensEffectGame.TokenOf(words, payments[index])!.Compare(you, [actual[index]], 1);
                }
                Assert.All(delayed, ability => ExileCreatedTokensEffectGame.CheckTiming(ability, words));
            };
        }
        Permanent[] Tokens() =>
            [.. game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken)];
        var before = Tokens().ToHashSet();
        // CR 614.1c: the replacement scenario's Thalia has an opponent's creatures enter tapped.
        var tappedByThalia = game.Players.Any(seat => seat != you
            && seat.Zones.Battlefield.CardsView.Any(card => card.Name == "Thalia, Heretic Cathar"));
        var expected = token.PerOpponent ? token.Count * (game.Players.Count - 1) : token.Count;
        return times =>
        {
            var made = Tokens().Where(card => !before.Contains(card)).ToArray();
            Assert.Equal(times * expected * multiplier, made.Length);
            Assert.All(made, card =>
            {
                Assert.Same(you, card.Controller);
                Assert.Equal(token.Name, card.Name);
                var body = Assert.IsAssignableFrom<Creature>(card);
                Assert.Equal((token.Power, token.Toughness), (body.Power, body.Toughness));
                Assert.Equal(token.Colors.Order(), card.GetEffectiveColors().Order());
                Assert.Equal(token.Subtypes, card.Subtypes);
                Assert.Equal(token.Artifact, card.CardTypes.Contains(CardType.Artifact));
                // The mutation audit both removes and adds flying (CR 111.3, 702.9).
                Assert.Equal(token.Keywords.Contains("Flying"), card.HasEffectiveKeyword("Flying"));
                Assert.All(token.Keywords, keyword => Assert.True(Majik.Core.Combat.CombatAbilities.HasKeyword(card, keyword), keyword));
                if (token.TemporaryHaste)
                {
                    Assert.True(Majik.Core.Combat.CombatAbilities.HasHaste(card));
                    Assert.DoesNotContain("Haste", card.TokenDefinition?.Keywords ?? []);
                }
                Assert.Equal(token.Tapped || tappedByThalia, card.IsTapped);
            });
        };
    }

    private static int SavedCount(TestGame game, Permanent source)
    {
        var captured = game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>()
            .Where(firing => firing.Source == source && firing.Definition?.When is
                (Majik.Core.Definitions.TriggerDef.PlayerDiscards or Majik.Core.Definitions.TriggerDef.LifeGain))
            .Sum(firing => firing.Definition!.When is Majik.Core.Definitions.TriggerDef.PlayerDiscards
                ? PlayerDiscardsEventGame.BatchSize : LifeGainEventGame.GainSize);
        return captured > 0 ? captured : HitDamage(game, source);
    }

    private static Action<int> WatchAttacking(TestGame game, Player you, TriggeredCreatureToken token)
    {
        var count = AttackingTokensEffectGame.Count(you);
        return firings =>
        {
            var entrants = you.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
            token.Compare(you, entrants, count * firings);
            Assert.All(entrants, card =>
            {
                Assert.True(card.IsTapped);
                Assert.False(Assert.IsType<Majik.Core.Combat.Attack>(game.Game.Combat?.AttackOf(card)).Declared);
            });
        };
    }

    internal override Task Finish(TestGame game, Player you) => ExileCreatedTokensEffectGame.FinishWaiting(game, you);
}

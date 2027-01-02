using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[this source] deals N damage to [a chosen target, you, that player, defending player]" (CR 120.1, 603.3d,
/// 608.2b). Each wording says what one trigger damages, and the players and creatures it does not damage are read too.
/// The source's own lines are written out beside each wording and read by nothing of the engine.</summary>
internal sealed partial class DamageInstructionGame : TriggerInstructionGame
{
    private const string Group = "this creature deals 1 damage to each creature with flying";
    private const string PowerAny = "it deals damage equal to its power to any target";
    private const string PowerOpponents = "it deals damage equal to its power to each opponent";
    private const string EachOtherOpponent = "this creature deals that much damage to each other opponent";
    private const string NamedController = "that much damage to that creature's controller";
    private const string Aimer = "this creature deals 3 damage to that spell or ability's controller";
    private static bool HitsOtherOpponents(string words) =>
        words.EndsWith("that much damage to each other opponent", StringComparison.Ordinal);

    private enum Hit
    {
        LastOpponent,
        OpposingCreature,
        OpposingPlaneswalker,
        You,
        ThatPlayer,
        AllOpponents,
        AllPlayers,
        AllOpposingCreatures,
    }

    // More than any event game triggers.
    private const int Spares = 4;

    private static readonly Dictionary<string, (int Amount, Hit On)> Wordings = new(StringComparer.Ordinal)
    {
        ["this creature deals 1 damage to any target"] = (1, Hit.LastOpponent),
        // After the source's own event, "it" is the source (CR 603.2, 608.2h).
        ["it deals 2 damage to any target"] = (2, Hit.LastOpponent),
        ["it deals that much damage to any target"] = (0, Hit.LastOpponent),
        ["it deals that much damage to target opponent or planeswalker"] = (0, Hit.LastOpponent),
        ["it deals that much damage to you"] = (0, Hit.You),
        ["it deals that much damage to each player"] = (0, Hit.AllPlayers),
        ["it deals that much damage to each creature that player controls"] = (0, Hit.AllOpposingCreatures),
        ["you may have it deal that much damage to target creature that player controls"] = (0, Hit.OpposingCreature),
        [PowerAny] = (2, Hit.LastOpponent),
        [PowerOpponents] = (2, Hit.AllOpponents),
        ["this creature deals damage to any target equal to the number of Mountains you control"] = (2, Hit.LastOpponent),
        ["this creature deals X damage to target creature, where X is the number of Mountains you control"] = (2, Hit.OpposingCreature),
        ["this creature deals 2 damage to any target"] = (2, Hit.OpposingCreature),
        ["this creature deals 2 damage to target creature"] = (2, Hit.OpposingCreature),
        ["this creature deals 1 damage to another target creature"] = (1, Hit.OpposingCreature),
        ["this creature deals 1 damage to target creature an opponent controls"] = (1, Hit.OpposingCreature),
        ["this creature deals 1 damage to up to one target creature"] = (1, Hit.OpposingCreature),
        ["this creature deals 1 damage to target creature or planeswalker"] = (1, Hit.OpposingCreature),
        ["this creature deals 1 damage to target player"] = (1, Hit.LastOpponent),
        ["this creature deals 3 damage to target opponent"] = (3, Hit.LastOpponent),
        ["this creature deals 1 damage to target player or planeswalker"] = (1, Hit.LastOpponent),
        ["this creature deals 1 damage to target opponent or planeswalker"] = (1, Hit.LastOpponent),
        ["you may have this creature deal 1 damage to any target"] = (1, Hit.LastOpponent),
        ["this creature deals 1 damage to you"] = (1, Hit.You),
        ["this creature deals 1 damage to that player"] = (1, Hit.ThatPlayer),
        [Aimer] = (3, Hit.ThatPlayer),
        ["this creature deals 1 damage to them"] = (1, Hit.ThatPlayer),
        ["this creature deals 1 damage to defending player"] = (1, Hit.ThatPlayer),
        ["it deals 1 damage to the player or planeswalker it's attacking"] = (1, Hit.ThatPlayer),
        ["this creature deals 2 damage to the player or planeswalker it's attacking"] = (2, Hit.ThatPlayer),
    };

    private readonly PerGame<Permanent[]> _victims = new();
    private readonly PerGame<int> _power = new();
    private readonly PerGame<Permanent> _planeswalker = new();

    internal override string Id => "damage";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (words == Aimer)
            return at is SelfBecomesTargetEventGame ? null : "CR 603.2: only a targeting event names the spell or ability.";
        if (HitsOtherOpponents(words) || words.EndsWith("that player controls", StringComparison.Ordinal))
        {
            if (words.EndsWith("that player controls", StringComparison.Ordinal)
                && at is WatchedCombatDamageEventGame)
                return "CR 120.7, 603.2: this damage instruction needs the source's own hit or an attached dealer.";
            return at.NoCombatDamageAmount(head) ?? at.NoNamedPlayer(head);
        }
        if (words.EndsWith("that much damage to each player", StringComparison.Ordinal))
            return head == DamageReceivedSelfEventGame.Head ? null : "CR 120.4: this group reads damage received.";
        if (words.Contains("that much damage to ", StringComparison.Ordinal) && at.NoDamageAmount(head) is { } noAmount)
            return noAmount;
        if (words is PowerAny or PowerOpponents && at is SelfCastEventGame or SelfCyclesEventGame)
            return "CR 608.2h: this instruction needs the source on the battlefield or its last known state there.";
        if (words.StartsWith("it ", StringComparison.Ordinal) && !at.ItNamesSourceFor(head)
            && !(words == PowerAny && NamesAnotherDealer(at, head))
            && !(words == "it deals 2 damage to any target" && at is AttachedAttackEventGame or ObjectAttackEventGame)
            && !(at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)
                && words is "it deals 2 damage to any target" or "it deals that much damage to any target"
                    or "it deals that much damage to target opponent or planeswalker"))
            return "CR 603.2: 'it' needs an event that refers to the source.";
        if (words.EndsWith("that player", StringComparison.Ordinal)) return at.NoNamedPlayer(head);
        if (words.EndsWith("damage to them", StringComparison.Ordinal))
            return head == EachStepEventGame.EachPlayersUpkeep ? null
                : "CR 503.1a, 603.2: this pronoun is bound to each player beginning their upkeep.";
        if (words.EndsWith("defending player", StringComparison.Ordinal)
            && at is not (SelfAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame)
            && !(at is BlockChangeEventGame && BlockChangeEventGame.NamesDefender(head)))
            return "CR 508.5: the instruction needs a defending player.";
        return words.EndsWith("the player or planeswalker it's attacking", StringComparison.Ordinal) && at is not (SelfAttackEventGame or FirstAttackEventGame or AttachedAttackEventGame or ObjectAttackEventGame)
            ? "CR 508.7a: the instruction needs one attacking creature." : null;
    }

    internal override IReadOnlyList<string> Words => [.. Wordings.Keys, Group, EachOtherOpponent];

    private static bool NamesAnotherDealer(TriggerEventGame at, string head) =>
        at is WatchedEntryEventGame or ObjectAttackEventGame or AttachedAttackEventGame
        || at is WatchedDamageEventGame && WatchedDamageEventGame.NamesCreature(head)
        || at is WatchedDepartureEventGame && head.EndsWith(" dies", StringComparison.Ordinal);

    [GeneratedRegex(@"\bdeals (\d+) damage to (target creature(?: an opponent controls)?|any target|target (?:player|opponent) or planeswalker|that player|them|you)$")]
    private static partial Regex FixedTargetDamage();

    private static (int Amount, Hit On) Read(string words)
    {
        if (Wordings.TryGetValue(words, out var example)) return example;
        if (words.Contains("that much damage to ", StringComparison.Ordinal))
        {
            if (words.EndsWith("target creature that player controls", StringComparison.Ordinal)) return (0, Hit.OpposingCreature);
            if (words.EndsWith("target planeswalker that player controls", StringComparison.Ordinal)) return (0, Hit.OpposingPlaneswalker);
            if (words.EndsWith("each creature that player controls", StringComparison.Ordinal)) return (0, Hit.AllOpposingCreatures);
            if (words.EndsWith("each player", StringComparison.Ordinal)) return (0, Hit.AllPlayers);
            if (words.EndsWith("you", StringComparison.Ordinal)) return (0, Hit.You);
            if (words.EndsWith("to that player", StringComparison.Ordinal)) return (0, Hit.ThatPlayer);
            if (words.EndsWith("to any target", StringComparison.Ordinal)
                || words.EndsWith("to target player", StringComparison.Ordinal)
                || words.EndsWith("to target opponent", StringComparison.Ordinal)
                || words.EndsWith("to target player or planeswalker", StringComparison.Ordinal)
                || words.EndsWith("to target opponent or planeswalker", StringComparison.Ordinal))
                return (0, Hit.LastOpponent);
            if (words.EndsWith("to target creature", StringComparison.Ordinal)
                || words.EndsWith("to target creature an opponent controls", StringComparison.Ordinal))
                return (0, Hit.OpposingCreature);
            throw new NotSupportedException($"Unknown counted damage recipient in '{words}'.");
        }
        if (words.Contains("damage equal to ", StringComparison.Ordinal))
        {
            if (words.EndsWith("to that player", StringComparison.Ordinal)) return (0, Hit.ThatPlayer);
            if (words.Contains(" to target creature", StringComparison.Ordinal)
                || words.EndsWith(" to up to one target creature", StringComparison.Ordinal)) return (0, Hit.OpposingCreature);
            if (words.EndsWith("to any target", StringComparison.Ordinal)) return (0, Hit.LastOpponent);
            if (words.EndsWith("to target player or planeswalker", StringComparison.Ordinal)) return (0, Hit.LastOpponent);
        }
        var printed = FixedTargetDamage().Match(words);
        Assert.True(printed.Success, words);
        var recipient = printed.Groups[2].Value switch
        {
            "target creature" or "target creature an opponent controls" => Hit.OpposingCreature,
            "that player" or "them" => Hit.ThatPlayer,
            "you" => Hit.You,
            _ => Hit.LastOpponent,
        };
        return (int.Parse(printed.Groups[1].Value, CultureInfo.InvariantCulture), recipient);
    }

    internal override void ArrangeFor(TriggerEventGame at, TestGame game, Player you, Permanent source, string head, string words) =>
        Arrange(game, you, source, head, words, NamesAnotherDealer(at, head));

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        Arrange(game, you, source, head, words, anotherDealer: false);

    private void Arrange(TestGame game, Player you, Permanent source, string head, string words, bool anotherDealer)
    {
        if (FixedGroupDamageWords.Read(words) is { } group)
        {
            group.Arrange(game, you, onlyFlyers: words == Group);
            return;
        }
        if (HitsOtherOpponents(words) || words.EndsWith(NamedController, StringComparison.Ordinal)) return;
        if (words.Contains("equal to its power", StringComparison.Ordinal))
            _power[game] = anotherDealer ? 1 : Math.Max(0, source.GetEffectivePower());
        if (words.Contains("equal to that creature's power", StringComparison.Ordinal))
            _power[game] = 1;
        if (words.Contains("equal to that spell's mana value", StringComparison.Ordinal))
            _power[game] = ValueObjects.ManaCost.Parse(CastSpells.Of(head).Match!.Cost).TotalValue;
        var (_, on) = Read(words);
        if (words.Contains("Mountains you control", StringComparison.Ordinal))
        {
            game.Place(you, "Mountain");
            game.Place(you, "Mountain");
        }
        var foe = game.Players.Last(seat => seat != you);
        // Creatures of a side no head watches; a creature of yours too, so "an opponent controls" has one to refuse.
        var flying = words.Contains("with flying", StringComparison.Ordinal);
        _victims[game] = [Victim(game, foe, flying), Victim(game, foe, flying)];
        if (on == Hit.OpposingCreature)
        {
            var expected = _victims[game][0];
            var upToOne = words.EndsWith("to up to one target creature", StringComparison.Ordinal);
            // A mutant that targets your creature can hit a decoy without starting a new damage-received trigger.
            var friendly = words.EndsWith(" an opponent controls", StringComparison.Ordinal) ? Victim(game, you, flying) : null;
            for (var i = 0; i < Spares; i++)
                game.Script(you).QueueTargetChoice(request =>
                {
                    if (upToOne) Assert.Equal((0, 1), (request.MinTargets, request.MaxTargets));
                    return friendly is null || request.LegalCandidates.Contains(expected) ? [expected]
                        : request.LegalCandidates.Contains(friendly) ? [friendly] : [.. request.LegalCandidates.Take(request.MinTargets)];
                });
        }
        else if (on == Hit.OpposingPlaneswalker)
        {
            var definition = CardDefinition.Planeswalker("Fixture Planeswalker", "", 20).Build();
            var walker = (Permanent)game.Place(foe, DefinitionBuild.Build(definition, foe));
            _planeswalker[game] = walker;
            for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([walker]);
        }
        else if (on == Hit.LastOpponent)
            for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([foe]);
    }

    // Tough enough that no number of triggers kills it.
    private static Permanent Victim(TestGame game, Player owner, bool flying)
    {
        var card = CardDefinition.Creature("Fixture Bulwark", "", 1, 20);
        if (flying) card.WithKeyword("Flying");
        return (Permanent)game.Place(owner, DefinitionBuild.Build(card.Build(), owner));
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
        => Watch(game, you, source, words, readsCurrentSource: false);

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words) => Watch(game, you, source, words,
            readsCurrentSource: !NamesAnotherDealer(at, head) && source.IsPresentOnBattlefield,
            // After "you control", whoever aimed is you.
            named: words == Aimer && head == SelfBecomesTargetEventGame.Friendly ? you
                : at is ObjectAttackEventGame && head != ObjectAttackEventGame.Yours
                && (words.EndsWith("defending player", StringComparison.Ordinal) || words.EndsWith("it's attacking", StringComparison.Ordinal))
                ? you : null);

    private Action<int> Watch(TestGame game, Player you, Permanent source, string words, bool readsCurrentSource,
        Player? named = null)
    {
        if (FixedGroupDamageWords.Read(words) is { } group) return group.Watch(game, you, source);
        if (HitsOtherOpponents(words)) return WatchHit(game, you, source);
        if (words.EndsWith(NamedController, StringComparison.Ordinal))
        {
            var expected = game.Players.Last(seat => seat != you);
            var damage = HitDamage(game, source);
            return Life(game, seat => seat == expected ? -damage : 0);
        }
        var (amount, on) = Read(words);
        if (words.Contains("the number of Mountains you control", StringComparison.Ordinal))
            amount = you.Zones.Battlefield.CardsView.Count(card => CurrentCharacteristics.HasSubtype(card, CardSubtype.Mountain));
        var captured = words.Contains("that much damage", StringComparison.Ordinal);
        if (captured) amount = HitDamage(game, source);
        if (readsCurrentSource && words.Contains("equal to its power", StringComparison.Ordinal))
            amount = Math.Max(0, source.GetEffectivePower());
        else if (words.Contains("damage equal to ", StringComparison.Ordinal) && !words.Contains("the number of ", StringComparison.Ordinal))
            amount = _power[game];
        var foe = game.Players.Last(seat => seat != you);
        var victims = _victims[game];
        var unhit = game.Players.Where(seat => seat != foe)
            .SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Select(creature => (creature, creature.MarkedDamage)).ToArray();
        var lives = game.Players.Select(seat => (seat, seat.LifeTotal)).ToArray();
        var marked = victims.Select(victim => victim.MarkedDamage).ToArray();
        return times =>
        {
            var damaged = on switch
            {
                Hit.LastOpponent => foe,
                Hit.ThatPlayer => named ?? foe,
                Hit.You => you,
                _ => null,
            };
            var expected = times == 0 ? 0 : captured ? amount : times * amount;
            // A combat head reads the board inside combat on one side of its damage, so only the ability's changes show.
            foreach (var (seat, life) in lives)
                Assert.Equal(life - (seat == damaged || on == Hit.AllPlayers || on == Hit.AllOpponents && seat != you ? expected : 0), seat.LifeTotal);
            Assert.Equal(marked[0] + (on is Hit.OpposingCreature or Hit.AllOpposingCreatures ? expected : 0), victims[0].MarkedDamage);
            Assert.Equal(marked[1] + (on == Hit.AllOpposingCreatures ? expected : 0), victims[1].MarkedDamage);
            if (on == Hit.AllOpposingCreatures)
                Assert.All(unhit, entry => Assert.Equal(entry.MarkedDamage, entry.creature.MarkedDamage));
            if (on == Hit.OpposingPlaneswalker)
                Assert.Equal(20 - expected, _planeswalker[game].Counters.Count(CounterType.Loyalty));
        };
    }

    private static Action<int> WatchHit(TestGame game, Player you, Permanent source)
    {
        var firings = game.Services.Stack.GetAll().Concat(game.Services.Triggers.WaitingOrDelayed)
            .OfType<TriggeredAbility>().Where(firing => firing.Source == source).ToArray();
        Assert.NotEmpty(firings);
        var before = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal)).ToArray();
        return times =>
        {
            Assert.Equal(times, firings.Length);
            foreach (var (seat, life) in before)
            {
                var damage = seat == you ? 0 : firings.Where(firing => firing.TriggeringPlayer != seat)
                    .Sum(firing => firing.TriggeringAmount ?? throw new InvalidOperationException("A hit must supply its damage."));
                Assert.Equal(life - damage, seat.LifeTotal);
            }
        };
    }
}

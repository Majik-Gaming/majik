using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"[this source] deals N damage to [a chosen target, you, that player, defending player]" (CR 120.1, 603.3d,
/// 608.2b). Each wording says what one trigger damages, and the players and creatures it does not damage are read too.
/// The source's own lines are written out beside each wording and read by nothing of the engine.</summary>
internal sealed partial class DamageInstructionGame : TriggerInstructionGame
{
    private const string PowerAny = "it deals damage equal to its power to any target";
    private const string PowerOpponents = "it deals damage equal to its power to each opponent";
    private const string EachOtherOpponent = "this creature deals that much damage to each other opponent";

    private enum Hit
    {
        LastOpponent,
        OpposingCreature,
        You,
        ThatPlayer,
        AllOpponents,
    }

    // More than any event game triggers.
    private const int Spares = 4;

    private static readonly Dictionary<string, (int Amount, Hit On)> Wordings = new(StringComparer.Ordinal)
    {
        ["this creature deals 1 damage to any target"] = (1, Hit.LastOpponent),
        // After the source's own event, "it" is the source (CR 603.2, 608.2h).
        ["it deals 2 damage to any target"] = (2, Hit.LastOpponent),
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
        ["this creature deals 1 damage to them"] = (1, Hit.ThatPlayer),
        ["this creature deals 1 damage to defending player"] = (1, Hit.ThatPlayer),
        ["it deals 1 damage to the player or planeswalker it's attacking"] = (1, Hit.ThatPlayer),
        ["this creature deals 2 damage to the player or planeswalker it's attacking"] = (2, Hit.ThatPlayer),
    };

    private readonly PerGame<Permanent[]> _victims = new();
    private readonly PerGame<int> _power = new();

    internal override string Id => "damage";

    internal override string? Excludes(TriggerEventGame at, string head, string words)
    {
        if (words == EachOtherOpponent)
            return at.NoCombatDamageAmount(head) ?? at.NoNamedPlayer(head);
        if (words is PowerAny or PowerOpponents && at is not (SelfDeathEventGame or SelfLeavesEventGame or SelfEntryOrDeathEventGame))
            return "CR 603.10a, 608.2h: this wording is read with the departed source as its antecedent.";
        if (words.StartsWith("it ", StringComparison.Ordinal) && !at.ItNamesSource)
            return "CR 603.2: 'it' needs an event that refers to the source.";
        if (words.EndsWith("that player", StringComparison.Ordinal)) return at.NoNamedPlayer(head);
        if (words.EndsWith("damage to them", StringComparison.Ordinal))
            return head == EachStepEventGame.EachPlayersUpkeep ? null
                : "CR 503.1a, 603.2: this pronoun is bound to each player beginning their upkeep.";
        if (words.EndsWith("defending player", StringComparison.Ordinal) && at is not (SelfAttackEventGame or AttachedAttackEventGame))
            return "CR 508.5: the instruction needs a defending player.";
        return words.EndsWith("the player or planeswalker it's attacking", StringComparison.Ordinal) && at is not SelfAttackEventGame
            ? "CR 508.7a: the instruction needs the source's own attack." : null;
    }

    internal override IReadOnlyList<string> Words => [.. Wordings.Keys, EachOtherOpponent];

    [GeneratedRegex(@"\bdeals (\d+) damage to (target creature(?: an opponent controls)?|any target|target opponent or planeswalker|that player|them|you)$")]
    private static partial Regex FixedTargetDamage();

    private static (int Amount, Hit On) Read(string words)
    {
        if (Wordings.TryGetValue(words, out var example)) return example;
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

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words == EachOtherOpponent) return;
        if (words is PowerAny or PowerOpponents) _power[game] = Math.Max(0, source.GetEffectivePower());
        var (_, on) = Read(words);
        if (words.Contains("Mountains you control", StringComparison.Ordinal))
        {
            game.Place(you, "Mountain");
            game.Place(you, "Mountain");
        }
        var foe = game.Players.Last(seat => seat != you);
        // Creatures of a side no head watches; a creature of yours too, so "an opponent controls" has one to refuse.
        _victims[game] = [Victim(game, foe), Victim(game, foe)];
        if (on == Hit.OpposingCreature)
        {
            var expected = _victims[game][0];
            if (words.EndsWith(" an opponent controls", StringComparison.Ordinal))
            {
                // A mutant that targets your creature can hit a decoy without starting a new damage-received trigger.
                var friendly = Victim(game, you);
                for (var i = 0; i < Spares; i++) game.Script(you).QueueTargetChoice(request =>
                    request.LegalCandidates.Contains(expected) ? [expected]
                    : request.LegalCandidates.Contains(friendly) ? [friendly] : [.. request.LegalCandidates.Take(request.MinTargets)]);
            }
            else
                for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([expected]);
        }
        else if (on == Hit.LastOpponent)
            for (var i = 0; i < Spares; i++) game.Script(you).QueueTargets([foe]);
    }

    // Tough enough that no number of triggers kills it.
    private static Permanent Victim(TestGame game, Player owner) => (Permanent)game.Place(owner,
        (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Bulwark", "", 1, 20).Build(), owner));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words == EachOtherOpponent) return WatchHit(game, you, source);
        var (amount, on) = Read(words);
        if (words is PowerAny or PowerOpponents) amount = _power[game];
        var foe = game.Players.Last(seat => seat != you);
        var victims = _victims[game];
        var lives = game.Players.Select(seat => (seat, seat.LifeTotal)).ToArray();
        var marked = victims.Select(victim => victim.MarkedDamage).ToArray();
        return times =>
        {
            var damaged = on switch
            {
                Hit.LastOpponent or Hit.ThatPlayer => foe,
                Hit.You => you,
                _ => null,
            };
            // A combat head reads the board inside combat on one side of its damage, so only the ability's changes show.
            foreach (var (seat, life) in lives)
                Assert.Equal(life - (seat == damaged || on == Hit.AllOpponents && seat != you ? times * amount : 0), seat.LifeTotal);
            Assert.Equal(marked[0] + (on == Hit.OpposingCreature ? times * amount : 0), victims[0].MarkedDamage);
            Assert.Equal(marked[1], victims[1].MarkedDamage);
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

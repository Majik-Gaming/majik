using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The source, whatever it was, has only the new card type, and a creature form its size and creature type
/// (CR 205.1a, 613.1d, 613.4b).</summary>
internal sealed class BecomeFormInstructionGame : TriggerInstructionGame
{
    private const string Enchantment = "this permanent becomes an enchantment";
    private const string Beast = "this permanent becomes a 3/3 Beast creature";
    private const string Sized = "this creature has base power and toughness 4/4 until end of turn";
    private readonly PerGame<Permanent> _target = new();
    private readonly PerGame<ObjectRef> _source = new();
    private readonly PerGame<(Permanent Affected, Permanent Unaffected)> _group = new();
    private const string OpposingGroup = "each creature target opponent controls loses all abilities, becomes a ";

    internal override string Id => "become-form";
    internal override IReadOnlyList<string> Words => [Enchantment, Beast, Sized];

    internal override IEnumerable<string> HeadsFor(TriggerEventGame at, string words) => words != Sized
        ? base.HeadsFor(at, words)
        : at is YourCastEventGame ? ["Whenever you cast a noncreature spell"] : [];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        new InstructionGame(words).FormTarget is null ? at.CannotChangeSource : null;

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        if (words.StartsWith(OpposingGroup, StringComparison.Ordinal))
        {
            var foe = Opponents(game, you)[^1];
            _group[game] = ((Permanent)game.Place(foe, "Air Elemental"), (Permanent)game.Place(you, "Air Elemental"));
            for (var i = 0; i < 4; i++) game.Script(you).QueueTargets([foe]);
            return;
        }
        if (words.Contains("base toughness becomes equal to 1 plus the number of creature cards in your graveyard",
            StringComparison.Ordinal))
        {
            game.Place(you, "Craw Wurm", ZoneType.Graveyard);
            game.Place(you, "Air Elemental", ZoneType.Graveyard);
            game.Place(you, "Sol Ring", ZoneType.Graveyard);
            game.Place(Opponents(game, you)[^1], "Craw Wurm", ZoneType.Graveyard);
        }
        var noun = new InstructionGame(words).FormTarget;
        if (noun is null) return;
        _source[game] = source.Ref;
        var target = _target[game] = noun switch
        {
            "creature defending player controls" => (Permanent)game.Place(Opponents(game, you)[^1], "Air Elemental"),
            "artifact or creature" => (Permanent)game.Place(you, "Sol Ring"),
            "artifact you control" => (Permanent)game.Place(you, "Sol Ring"),
            _ => new InstructionGame(words).PutTarget(game, you, 0),
        };
        for (var i = 0; i < 4; i++)
            game.Script(you).QueueTargetChoice(request =>
            {
                if (words.Contains("up to one other target ", StringComparison.Ordinal))
                    Assert.DoesNotContain(source, request.LegalCandidates);
                return request.LegalCandidates.Contains(target) ? [target] : [];
            });
    }

    internal override Action<int> WatchFor(TriggerEventGame at, TestGame game, Player you, Permanent source,
        string head, string words)
    {
        if (words.StartsWith(OpposingGroup, StringComparison.Ordinal))
        {
            var (affected, unaffected) = _group[game];
            var size = InstructionGame.WatchBaseSize(affected, words);
            var subtype = words[OpposingGroup.Length..].Split(' ')[0];
            return times =>
            {
                size(times);
                Assert.Equal(times == 0, affected.HasEffectiveKeyword("Flying"));
                Assert.Contains(CardSubtype.Elemental, CurrentCharacteristics.Subtypes(affected));
                Assert.Equal(times > 0, CurrentCharacteristics.Subtypes(affected).Any(type => type.ToString() == subtype));
                Assert.True(unaffected.HasEffectiveKeyword("Flying"));
                Assert.Equal((4, 4), (unaffected.GetEffectivePower(), unaffected.GetEffectiveToughness()));
            };
        }
        if (new InstructionGame(words).FormTarget is not null)
        {
            var target = _target[game];
            if (words.Contains("equal to this creature's power and toughness", StringComparison.Ordinal)
                || words.Contains("equal to ~'s power and toughness", StringComparison.Ordinal))
            {
                var size = source.IsPresentOnBattlefield ? (source.GetEffectivePower(), source.GetEffectiveToughness())
                    : game.Game.LastKnown(_source[game]) is { Status: var status } ? (status.Power, status.Toughness)
                    : throw new InvalidOperationException("The attacking creature must have last known characteristics.");
                return times =>
                {
                    if (times > 0) Assert.Equal(size, (target.GetEffectivePower(), target.GetEffectiveToughness()));
                };
            }
            var check = InstructionGame.WatchBaseSize(target, words);
            if (!source.IsPresentOnBattlefield
                && (words.Contains("this creature remains on the battlefield", StringComparison.Ordinal)
                    || words.Contains("~ remains on the battlefield", StringComparison.Ordinal)))
                return _ => check(0);
            var hadFlying = target.HasEffectiveKeyword("Flying");
            var hadCreature = CurrentCharacteristics.HasType(target, CardType.Creature);
            return times =>
            {
                check(times);
                if (words.Contains("loses all abilities", StringComparison.Ordinal))
                    Assert.Equal(times == 0 && hadFlying, target.HasEffectiveKeyword("Flying"));
                if (words.Contains("becomes an artifact creature", StringComparison.Ordinal))
                    Assert.Equal(times > 0 || hadCreature, CurrentCharacteristics.HasType(target, CardType.Creature));
            };
        }
        if (words.Contains("equal to that creature's power", StringComparison.Ordinal) && at is BlockChangeEventGame)
        {
            var partner = SelfMeetsCreatureInCombatEventGame.NamedCreature(game, source);
            var size = (partner.GetEffectivePower(), partner.GetEffectiveToughness());
            return times =>
            {
                if (times > 0 && source.IsPresentOnBattlefield)
                    Assert.Equal(size, (source.GetEffectivePower(), source.GetEffectiveToughness()));
            };
        }
        if (words.Contains("equal to that creature's power", StringComparison.Ordinal) && at is WatchedEntryEventGame)
        {
            var kept = (source.GetEffectivePower(), source.GetEffectiveToughness());
            // The watched entrant is a 1/4. Only the fields in the instruction take its values (CR 608.2h, 613.4b).
            var expected = (1, words.Contains("power and toughness", StringComparison.Ordinal) ? 4 : kept.Item2);
            return times =>
            {
                if (source.IsPresentOnBattlefield)
                    Assert.Equal(times > 0 ? expected : kept, (source.GetEffectivePower(), source.GetEffectiveToughness()));
            };
        }
        if (words.Contains("base toughness becomes equal to 1 plus the number of creature cards in your graveyard",
            StringComparison.Ordinal))
        {
            var kept = (source.GetEffectivePower(), source.GetEffectiveToughness());
            var identity = source.Ref;
            var present = source.IsPresentOnBattlefield;
            // CR 400.7: nothing is set if the old source has left. The card in its new zone retains its printed size.
            return times => Assert.Equal(times > 0 && present && source.Ref == identity ? (kept.Item1, 3) : kept,
                (source.GetEffectivePower(), source.GetEffectiveToughness()));
        }
        return Watch(game, you, source, words);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        if (words != Enchantment && words != Beast)
            return InstructionGame.WatchBaseSize(source, words);
        var identity = source.Ref;
        var kept = CurrentCharacteristics.Types(source).Order().ToArray();
        return times =>
        {
            if (!source.IsPresentOnBattlefield || source.Ref != identity) return;
            if (times == 0)
            {
                Assert.Equal(kept, CurrentCharacteristics.Types(source).Order().ToArray());
                return;
            }

            Assert.Equal([words == Beast ? CardType.Creature : CardType.Enchantment], CurrentCharacteristics.Types(source));
            if (words != Beast) return;
            Assert.Contains(CardSubtype.Beast, CurrentCharacteristics.Subtypes(source));
        };
    }
}

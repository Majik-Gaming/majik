using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The instruction's choices and observations, independent of the frame that read it.</summary>
internal sealed partial record InstructionGame(string Words)
{
    [GeneratedRegex(@"^(You lose|Each player loses|Each opponent loses|That player loses|They lose|Target player loses|Target opponent loses) ([0-9]+) life$", RegexOptions.IgnoreCase)]
    private static partial Regex LossWords();

    [GeneratedRegex(@"^(You(?: may)? gain|Each player gains|Each opponent gains|Target player gains|Target opponent gains) ([0-9]+) life$", RegexOptions.IgnoreCase)]
    private static partial Regex GainWords();

    internal DamageShieldWords? DamageShield => DamageShieldWords.Read(Words);
    internal bool IsGain => GainWords().IsMatch(Words);
    internal bool IsTargetLoss => TargetsPlayer && LossWords().IsMatch(Words);
    internal bool IsEachLoss => Words.StartsWith("each player loses ", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^.+ deals ([0-9]+) damage to each opponent$")]
    private static partial Regex DamageWords();

    [GeneratedRegex(@" with power ([0-9]+) or greater$")]
    private static partial Regex PowerWords();

    internal bool Regenerates => Words.StartsWith("regenerate ", StringComparison.OrdinalIgnoreCase);
    internal bool TargetsPlayer => TargetsOpponent || Words.StartsWith("target player ", StringComparison.OrdinalIgnoreCase)
        || TopOrderObserver.TargetsPlayer(Words)
        || Words.Contains(" damage to each ", StringComparison.Ordinal)
        && Words.EndsWith(" target player controls", StringComparison.Ordinal);
    internal bool TargetsOpponent => Words.StartsWith("target opponent ", StringComparison.OrdinalIgnoreCase)
        || TopOrderObserver.TargetsOpponent(Words);
    internal LibraryMoveObserver? LibraryMove => LibraryMoveObserver.Read(Words);
    internal bool DealsDamage => DamageWords().IsMatch(Words);
    internal CountDamageWords? CountedDamage => Words.Contains(" damage", StringComparison.Ordinal) ? CountDamageWords.Read(Words) : null;
    internal DiscardInstructionGame? Discarding => DiscardInstructionGame.Read(Words);
    internal SacrificeInstructionGame? Sacrificing => SacrificeInstructionGame.Read(Words);

    internal FixedKeywordWords? Keyword => FixedKeywordWords.Read(Words);
    private const string GainsProtection = " gains protection from ";

    [GeneratedRegex(@"(?i:target) (?<noun>.+?) gains protection from (?<quality>[a-z ]*?the color) of your choice until end of turn$")]
    private static partial Regex ChosenProtectionWords();

    [GeneratedRegex(@"(?i:target) (?<noun>.+?) becomes (?<type>an artifact|an enchantment) in addition to its other types until end of turn$")]
    private static partial Regex TypeGainWords();

    [GeneratedRegex(@"(?i:target) (?<noun>[a-z ]*?land[a-z ]*?) becomes a (?<p>\d+)/(?<t>\d+) [^.]*?creature(?: with (?<with>[a-z ,]+?))? until end of turn$")]
    private static partial Regex LandAnimationWords();

    internal bool GrantsChosenProtection => ChosenProtectionWords().IsMatch(Words);
    /// <summary>The five colors, and one more where the words add colorless or artifacts to them (CR 702.16a).</summary>
    internal int ProtectionChoices => ChosenProtectionWords().Match(Words).Groups["quality"].Value == "the color" ? 5 : 6;
    internal bool AnimatesLand => LandAnimationWords().IsMatch(Words);
    internal bool AddsABlock => Words.Equals("This creature can block an additional creature this turn", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"^Create a (?<name>[A-Za-z ]+) Role token attached to (?:up to one )?(?:another )?target (?<host>creature(?: you control)?)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RoleWords();

    internal bool CreatesRole => RoleWords().IsMatch(Words);

    internal bool SwitchesPowerAndToughness => ReadsSwitch(Words);

    private static bool ReadsSwitch(string words) => words.StartsWith("Switch ", StringComparison.OrdinalIgnoreCase)
        && words.EndsWith(" power and toughness until end of turn", StringComparison.Ordinal);

    internal string? PermanentTarget => SwitchesPowerAndToughness && Words.StartsWith("Switch target creature's ", StringComparison.Ordinal)
        ? "creature" : FormTarget ?? (ColorChangeWitness.Read(Words) is { TargetsOnlySpell: false, Target: { } target }
        ? target == "spell or permanent" ? "permanent" : target
        : AttachmentTarget ?? Keyword?.Target ?? (
        RoleWords().Match(Words) is { Success: true } role ? role.Groups["host"].Value :
        ChosenProtectionWords().Match(Words) is { Success: true } protection ? protection.Groups["noun"].Value
        // A permanent that is not an artifact yet, so that becoming one is seen.
        : TypeGainWords().Match(Words) is { Success: true } gained
            ? gained.Groups["noun"].Value is "permanent" or "nonland permanent" ? "creature" : gained.Groups["noun"].Value
        : LandAnimationWords().Match(Words) is { Success: true } animation ? animation.Groups["noun"].Value
        : Regenerates && Words.Contains("target ", StringComparison.Ordinal) ? Words[(Words.IndexOf("target ", StringComparison.Ordinal) + 7)..] : null));

    // The color every game picks, and the one that must then protect (CR 702.16a).
    internal static void QueueColor(TestGame game, Player you) =>
        game.Script(you).QueueChoice(options => [.. options.Where(option => option.ToString() == "Red")]);

    internal static InstructionGame? Read(string words) => words.StartsWith("regenerate ", StringComparison.OrdinalIgnoreCase)
        || ColorChangeWitness.Read(words) is not null
        || !words.StartsWith("you ", StringComparison.OrdinalIgnoreCase) && GainWords().IsMatch(words)
        || DamageShieldWords.Read(words) is not null
        || LossWords().IsMatch(words) || DamageWords().IsMatch(words) || FixedKeywordWords.Read(words) is not null
        || RoleWords().IsMatch(words) || PredefinedTokenWords.Read(words) is not null || QualifiedLibrarySearchObserver.Reads(words)
        || words.Contains(" damage", StringComparison.Ordinal) && CountDamageWords.Read(words) is not null
        || words.Contains(GainsProtection, StringComparison.Ordinal) && ChosenProtectionWords().IsMatch(words)
        || words.Contains(" becomes ", StringComparison.Ordinal) && (TypeGainWords().IsMatch(words) || LandAnimationWords().IsMatch(words))
        || TopTakeObserver.Reads(words) || TopOrderObserver.Reads(words) || LookAssignmentsObserver.Reads(words)
        || words.Equals("This creature can block an additional creature this turn", StringComparison.OrdinalIgnoreCase)
        || SacrificeInstructionGame.Read(words) is not null
            ? new(words) : null;

    internal static Player Opponent(TestGame game, Player you) => game.Players.Last(seat => seat != you);

    internal int LifeDelta(Player you, Player seat, Player? chosen)
    {
        if (DamageWords().Match(Words) is { Success: true } damage)
            return seat == you ? 0 : -Number(damage, 1);
        if (GainWords().Match(Words) is { Success: true } gain)
        {
            var gains = gain.Groups[1].Value.ToLowerInvariant() switch
            {
                "you gain" or "you may gain" => seat == you,
                "each player gains" => true,
                "each opponent gains" => seat != you,
                _ => seat == chosen,
            };
            return gains ? Number(gain, 2) : 0;
        }
        if (LossWords().Match(Words) is not { Success: true } loss) return 0;
        var loses = loss.Groups[1].Value.ToLowerInvariant() switch
        {
            "you lose" => seat == you,
            "each opponent loses" => seat != you,
            "each player loses" => true,
            _ => seat == chosen,
        };
        return loses ? -Number(loss, 2) : 0;
    }

    private static int Number(Match match, int group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);

    internal Permanent PutTarget(TestGame game, Player you, int offset)
    {
        if (SwitchesPowerAndToughness) return (Permanent)game.Place(Opponent(game, you), "Storm Crow");
        var noun = PermanentTarget!;
        var control = noun.EndsWith(" you control", StringComparison.Ordinal);
        if (control) noun = noun[..^" you control".Length];
        if (noun.EndsWith(" an opponent controls", StringComparison.Ordinal))
            noun = noun[..^" an opponent controls".Length];
        if (noun == "creature with flying")
            return (Permanent)game.Place(control ? you : Opponent(game, you), "Air Elemental");
        if (noun == "attacking creature")
            return (Permanent)game.Place(Opponent(game, you), "Hill Giant");
        var power = PowerWords().Match(noun);
        var counter = noun.EndsWith(" with a +1/+1 counter on it", StringComparison.Ordinal);
        if (power.Success) noun = noun[..power.Index];
        if (counter) noun = noun[..^" with a +1/+1 counter on it".Length];
        var types = noun.Replace(", or ", " or ", StringComparison.Ordinal).Replace(", ", " or ", StringComparison.Ordinal);
        var target = TapNouns.Fodder(game, control ? you : Opponent(game, you), types, offset);
        if (power.Success) target.Counters.Add(CounterType.PlusOnePlusOne, Number(power, 1) - target.GetEffectivePower());
        if (counter) target.Counters.Add(CounterType.PlusOnePlusOne);
        return target;
    }

    internal bool MillPick => ReadsMillPick(Words);

    private static bool ReadsMillPick(string words) => words.StartsWith("mill ", StringComparison.OrdinalIgnoreCase)
        && words.Contains(" from among ", StringComparison.Ordinal);

    internal Action<int> Watch(TestGame game, Player you, Permanent? source, object? chosen)
    {
        if (SwitchesPowerAndToughness)
            return SwitchPowerAndToughnessInstructionGame.WatchBoard(game, card =>
                Words.StartsWith("Switch each creature's ", StringComparison.Ordinal) ? card.IsEffectivelyCreature()
                    : card == (chosen as Permanent ?? source));
        if (MillPick) return MillHandWitness.Watch(game, you, Words);
        if (ColorChangeWitness.Read(Words) is { } color)
        {
            var affected = chosen ?? (Words.StartsWith("enchanted ", StringComparison.OrdinalIgnoreCase) ? source?.AttachedTo : source);
            if (affected is null) return times => Assert.Equal(0, times);
            var watch = color.Watch(affected);
            return times => Assert.Equal(watch.Expected(times), watch.Seen());
        }
        if (BecomesEnchantment) return WatchBecomeEnchantment(source!);
        if (chosen is Permanent measured && source is not null && ReadsTargetPower().IsMatch(Words))
        {
            var kept = (source.GetEffectivePower(), source.GetEffectiveToughness());
            var power = measured.GetEffectivePower();
            return times =>
            {
                if (source.IsPresentOnBattlefield)
                    Assert.Equal(times > 0 ? (power, kept.Item2) : kept,
                        (source.GetEffectivePower(), source.GetEffectiveToughness()));
            };
        }
        if (SetsBaseSize(Words)) return WatchBaseSize(chosen as Permanent ?? source!, Words);
        if (DamageShield is { } shield) return shield.Watch(game, you, source, chosen);
        if (RoleWords().Match(Words) is { Success: true } role)
        {
            var entrants = game.Record<CardMovedEvent>();
            return times =>
            {
                var auras = entrants.Where(move => move.ToZone == ZoneType.Battlefield
                    && move.Card is Permanent { IsToken: true }).Select(move => (Permanent)move.Card).ToArray();
                Assert.Equal(times, auras.Length);
                Assert.All(auras.Where(aura => aura.IsPresentOnBattlefield), aura =>
                {
                    Assert.Equal(role.Groups["name"].Value, aura.Name);
                    Assert.Same(you, aura.Owner);
                    Assert.Same(chosen, aura.AttachedTo);
                });
            };
        }
        if (AttachmentTarget is not null)
        {
            var target = Assert.IsAssignableFrom<Permanent>(chosen);
            var old = Assert.IsAssignableFrom<Permanent>(source!.AttachedTo);
            return times => Assert.Same(times > 0 ? target : source.IsPresentOnBattlefield ? old : null, source.AttachedTo);
        }
        if (CountedDamage is { } counted)
        {
            var hits = game.Record<DamageDealtEvent>();
            return times =>
            {
                var amount = counted.Amount(game, you, source);
                var expected = amount == 0 ? [] : Enumerable.Range(0, times).SelectMany(_ =>
                    counted.Recipients(game, you, chosen).Select(target => CountDamageWords.Receipt(target, amount)));
                Assert.Equal(expected.Order(StringComparer.Ordinal),
                    hits.Select(CountDamageWords.FromPacket).Order(StringComparer.Ordinal));
                Assert.All(hits, hit => Assert.Same(source, hit.SourceCard));
            };
        }
        if (GrantsChosenProtection)
        {
            var target = Assert.IsAssignableFrom<Permanent>(chosen);
            Assert.False(Protection.HasProtectionFromColor(target, ManaColor.Red));
            return times => Assert.Equal(times > 0, Protection.HasProtectionFromColor(target, ManaColor.Red));
        }
        if (TypeGainWords().Match(Words) is { Success: true } gain)
        {
            var type = gain.Groups["type"].Value.EndsWith("artifact", StringComparison.Ordinal) ? CardType.Artifact : CardType.Enchantment;
            var target = Assert.IsAssignableFrom<Permanent>(chosen);
            var kept = CurrentCharacteristics.Types(target).ToArray();
            Assert.DoesNotContain(type, kept);
            // CR 205.1b: it keeps what it was.
            return times =>
            {
                Assert.Equal(times > 0, CurrentCharacteristics.HasType(target, type));
                Assert.All(kept, was => Assert.True(CurrentCharacteristics.HasType(target, was)));
            };
        }
        if (LandAnimationWords().Match(Words) is { Success: true } animated)
        {
            var target = Assert.IsAssignableFrom<Permanent>(chosen);
            Assert.False(CurrentCharacteristics.HasType(target, CardType.Creature));
            return times =>
            {
                Assert.Equal(times > 0, CurrentCharacteristics.HasType(target, CardType.Creature));
                Assert.True(CurrentCharacteristics.HasType(target, CardType.Land));
                if (times == 0) return;
                Assert.Equal(int.Parse(animated.Groups["p"].ValueSpan, CultureInfo.InvariantCulture), target.GetEffectivePower());
                Assert.Equal(int.Parse(animated.Groups["t"].ValueSpan, CultureInfo.InvariantCulture), target.GetEffectiveToughness());
                if (animated.Groups["with"].Value is "haste") Assert.True(Combat.CombatAbilities.HasHaste(target));
            };
        }
        if (AddsABlock)
        {
            var blocker = source!;
            var before = game.Services.Effects.BlockingCapacity(blocker);
            return times => Assert.Equal(before + times, game.Services.Effects.BlockingCapacity(blocker));
        }
        if (Keyword is { } action) return action.Watch(game, you, source, chosen);
        if (PredefinedTokenWords.Read(Words) is { } tokens) return tokens.Watch(game, you);
        if (chosen is ActivationTurnChangeBoard turnChange) return turnChange.Watch();
        if (chosen is DeclarationActivationBoard declaration) return declaration.Check;
        if (UntapsSource && source is not null) return WatchUntap(game, source);
        if (Discarding is { } discards) return discards.Watch(game, you, chosen as Player);
        if (Sacrificing is { } sacrifices) return sacrifices.Watch(game, you, chosen as Player);
        if (QualifiedLibrarySearchObserver.Reads(Words)) return new QualifiedLibrarySearchObserver(Words).Watch(game, you);
        if (LibraryMove is { } move) return move.Watch(game, chosen is Card target ? [target] : source is null ? [] : [source]);
        var life = game.Players.Select(seat => (Seat: seat, Life: seat.LifeTotal)).ToArray();
        var lifelink = source is not null && Majik.Core.Combat.CombatAbilities.HasLifelink(source);
        var damage = Regenerates ? null : game.Record<DamageDealtEvent>();
        var permanents = Regenerates ? game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Select(card => (Card: card, Identity: card.Ref, Shields: card.RegenerationShieldCount)).ToArray() : [];

        return times =>
        {
            var dealt = damage is null || source is null ? damage : damage.Where(hit => hit.SourceCard == source).ToList();
            foreach (var (seat, before) in life)
            {
                var linked = lifelink && dealt is not null
                    ? dealt.Where(hit => hit.DealingController == seat).Sum(hit => hit.Amount) : 0;
                Assert.Equal(before + times * LifeDelta(you, seat, chosen as Player) + linked, seat.LifeTotal);
            }
            if (damage is not null)
            {
                var expected = DealsDamage ? life.Count(entry => entry.Seat != you) * times : 0;
                Assert.Equal(expected, dealt!.Count);
                Assert.All(dealt!, hit =>
                    Assert.Equal(-LifeDelta(you, Assert.IsAssignableFrom<Player>(hit.TargetPlayer), null), hit.Amount));
            }

            foreach (var (card, identity, shields) in permanents)
            {
                var hits = PermanentTarget is not null ? card == chosen && card.Ref == identity
                        && (card.Controller == you || !card.HasEffectiveKeyword("Hexproof"))
                    : Words.EndsWith("each creature you control", StringComparison.Ordinal)
                        ? card.Controller == you && card.IsEffectivelyCreature() : card == source && card.Ref == identity;
                Assert.Equal(shields + (hits && card.IsPresentOnBattlefield ? times : 0), card.RegenerationShieldCount);
            }
        };
    }
}

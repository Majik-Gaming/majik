using Majik.Core.CardData;
using Majik.Core.CardText;
using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial record DamageShieldWords(int Amount, string Subject, bool CombatOnly, CountedBoostWords? Count)
{
    internal const string Row = "prevent-damage";
    internal const string Example = "prevent the next 3 damage that would be dealt to any target this turn";

    [GeneratedRegex(@"^prevent the next (?<n>[0-9]+|X)(?<combat> combat)? damage that would be dealt to (?<who>.+?) this turn(?:, where X is (?:the number of )?(?<count>.+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pattern();

    internal static DamageShieldWords? Read(string words)
    {
        if (words.StartsWith("you may ", StringComparison.OrdinalIgnoreCase)) words = words[8..];
        if (!words.StartsWith("prevent the next ", StringComparison.OrdinalIgnoreCase)) return null;
        var read = Pattern().Match(words.TrimEnd('.'));
        if (!read.Success) return null;
        var amount = read.Groups["n"].ValueSpan;
        return new(amount.SequenceEqual("X") ? 3 : int.Parse(amount, CultureInfo.InvariantCulture),
            read.Groups["who"].Value, read.Groups["combat"].Success,
            read.Groups["count"].Success ? new("", read.Groups["count"].Value) : null);
    }

    internal static IEnumerable<string> Mutations(string words)
    {
        var match = Pattern().Match(words.TrimEnd('.'));
        if (!match.Success) yield break;
        var amount = match.Groups["n"];
        var recipient = match.Groups["who"];
        var swap = recipient.Value == "you" ? "any target" : "you";
        yield return words[..recipient.Index] + swap + words[(recipient.Index + recipient.Length)..];
        var combat = match.Groups["combat"];
        yield return combat.Success ? words.Remove(combat.Index, combat.Length) : words.Insert(amount.Index + amount.Length, " combat");
        if (match.Groups["count"] is { Success: true } count)
        {
            var counted = count.Value == "lands you control" ? "creatures you control" : "lands you control";
            yield return words[..count.Index] + counted + ".";
            yield return words[..amount.Index] + "7" + words[(amount.Index + amount.Length)..words.IndexOf(", where X", StringComparison.Ordinal)] + ".";
        }
        else
        {
            var number = amount.Value == "7" ? "8" : "7";
            yield return words[..amount.Index] + number + words[(amount.Index + amount.Length)..];
        }
    }

    internal bool HasTarget => Subject == "any target" || Subject.StartsWith("target ", StringComparison.Ordinal);

    // Radiance: the target and each other creature that shares a color with it.
    private const string SharingColor = " and each other creature that shares a color with it";
    private const string YourCreatures = "each creature you control";

    internal object? Arrange(TestGame game, Player you)
    {
        Count?.Arrange(game);
        var radiant = Subject.EndsWith(SharingColor, StringComparison.Ordinal);
        // A creature the words name and one they don't, so that a shield on the wrong ones shows.
        if (radiant || Subject == YourCreatures)
        {
            var other = InstructionGame.Opponent(game, you);
            game.Place(you, "Grizzly Bears");
            game.Place(other, "Grizzly Bears");
            game.Place(other, "Hill Giant");
        }
        if (!HasTarget) return null;
        if (Subject is "any target" or "target player or planeswalker") return InstructionGame.Opponent(game, you);
        var noun = radiant ? Subject[..^SharingColor.Length] : Subject;
        return TapNouns.Fodder(game, you, noun["target ".Length..], 0);
    }

    internal int Pool(TestGame game, Player you, Permanent? source) => Count?.Count(game, you, source) ?? Amount;

    internal bool Names(object recipient, Player you, Permanent? source, object? target) =>
        HasTarget ? ReferenceEquals(recipient, target) || Subject.EndsWith(SharingColor, StringComparison.Ordinal)
            && recipient is Permanent shares && shares.IsEffectivelyCreature()
            && shares.GetEffectiveColors().Any(((Permanent)target!).GetEffectiveColors().Contains) :
        Subject switch
        {
            "you" => recipient == you,
            YourCreatures => recipient is Permanent mine && mine.Controller == you && mine.IsEffectivelyCreature(),
            "this creature" or "it" => recipient == source,
            "enchanted creature" => recipient == source?.AttachedTo,
            "each creature and each player" => recipient is Player || recipient is Permanent p && p.IsEffectivelyCreature(),
            _ => recipient == source && source is not null
                && (Subject == source.Name || SelfReference.IsWholeReference(Subject, EmbeddedCardRepository.Shared.GetByName(source.Name))),
        };

    internal static object[] Stock(TestGame game) => [.. game.Players,
        .. game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView).OfType<Permanent>()];

    internal static int Prevented(TestGame game, object recipient, bool combat)
    {
        const int damage = 100;
        var source = new Creature("Damage witness", "", 1, 1);
        var hit = DamageFunnel.IntentFor(recipient, damage, source, combat);
        if (hit is null) return 0;
        var view = game.Services.Replacements.PreviewDamageSequence(greatest: false);
        return damage - (view(hit)?.Amount ?? 0);
    }

    internal Action<int> Watch(TestGame game, Player you, Permanent? source, object? target)
    {
        var original = source?.Ref;
        var recipients = Stock(game).Select(pick => (Pick: pick, Combat: Prevented(game, pick, combat: true),
            Other: Prevented(game, pick, combat: false))).ToArray();
        return times =>
        {
            foreach (var (pick, combatBefore, otherBefore) in recipients)
            {
                var same = pick is not Permanent permanent || permanent.IsPresentOnBattlefield
                    && (pick != source || original == permanent.Ref);
                if (!same) continue;
                var expected = Names(pick, you, source, target) ? times * Pool(game, you, source) : 0;
                Assert.Equal(combatBefore + expected, Prevented(game, pick, combat: true));
                Assert.Equal(otherBefore + (CombatOnly ? 0 : expected), Prevented(game, pick, combat: false));
            }
        };
    }
}

internal sealed class DamageShieldSpellGame : BoardSpellGame
{
    internal override string Row => DamageShieldWords.Row;
    internal override string Words => DamageShieldWords.Example;
    internal override IEnumerable<string> OtherWords =>
        ["prevent the next 0 damage that would be dealt to any target this turn",
            "prevent the next 3 damage that would be dealt to any target this turn by a source of your choice",
            "prevent the next 3 damage that would be dealt to target enchantment this turn"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var printed = DamageShieldWords.Read(words)!;
        Put(game, foe, "Grizzly Bears");
        var chosen = printed.Arrange(game, casters[0]);
        var recipients = DamageShieldWords.Stock(game);
        return new(
            () => string.Join(" ", recipients.Select(pick => DamageShieldWords.Prevented(game, pick, combat: true))),
            string.Join(" ", recipients.Select(pick => casters.Where(caster => printed.Names(pick, caster, null, chosen))
                .Sum(caster => printed.Pool(game, caster, null)))))
        {
            Chosen = chosen is null ? [] : [chosen],
        };
    }
}

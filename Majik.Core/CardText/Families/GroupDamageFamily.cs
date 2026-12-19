using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[this spell] deals N damage to each [group] (and each player)." as one paragraph of an instant or a sorcery (#6518;
/// CR 120, 608.2c): N a printed number, the announced X (CR 107.3a), or a count of permanents said after ", where X is the
/// number of", counted once as the spell resolves (CR 608.2h). The groups are those a sweep takes
/// (<see cref="AffectedGroupFamily.ReadSweepGroup"/>), each of creatures and planeswalkers only (CR 120.1); two joined by
/// "and each" are one group, so a permanent in both is dealt the damage once. "And each player" and "and each opponent"
/// name the players still in the game (CR 800.4a, 102.2). It is all one damage event (CR 120.4).
/// <para>A line with a word it does not take ("except for", "of the chosen color", "they control", a mana value) is not
/// read, and neither is damage to players alone.</para>
/// <para>The citations are <c>family:group-damage(fixed;13;each creature)</c>,
/// <c>family:group-damage(announced-x;each creature)</c> and
/// <c>family:group-damage(counted-x;each creature;creatures on the battlefield)</c>.</para>
/// </summary>
public sealed class GroupDamageFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "group-damage";

    private const string Fixed = "fixed";
    private const string Announced = "announced-x";
    private const string Counted = "counted-x";
    private const string EachPlayer = " and each player";
    private const string EachOpponent = " and each opponent";
    private const string Join = " and each ";
    private const string OnTheBattlefield = " on the battlefield";
    private const string YouControl = " you control";

    private static readonly Regex Line = new(
        @"^(?<self>.+?) deals (?<amount>X|[1-9]\d*) damage to (?<to>each [^.]+?)(?:, where X is the number of (?<count>[^.,]+))?\.$",
        RegexOptions.CultureInvariant);

    public GroupDamageFamily() : base(FamilyName, "CR 120.1", "CR 120.3", "CR 120.4", "CR 608.2c", "CR 608.2h", "CR 107.3a",
        "CR 800.4a", "CR 102.2") =>
        Info = Info with { Item = "Majik-Gaming/majik#6518", Partitions = [Fixed, Announced, Counted] };

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(',', '+');

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is null || !LineText.HasOneFace(card) || !(LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")))
            return null;
        var bare = LineText.Bare(text);
        var match = Line.Match(bare);
        if (!match.Success || !SelfReference.IsWholeReference(match.Groups["self"].Value, card)
            || !LineText.IsAPrintedParagraph(card, bare)) return null;
        var (amount, to, count) = (match.Groups["amount"].Value, match.Groups["to"].Value, match.Groups["count"]);
        var parameters = amount != "X" ? count.Success ? null : $"{Fixed};{amount};{to}"
            : count.Success ? $"{Counted};{to};{count.Value}"
            // CR 107.3a — an X the card's cost does not have is defined by nothing this family reads.
            : (card.ManaCost ?? "").Contains("{X}", StringComparison.Ordinal) ? $"{Announced};{to}" : null;
        if (parameters is null) return null;
        var reading = new LineReading(FamilyName, parameters, match.Groups["self"].Value);
        return PrintLine(reading) == bare ? reading : null;
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Self is not { } self || reading.Rest is not null || FrameOf(reading) is null) return null;
        return reading.Parameters.Split(';') switch
        {
            [Fixed, var amount, var to] => $"{self} deals {amount} damage to {to}.",
            [Announced, var to] => $"{self} deals X damage to {to}.",
            [Counted, var to, var count] => $"{self} deals X damage to {to}, where X is the number of {count}.",
            _ => null,
        };
    }

    protected override string SelfOf(CardEntity? card) => OwnName;

    // A citation leaves the source's words out: with a card, they are the ones its line prints.
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null)
    {
        var spelled = citation.Replace('+', ',');
        if (card is null) return base.UnciteCore(spelled);
        var readings = ReadDistinctPrintedLines(card).Where(reading => Cite(reading) == citation).Distinct().ToArray();
        return readings is [var reading] ? reading : null;
    }

    public override SpellDef? DefineSpell(LineReading reading) =>
        reading.Family == FamilyName && PrintLine(reading) is not null ? FrameOf(reading) : null;

    /// <summary>The spell of the card's one paragraph this family reads, for a spell built from the card's text; null when
    /// it reads none, or more than one.</summary>
    internal static SpellDef? SpellOf(CardEntity card)
    {
        var family = new GroupDamageFamily();
        var read = PrintedLines.Of(card).Where(line => line.Number > 0)
            .Select(line => family.ReadLine(line.RecordText, card)).OfType<LineReading>().ToList();
        return read is [var reading] ? family.DefineSpell(reading) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Targets.Count != 0
            || spell.Effect is not EffectDef.DealDamage { Recipient: Affected.Each { ManaValue: null } group } damage
            || group != new Affected.Each(group.Filter, distributive: true)
            || group.Filter is not ZoneSelector { Zone: Zones.ZoneType.Battlefield } selector || !IsReadGroup(selector.Filter)
            || !IsReadAmount(damage.Amount)) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return damage.SourceIn(writer) is { } effect
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }},\n            {effect})", [.. writer.Namespaces])
            : null;
    }

    // A number this family's lines say: a printed one, the announced X, or a count it prints back.
    private static bool IsReadAmount(QuantityDef amount) =>
        amount == QuantityDef.AnnouncedX || amount.Printed > 0
        || amount is QuantityDef.CountOf { Group: var counted } && PrintCount(counted) is { } words && ReadCount(words) == counted;

    // A group of one part, or parts joined by "and each", each one a group this family reads.
    private static bool IsReadGroup(ObjectFilter filter) =>
        AffectedGroupFamily.PrintSweepGroup(new Affected.Each(Selector.Permanents(filter), distributive: true)) is { } words
        && ReadPart(words)?.Filter == Selector.Permanents(filter)
        || filter is ObjectFilter.Or(var left, var right) && IsReadGroup(left) && IsReadGroup(right);

    private static SpellDef? FrameOf(LineReading reading)
    {
        if (reading.Family != FamilyName) return null;
        QuantityDef amount;
        string to;
        switch (reading.Parameters.Split(';'))
        {
            case [Fixed, var digits, var group]
                when int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0
                    && digits == DefinitionLiterals.Number(n):
                (amount, to) = (QuantityDef.Of(n), group);
                break;
            case [Announced, var group]:
                (amount, to) = (QuantityDef.AnnouncedX, group);
                break;
            case [Counted, var group, var count] when ReadCount(count) is { } counted:
                (amount, to) = (new QuantityDef.CountOf(counted), group);
                break;
            default:
                return null;
        }

        var players = DamagedPlayers.None;
        if (to.EndsWith(EachPlayer, StringComparison.Ordinal))
            (players, to) = (DamagedPlayers.Each, to[..^EachPlayer.Length]);
        else if (to.EndsWith(EachOpponent, StringComparison.Ordinal))
            (players, to) = (DamagedPlayers.Opponents, to[..^EachOpponent.Length]);

        ObjectFilter? filter = null;
        var parts = to.Split(Join);
        for (var i = 0; i < parts.Length; i++)
        {
            if (ReadPart(i == 0 ? parts[i] : "each " + parts[i]) is not { Filter: ZoneSelector selector }) return null;
            filter = filter is null ? selector.Filter : filter | selector.Filter;
        }

        var recipients = new Affected.Each(Selector.Permanents(filter!), distributive: true);
        return new(Seq<TargetSpec>.Empty, new EffectDef.DealDamage(recipients, amount) { Players = players });
    }

    // One "each [group]" of permanents that can all be dealt damage.
    private static Affected.Each? ReadPart(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words) is { Distributive: true, ManaValue: null, Filter: ZoneSelector selector } group
        && CanBeDealtDamage(selector.Filter)
            ? group : null;

    // CR 120.1 — only creatures, planeswalkers and battles are dealt damage: every permanent the filter picks is one.
    private static bool CanBeDealtDamage(ObjectFilter filter) => filter switch
    {
        ObjectFilter.And(var left, var right) => CanBeDealtDamage(left) || CanBeDealtDamage(right),
        ObjectFilter.Or(var left, var right) => CanBeDealtDamage(left) && CanBeDealtDamage(right),
        ObjectFilter.HasCardType { Type: CardType.Creature or CardType.Planeswalker or CardType.Battle } => true,
        _ => false,
    };

    // "creatures on the battlefield", "Gates you control": the plural of a group, with whose it is.
    private static Affected.Each? ReadCount(string words)
    {
        var everyone = words.EndsWith(OnTheBattlefield, StringComparison.Ordinal);
        if (!everyone && !words.EndsWith(YouControl, StringComparison.Ordinal)) return null;
        var group = AffectedGroupFamily.ReadSweepGroup("all " + (everyone ? words[..^OnTheBattlefield.Length] : words));
        return group is { ManaValue: null } && PrintCount(group) == words ? group : null;
    }

    private static string? PrintCount(Affected.Each group)
    {
        if (group.ManaValue is not null || AffectedGroupFamily.PrintSweepGroup(group) is not { } printed
            || !printed.StartsWith("all ", StringComparison.Ordinal)) return null;
        var words = printed["all ".Length..];
        if (words.EndsWith(YouControl, StringComparison.Ordinal)) return words;
        return words.EndsWith(" control", StringComparison.Ordinal) ? null : words + OnTheBattlefield;
    }
}

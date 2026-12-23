using System.Globalization;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// A permanent's static paragraph that asks a cost to attack its controller (CR 508.1d, 508.1g-h, 802.3a), in two
/// wordings: "[creatures] can't attack you unless their controller pays [cost] for each creature they control that's
/// attacking you." and "[creatures] can't attack you or planeswalkers you control unless their controller pays [cost]
/// for each of those creatures." The group is one the declaration families read (<see cref="AffectedGroupFamily"/>);
/// the cost is a printed generic amount, or {X} with ", where X is the number of [noun]" for a noun of
/// <see cref="CountNoun"/>, before which the ability word "Domain" may stand.
/// <para>Left unread: a tax under a condition or for a duration, on planeswalkers only, paid in life, Phyrexian mana or
/// a sacrifice, counted by each attacker, or paid by the creature itself or the enchanted creature.</para>
/// <para>Parameters: the group, <c>you</c> or <c>planeswalkers</c>, then the amount or "Domain " and the noun,
/// separated by semicolons: <c>Creatures;you;2</c>.</para>
/// </summary>
public sealed class AttackTaxFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "attack-tax";
    internal const string Fixed = "fixed";
    internal const string Counted = "counted";
    private const string Every = "Creatures";
    private const string You = "you";
    private const string Walkers = "planeswalkers";
    private const string Domain = "Domain ";
    private const string DomainLabel = "Domain — ";
    private const string Verb = " can't attack ";
    private const string Pays = " unless their controller pays ";
    private const string Attacking = " for each creature they control that's attacking you";
    private const string OfThose = " for each of those creatures";
    private const string Where = ", where X is the number of ";

    public AttackTaxFamily() : base(FamilyName, "CR 508.1d", "CR 508.1g", "CR 508.1h", "CR 611.3a", "CR 613.1f", "CR 802.3a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352985273",
            Partitions = [Fixed, Counted],
        };

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        if (printed.Face is not null || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;
        var line = text;
        var domain = line.StartsWith(DomainLabel, StringComparison.Ordinal);
        if (domain) line = line[DomainLabel.Length..];
        var verb = line.IndexOf(Verb, StringComparison.Ordinal);
        var pays = line.IndexOf(Pays, StringComparison.Ordinal);
        if (verb < 1 || pays < verb + Verb.Length || !line.EndsWith('.')) return null;
        var protects = line[(verb + Verb.Length)..pays];
        var shield = protects == "you" ? You : protects == "you or planeswalkers you control" ? Walkers : null;
        var rest = line[(pays + Pays.Length)..^1];
        var each = shield == Walkers ? OfThose : Attacking;
        var at = rest.IndexOf(each, StringComparison.Ordinal);
        if (shield is null || at < 1) return null;
        var (cost, tail) = (rest[..at], rest[(at + each.Length)..]);
        string amount;
        if (tail.Length == 0 && cost.Length > 2 && cost[0] == '{' && cost[^1] == '}') amount = cost[1..^1];
        else if (cost == "{X}" && tail.StartsWith(Where, StringComparison.Ordinal)) amount = tail[Where.Length..];
        else return null;
        var reading = new LineReading(Name, $"{line[..verb]};{shield};{(domain ? Domain : "")}{amount}");
        return PrintLine(reading) == text ? reading : null;
    }

    private static (ObjectFilter? Attackers, bool Planeswalkers, Quantity Amount, string Words, bool Domain)? Parse(string parameters)
    {
        if (parameters.Split(';') is not [var group, var shield, var amount] || shield is not (You or Walkers)) return null;
        ObjectFilter? attackers = null;
        if (group != Every)
        {
            // The group readers of a permanent's own static words, "nonblack" among them.
            attackers = AffectedGroupFamily.ReadEnteringGroup(group, each: false);
            if (attackers is null || AffectedGroupFamily.PrintEnteringGroup(attackers, each: false) != group
                || !LiveDefinition.Supports(attackers)) return null;
        }
        var domain = amount.StartsWith(Domain, StringComparison.Ordinal);
        if (domain) amount = amount[Domain.Length..];
        Quantity? counted;
        if (int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var printed))
            counted = !domain && printed > 0 && printed.ToString(CultureInfo.InvariantCulture) == amount ? Quantity.Of(printed) : null;
        else counted = CountNoun.Read(amount, plural: true);
        return counted is null ? null : (attackers, shield == Walkers, counted, amount, domain);
    }

    protected override string? PrintLine(LineReading reading)
    {
        if (reading.Rest is not null || Parse(reading.Parameters) is not var (_, walkers, value, words, domain)) return null;
        var fixedAmount = value.Fixed is not null;
        return (domain ? DomainLabel : "") + reading.Parameters[..reading.Parameters.IndexOf(';')] + Verb
            + (walkers ? "you or planeswalkers you control" : "you") + Pays + (fixedAmount ? "{" + words + "}" : "{X}")
            + (walkers ? OfThose : Attacking) + (fixedAmount ? "" : Where + words) + ".";
    }

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        reading.Family == Name && Parse(reading.Parameters) is var (attackers, walkers, amount, _, _)
            ? Seq.Of<AbilityDef>(new AttackTaxDef(attackers, walkers, amount)) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not AttackTaxDef { Attackers: var attackers, Planeswalkers: var walkers, Generic: var amount }) return null;
        var writer = new DefinitionSourceWriter(cardName);
        var group = "null";
        if (attackers is not null)
        {
            if (writer.Filter(attackers) is not { } written) return null;
            group = written;
        }
        var value = amount.Fixed is { } printed ? $"Quantity.Of({printed})" : QuantitySource.Write(amount, writer);
        if (value is null) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new AttackTaxDef({group},\n            {(walkers ? "true" : "false")}, {value}))",
            [.. writer.Namespaces, "Majik.Core.Layers"]);
    }
}

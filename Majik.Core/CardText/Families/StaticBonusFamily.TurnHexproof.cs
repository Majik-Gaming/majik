using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    public const string TurnHexproof = "turn-hexproof";

    private const string DuringYourTurn = StaticClause.DuringYourTurn;
    private static readonly StaticClause.Guard OwnTurn = new(StaticClause.Placement.During, "during your turn");
    private const string SingularHexproof = " has hexproof.";
    private const string PluralHexproof = " have hexproof.";
    private const string And = " and ";
    private static readonly ObjectFilter ThisPermanent = !ObjectFilter.Other;

    private LineReading? ReadTurnHexproof(string line, CardEntity card)
    {
        if (LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery")) return null;

        var (guard, body) = StaticClause.SplitGuard(line).SingleOrDefault();
        if (guard != OwnTurn) return null;
        string? self = null;
        string? group = null;
        if (body.EndsWith(SingularHexproof, StringComparison.Ordinal))
        {
            self = body[..^SingularHexproof.Length];
            if (!SelfReference.IsWholeReference(self, card)) return null;
        }
        else if (body.EndsWith(PluralHexproof, StringComparison.Ordinal))
        {
            group = body[..^PluralHexproof.Length];
            // Find the end of the self-reference before reading the group. A printed name may itself contain " and ".
            if (Normalised(group, card).StartsWith(OwnName + And, StringComparison.Ordinal))
            {
                var split = group.IndexOf(And, StringComparison.Ordinal);
                while (split >= 0 && !SelfReference.IsWholeReference(group[..split], card))
                    split = group.IndexOf(And, split + And.Length, StringComparison.Ordinal);
                if (split < 0) return null;
                self = group[..split];
                group = group[(split + And.Length)..];
            }
        }
        else return null;

        var subject = (self, group) switch
        {
            (null, { } words) => words.Replace(' ', '_'),
            ({ }, { } words) => OwnName + "+" + words.Replace(' ', '_'),
            _ => OwnName,
        };
        var reading = new LineReading(Name, $"{TurnHexproof} {subject}", Self: self);
        return PrintLine(reading) == line ? reading : null;
    }

    private static Parts? ParseTurnHexproof(string parameters)
    {
        var subject = parameters[(TurnHexproof.Length + 1)..];
        if (subject.Contains(' ') || subject.Contains(',')) return null;
        if (subject == OwnName) return new Parts(TurnHexproof, null, ["hexproof"], IncludesSource: true);
        var includesSource = subject.StartsWith(OwnName + "+", StringComparison.Ordinal);
        var words = (includesSource ? subject[(OwnName.Length + 1)..] : subject).Replace('_', ' ');
        return AffectedGroupFamily.ReadDeclarationGroup(words) is { } group && TurnGroupWords(group.Filter) == words
            ? new Parts(TurnHexproof, null, ["hexproof"], Group: group, IncludesSource: includesSource)
            : null;
    }

    private static string? PrintTurnHexproof(Parts parts, string? self)
    {
        if (parts.IncludesSource ? string.IsNullOrEmpty(self) : self is not null) return null;
        if (parts.Group is null) return OwnTurn.Print(self + SingularHexproof, "");
        var group = TurnGroupWords(parts.Group.Filter);
        return OwnTurn.Print((parts.IncludesSource ? self + And : "") + group + PluralHexproof, "");
    }

    // CR 109.5, 113.6, 613.1f: the selector uses the current controller's turn and matches the source by identity,
    // even if it has no types in common with the group. A permanent matching both branches is selected once.
    private static ZoneSelector TurnGroup(Parts parts)
    {
        var recipients = parts.Group?.Filter;
        if (parts.IncludesSource) recipients = recipients is null ? ThisPermanent : ThisPermanent | recipients;
        return (ZoneSelector)Selector.Permanents(ObjectFilter.DuringYourTurn & recipients!);
    }

    private static string? TurnGroupWords(ObjectFilter filter) =>
        filter is ObjectFilter.And(var noun, ObjectFilter.ControlledByYou) && IsTurnGroupNoun(noun)
        || filter is ObjectFilter.And(ObjectFilter.And(var other, ObjectFilter.ControlledByYou), ObjectFilter.NotTheSource)
            && IsTurnGroupNoun(other)
            ? AffectedGroupFamily.PrintDeclarationGroup(filter)
            : null;

    private static bool IsTurnGroupNoun(ObjectFilter filter) => filter switch
    {
        ObjectFilter.HasCardType { Type: CardType.Creature } or ObjectFilter.HasCardSubtype => true,
        ObjectFilter.And(ObjectFilter.HasCardType { Type: CardType.Creature },
            ObjectFilter.HasCardSubtype or ObjectFilter.IsHistoricObject) => true,
        ObjectFilter.Or(var left, var right) => IsTurnGroupNoun(left) && IsTurnGroupNoun(right),
        _ => false,
    };

    private static AbilitySourceCall? WriteTurnHexproof(ContinuousEffectDef effect, string cardName)
    {
        if (effect is not
            {
                Affects: ZoneSelector { Zone: ZoneType.Battlefield, Filter: ObjectFilter.And(ObjectFilter.InYourTurn, var group) },
                Parts: [LayerPart.Abilities { Change: AbilityChange.AddAbilities { Added: [AbilityDef.Keyword { Name: "Hexproof", Value: null } keyword] } }],
            } || effect.Duration != DurationDef.WhileAbilityExists || keyword != new AbilityDef.Keyword("Hexproof")) return null;

        if (group is ObjectFilter.Or(var source, var others) && source == ThisPermanent) group = others;
        if (group != ThisPermanent && TurnGroupWords(group) is null) return null;

        var writer = new DefinitionSourceWriter(cardName);
        if (writer.Filter(((ZoneSelector)effect.Affects).Filter) is not { } filter) return null;
        return AbilitySourceCall.Needing(
            $"WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents({filter}),\n"
            + "            new LayerPart.Abilities(AbilityChange.AddKeywords(\"Hexproof\")))))",
            ["Majik.Core.Layers", .. writer.Namespaces]);
    }
}

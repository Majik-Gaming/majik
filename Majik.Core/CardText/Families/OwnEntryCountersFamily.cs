using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>CR 122.6, 614.1c and 614.12. A permanent enters with its own counters, from a printed number, the
/// resolving spell's chosen X, or a count of objects, turn events or casting choices. Reads conditions on either
/// side of the entry clause. A choice between counters and an instruction about other entrants have different rules.</summary>
public sealed partial class OwnEntryCountersFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "own-entry-counters";

    public OwnEntryCountersFamily() : base(FamilyName, "CR 122.6", "CR 614.1c", "CR 614.12") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=353010826" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" enters ", " with ", " counter"];

    [GeneratedRegex(@"\A(?:(?<label>[\p{L} ]+) — )?(?:(?<before>If|Unless) (?<lead>[^.]+?), )?(?<self>[^.]+?) enters(?<form> the battlefield)? with (?<count>a number of|[a-z0-9]+|X) (?<kind>[+-][0-9]/[+-]?[0-9]|[a-z]+(?: [a-z]+)?) (?<noun>counters?) on (?<pronoun>it|him|her)(?<tail>[ ,][^.]+)?\.\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Printed();

    [GeneratedRegex(@"\Aat least (?<n>[a-z0-9]+) (?:(?<color>white|blue|black|red|green) mana|mana of the same color) was spent to cast this spell\z",
        RegexOptions.CultureInvariant)]
    private static partial Regex Adamant();

    [GeneratedRegex(@"\Ayou've cast (?<n>[a-z0-9]+) or more spells this turn\z", RegexOptions.CultureInvariant)]
    private static partial Regex SpellsCast();

    [GeneratedRegex(@"\A(?<n>[a-z0-9]+) or more colors of mana were spent to cast it\z", RegexOptions.CultureInvariant)]
    private static partial Regex ManaColors();

    [GeneratedRegex(@"\Ayou've cast another (?<color>white|blue|black|red|green) spell this turn\z", RegexOptions.CultureInvariant)]
    private static partial Regex AnotherColoredSpell();

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (card is not null && (!LineText.HasOneFace(card) || card.Faces.Count != 0
            || LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery"))) return null;
        var match = Printed().Match(text);
        if (!match.Success) return null;
        var fields = match.Groups;
        var self = fields["self"].Value;
        if (!SelfReference.IsWholeReference(self, card)) return null;
        var parameters = string.Join(';', fields["label"].Value, fields["before"].Value, fields["lead"].Value,
            fields["form"].Value, fields["count"].Value, fields["kind"].Value, fields["pronoun"].Value, fields["tail"].Value);
        var reading = new LineReading(Name, parameters, Self: self);
        return Parse(reading, card) is not null && RenderParts(reading) == text ? reading : null;
    }

    private static string? RenderParts(LineReading reading)
    {
        if (reading.Rest is not null || reading.Parameters.Split(';') is not
            [var label, var before, var lead, var form, var count, var kind, var pronoun, var tail]) return null;
        var prefix = (label.Length == 0 ? "" : label + " — ") + (before.Length == 0 ? "" : $"{before} {lead}, ");
        var noun = Number(count) == 1 ? "counter" : "counters";
        return $"{prefix}{reading.Self ?? OwnName} enters{form} with {count} {kind} {noun} on {pronoun}{tail}.";
    }

    protected override string? PrintLine(LineReading reading) =>
        Parse(reading, null) is not null ? RenderParts(reading) : null;

    public override string Cite(LineReading reading) => base.Cite(reading).Replace(",", "%2C", StringComparison.Ordinal);

    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        base.UnciteCore(citation.Replace("%2C", ",", StringComparison.Ordinal), card);

    private static OwnEntryCountersDef? Parse(LineReading reading, CardEntity? card)
    {
        if (reading.Family != FamilyName || reading.Rest is not null || reading.Parameters.Split(';') is not
            [_, var before, var lead, _, var count, var word, _, var tail]
            || CounterWords.ForDoubling(word) is not { } counter) return null;

        var condition = lead;
        var unless = before == "Unless";
        if (tail.StartsWith(" if ", StringComparison.Ordinal) || tail.StartsWith(" unless ", StringComparison.Ordinal))
        {
            if (condition.Length != 0) return null;
            unless = tail.StartsWith(" unless ", StringComparison.Ordinal);
            condition = tail[(unless ? 8 : 4)..];
            tail = "";
        }

        var check = condition.Length == 0 ? null : Condition(condition, card, ref unless);
        if (condition.Length > 0 && check is null || Amount(count, tail, card) is not { } amount) return null;
        return new OwnEntryCountersDef(counter.Counter, amount, check, unless);
    }

    private static int Number(string word) => word switch
    {
        "a" or "an" => 1,
        _ => int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            ? n : Array.IndexOf(KeywordActionLineFamily.Words, word),
    };

    private static QuantityDef? Amount(string count, string tail, CardEntity? card)
    {
        var n = Number(count);
        if (tail.Length == 0) return count == "X" ? QuantityDef.AnnouncedX : n > 0 ? QuantityDef.Of(n) : null;
        if (n > 0 && tail.StartsWith(" for each ", StringComparison.Ordinal))
        {
            var noun = tail[" for each ".Length..];
            QuantityDef? cast = noun switch
            {
                "time it was kicked" or "time he was kicked" or "time she was kicked" =>
                    new QuantityDef.CastCount(QuantityDef.CastFact.Kicks, LinkedCardName: card?.Name),
                "color of mana spent to cast it" => new QuantityDef.CastManaSpent.Colors(),
                _ => null,
            };
            if (cast is not null) return new QuantityDef.Scaled(cast, n);
            if (CountedTurn(noun, plural: false) is { } turn) return new QuantityDef.Scaled(turn, n);
            if (CountNoun.ReadEntryCounterBearers(noun) is { } bearers)
                return new QuantityDef.Scaled(new QuantityDef.InView(bearers), n);
            return Counted(DefinitionLiterals.Number(n) + tail, card);
        }
        var head = count switch { "X" => ", where X is ", "a number of" => " equal to ", _ => "" };
        if (head.Length == 0 || !tail.StartsWith(head, StringComparison.Ordinal)) return null;
        var words = tail[head.Length..];
        return words switch
        {
            "the total life lost by your opponents this turn" => new QuantityDef.TurnCount(QuantityDef.TurnFact.OpponentLifeLost),
            "the amount of life you gained this turn" or "the amount of life you've gained this turn" =>
                new QuantityDef.LifeGainedThisTurn(),
            "the amount of mana spent to cast it" => new QuantityDef.CastManaSpent.Total(),
            _ => words.StartsWith("the number of ", StringComparison.Ordinal)
                && CountedTurn(words["the number of ".Length..], plural: true) is { } turn
                    ? turn : Counted(words, card),
        };
    }

    private static QuantityDef.TurnCount? CountedTurn(string noun, bool plural)
    {
        if (noun == (plural ? "creatures that died this turn" : "creature that died this turn"))
            return new QuantityDef.TurnCount(QuantityDef.TurnFact.CreatureDeaths);
        if (noun == (plural ? "other spells cast this turn" : "other spell cast this turn"))
            return new QuantityDef.TurnCount(QuantityDef.TurnFact.OtherSpellsCast);
        return null;
    }

    private static QuantityDef? Counted(string words, CardEntity? card) =>
        Grammar.Engine.Start(card).Read<QuantityDef>(NodeKind.Quantity, new Phrase(words, card));

    private static ConditionDef? Condition(string words, CardEntity? card, ref bool unless)
    {
        if (words == "you didn't cast it from your hand" || words == "it wasn't cast or no mana was spent to cast it")
        {
            unless = !unless;
            return new ConditionDef.CountAtLeast(words.StartsWith("you", StringComparison.Ordinal)
                ? new QuantityDef.CastCount(QuantityDef.CastFact.CastFromYourHand) : new QuantityDef.CastManaSpent.Total(), 1);
        }
        if (words == "you cast it from your hand")
            return new ConditionDef.CountAtLeast(new QuantityDef.CastCount(QuantityDef.CastFact.CastFromYourHand), 1);
        if (words == "you control a modified creature")
            return new ConditionDef.CountAtLeast(new QuantityDef.ModifiedCreatures(), 1);
        if (Adamant().Match(words) is { Success: true } adamant && Number(adamant.Groups["n"].Value) is > 0 and var mana)
        {
            var color = adamant.Groups["color"].Value;
            return new ConditionDef.CountAtLeast(color.Length == 0
                ? new QuantityDef.CastManaSpent.MostOfAColor()
                : new QuantityDef.CastManaSpent.OfColor(Enum.Parse<ManaColor>(color, ignoreCase: true)), mana);
        }
        if (SpellsCast().Match(words) is { Success: true } spells && Number(spells.Groups["n"].Value) is > 0 and var n)
            return new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast), n);
        if (ManaColors().Match(words) is { Success: true } colorCount && Number(colorCount.Groups["n"].Value) is > 0 and var colors)
            return new ConditionDef.CountAtLeast(new QuantityDef.CastManaSpent.Colors(), colors);
        if (AnotherColoredSpell().Match(words) is { Success: true } another)
            return new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(QuantityDef.TurnFact.SpellsCast,
                Enum.Parse<SpellColors>(another.Groups["color"].Value, ignoreCase: true)), 1);
        if (words == "you attacked this turn") return new ConditionDef.YouAttackedWithAtLeast(1);
        QuantityDef.TurnFact? fact = words switch
        {
            "a creature died this turn" => QuantityDef.TurnFact.CreatureDeaths,
            "a permanent left the battlefield under your control this turn" => QuantityDef.TurnFact.Departures,
            "an opponent lost life this turn" => QuantityDef.TurnFact.OpponentLifeLost,
            _ => null,
        };
        if (fact is { } history) return new ConditionDef.CountAtLeast(new QuantityDef.TurnCount(history), 1);
        return ConditionPhrases.Condition(words, card) is { AsksTheSource: false } board ? board : null;
    }

    internal static OwnEntryCountersDef? ReadFrame(CardEntity card, string line) =>
        new OwnEntryCountersFamily().Read(card, line) is { } reading ? Parse(reading, card) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) => Abilities(reading, null);
    public override Seq<AbilityDef>? DefineOn(CardEntity card, LineReading reading) => Abilities(reading, card);

    private static Seq<AbilityDef>? Abilities(LineReading reading, CardEntity? card) =>
        Parse(reading, card) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not OwnEntryCountersDef frame) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (frame.Amount.SourceIn(writer) is not { } amount) return null;
        var counter = writer.Using("Majik.Core.Counters", frame.Kind.Name switch
        {
            "-0/-1" => "CounterType.MinusZeroMinusOne",
            "Age" or "Fade" => $"new CounterType({DefinitionLiterals.Literal(frame.Kind.Name)})",
            _ => PutCountersEffectFamily.SourceOf(frame.Kind),
        });
        var condition = frame.Condition switch
        {
            null => "null",
            ConditionDef.CountAtLeast check when check.Count.SourceIn(writer) is { } term =>
                $"new ConditionDef.CountAtLeast({term}, {DefinitionLiterals.Number(check.Minimum)})",
            ConditionDef.YouAttackedWithAtLeast check =>
                $"new ConditionDef.YouAttackedWithAtLeast({DefinitionLiterals.Number(check.Creatures)})",
            { } check => writer.Condition(check),
        };
        if (condition is null) return null;
        var conditional = frame.Condition is null && !frame.Unless ? "" : $", {condition}, Unless: {frame.Unless.ToString().ToLowerInvariant()}";
        var keyword = frame.GrantedKeyword is null ? "" : $", GrantedKeyword: {DefinitionLiterals.Literal(frame.GrantedKeyword)}";
        return AbilitySourceCall.Needing($"WithAbility(new OwnEntryCountersDef({counter}, {amount}{conditional}{keyword}))",
            [.. writer.Namespaces]);
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.CardText.Families;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly one keyword action (CR 701) of a proved family: as a spell's or ability's whole
/// instruction ("Scry 2.", "Target player mills three cards."), as the whole effect of the permanent's own "enters"
/// or "dies" trigger, as the whole effect of an activated ability with a mana cost (adapt, populate), or as the
/// optional cost to attack (exert). The reading is a <see cref="KeywordActionLine"/>; the parameters are its citation
/// (<c>family:mill(target player;2)</c>, <c>family:scry(you;1;this enters)</c>, <c>family:amass(you;2 Orcs;this enters)</c>,
/// <c>family:adapt(it;2;cost {1}{G})</c>, <c>family:exert(you;1;as it attacks)</c>). The trigger's permanent kind is the
/// line's own word (<see cref="LineReading.Self"/>). A line that joins an action to something else is not read.
/// <para>A count is printed as "a card" or as a word, as Oracle prints it; one printed with digits is not read, because
/// its render would not be the printed line.</para>
/// </summary>
public abstract class KeywordActionLineFamily : WholeLineFamily
{
    /// <summary>The numbers as the cards spell them, each at its own index.</summary>
    internal static readonly string[] Words =
    [
        "zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
        "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty",
    ];

    private const string Count = @"(?<n>a card|(?:two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty) cards)";

    // The permanent's own trigger around an action.
    private const string This = @"When this (?<kind>creature|artifact|land|enchantment|Vehicle|permanent) (?<trigger>enters or dies|enters|dies), ";

    // "Orcs 2": the printed creature type, then N (CR 701.47a).
    private const string Army = @"(?<subtype>[A-Z][a-z]+s) (?<n>\d+)";

    // An activated ability's cost of mana alone, or of mana and {T}.
    private const string ManaCost = @"(?<cost>(?:\{[0-9WUBRGCXSP/]+\})+(?:, \{T\})?)";

    private static Regex Whole(string pattern) => new("^" + pattern + "$", RegexOptions.CultureInvariant);

    private static readonly (string Action, Regex Shape)[] Shapes =
    [
        (KeywordActionFamilies.Scry, Whole(@"Scry (?<n>\d+)\.")),
        (KeywordActionFamilies.Surveil, Whole(@"Surveil (?<n>\d+)\.")),
        (KeywordActionFamilies.Mill, Whole(@"Mill " + Count + @"\.")),
        (KeywordActionFamilies.Mill, Whole(@"(?<who>Target player|Target opponent|Each opponent|Each player) mills " + Count + @"\.")),
        (KeywordActionFamilies.Fight, Whole(@"(?<who>Target creature you control) fights (?<other>target creature (?:you don't control|an opponent controls)|another target creature)\.")),
        (KeywordActionFamilies.Investigate, Whole(@"Investigate\.")),
        (KeywordActionFamilies.Proliferate, Whole(@"Proliferate\.")),
        (KeywordActionFamilies.Scry, Whole(This + @"scry (?<n>\d+)\.")),
        (KeywordActionFamilies.Surveil, Whole(This + @"surveil (?<n>\d+)\.")),
        (KeywordActionFamilies.Mill, Whole(This + @"mill " + Count + @"\.")),
        (KeywordActionFamilies.Investigate, Whole(This + @"investigate\.")),
        (KeywordActionFamilies.Proliferate, Whole(This + @"proliferate\.")),
        (KeywordActionFamilies.Explore, Whole(This + @"(?<who>it) explores\.")),
        (KeywordActionFamilies.Amass, Whole(@"Amass " + Army + @"\.")),
        (KeywordActionFamilies.Amass, Whole(This + @"amass " + Army + @"\.")),
        (KeywordActionFamilies.Adapt, Whole(ManaCost + @": Adapt (?<n>\d+)\.")),
        (KeywordActionFamilies.Populate, Whole(@"Populate\.")),
        (KeywordActionFamilies.Populate, Whole(This + @"populate\.")),
        (KeywordActionFamilies.Populate, Whole(ManaCost + @": Populate\.")),
        (KeywordActionFamilies.Exert, Whole(@"You may exert this creature (?<as>as it attacks)\.")),
    ];

    private static readonly string[] Kinds = ["creature", "artifact", "land", "enchantment", "Vehicle", "permanent"];

    private readonly KeywordActionFamily _action;

    /// <param name="action">The action's name, as <see cref="KeywordActionFamilies"/> and a citation have it.</param>
    protected KeywordActionLineFamily(string action) : base(action, KeywordActionFamilies.Get(action).Rule)
    {
        _action = KeywordActionFamilies.Get(action);
        Info = Info with { Exclusions = ExclusionsOf(action) };
    }

    /// <summary>The scenarios that cannot arise for an action, each with the rule that makes it impossible.</summary>
    private static IReadOnlyList<ScenarioExclusion> ExclusionsOf(string action) => action switch
    {
        KeywordActionFamilies.Exert =>
            [new(Scenario.Replacement, "CR 701.43a–b: exertion creates an untap restriction for the exerting player's next untap step. Exertion itself does not tap or untap the permanent (CR 508.1f, 614.1)")],
        _ => [],
    };

    /// <summary>The action the family reads.</summary>
    public KeywordActionFamily Action => _action;

    /// <summary>The action this printed line is, when the line is one action of this family with a number its mechanism
    /// proof covers; else null. The text is the line as a done record holds it (reminder text left out).</summary>
    public KeywordActionLine? ReadAction(string? line)
    {
        if (string.IsNullOrEmpty(line)) return null;
        foreach (var (name, shape) in Shapes)
        {
            if (name != Name) continue;
            var m = shape.Match(line);
            if (!m.Success) continue;
            var amount = name == KeywordActionFamilies.Fight ? 0 : m.Groups["n"].Success ? Number(m.Groups["n"].Value) : 1;
            if (name != KeywordActionFamilies.Fight && (amount < 1 || amount > _action.MaxAmount)) return null;
            return new KeywordActionLine(_action,
                name == KeywordActionFamilies.Adapt ? "it" : m.Groups["who"].Success ? m.Groups["who"].Value.ToLowerInvariant() : "you",
                amount,
                m.Groups["other"].Success ? m.Groups["other"].Value : "",
                m.Groups["trigger"].Success ? m.Groups["trigger"].Value : "",
                m.Groups["subtype"].Success ? m.Groups["subtype"].Value : "",
                m.Groups["cost"].Success ? m.Groups["cost"].Value : "",
                m.Groups["as"].Success ? m.Groups["as"].Value[3..] : "");
        }
        return null;
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (ReadAction(text) is not { } action || !Claims(action)) return null;
        var kind = Shapes.Where(s => s.Action == Name).Select(s => s.Shape.Match(text)).FirstOrDefault(m => m.Success)?.Groups["kind"];
        return new LineReading(Name, Parameters(action), kind is { Success: true } ? kind.Value : null);
    }

    private protected virtual bool Claims(KeywordActionLine action) => true;

    /// <summary>The parameters of a citation: the citation of the line, inside the parentheses.</summary>
    private string Parameters(KeywordActionLine action) => action.Citation[$"{CardRecords.FamilyProofPrefix}{Name}(".Length..^1];

    protected override string? PrintLine(LineReading reading)
    {
        if (From(reading.Parameters) is not { } action || Print(action, reading.Self) is not { } line) return null;
        // Only a line the reader takes: the render and the reader agree on what the family is.
        return ReadAction(line) is { } read && Parameters(read) == reading.Parameters ? line : null;
    }

    protected override string? SelfOf(CardEntity? card)
    {
        if (card is null) return null;
        return LineText.IsA(card, "Land") ? "land"
            : LineText.IsA(card, "Creature") ? "creature"
            : card.TypeLine.Contains("Vehicle", StringComparison.Ordinal) ? "Vehicle"
            : LineText.IsA(card, "Artifact") ? "artifact"
            : LineText.IsA(card, "Enchantment") ? "enchantment" : "permanent";
    }

    /// <summary>The line the parameters of a citation stand for, or null when they are not one of this action's.</summary>
    private KeywordActionLine? From(string parameters)
    {
        var parts = parameters.Split(';');
        if (parts.Length < 2) return null;
        string trigger = "", cost = "", subtype = "", other = "", asText = "";
        var amount = 0;
        if (Name == KeywordActionFamilies.Fight) other = parts[1];
        else
        {
            var number = parts[1].Split(' ', 2);
            if (!int.TryParse(number[0], NumberStyles.None, CultureInfo.InvariantCulture, out amount)) return null;
            if (number.Length == 2) subtype = number[1];
        }
        foreach (var part in parts.Skip(2))
        {
            if (part.StartsWith("this ", StringComparison.Ordinal)) trigger = part["this ".Length..];
            else if (part.StartsWith("cost ", StringComparison.Ordinal)) cost = part["cost ".Length..].Replace(" + ", ", ", StringComparison.Ordinal);
            else if (part.StartsWith("as ", StringComparison.Ordinal)) asText = part["as ".Length..];
            else return null;
        }
        return new KeywordActionLine(_action, parts[0], amount, other, trigger, subtype, cost, asText);
    }

    private string? Print(KeywordActionLine a, string? kind)
    {
        var amount = a.Amount.ToString(CultureInfo.InvariantCulture);
        string? When(string instruction) => a.Trigger.Length == 0 ? null
            : kind is not null && Kinds.Contains(kind) ? $"When this {kind} {a.Trigger}, {instruction}" : null;
        var spoken = a.Amount == 1 ? "a card" : a.Amount is >= 0 and < 21 ? $"{Words[a.Amount]} cards" : null;
        switch (Name)
        {
            case KeywordActionFamilies.Scry or KeywordActionFamilies.Surveil:
            {
                var verb = Name == KeywordActionFamilies.Scry ? "Scry" : "Surveil";
                return a.Trigger.Length == 0 ? $"{verb} {amount}." : When($"{verb.ToLowerInvariant()} {amount}.");
            }
            case KeywordActionFamilies.Mill when spoken is not null:
                if (a.Trigger.Length > 0) return When($"mill {spoken}.");
                return a.Who == "you" ? $"Mill {spoken}." : $"{char.ToUpperInvariant(a.Who[0])}{a.Who[1..]} mills {spoken}.";
            case KeywordActionFamilies.Fight:
                return $"{char.ToUpperInvariant(a.Who[0])}{a.Who[1..]} fights {a.Other}.";
            case KeywordActionFamilies.Investigate:
                return a.Trigger.Length == 0 ? "Investigate." : When("investigate.");
            case KeywordActionFamilies.Proliferate:
                return a.Trigger.Length == 0 ? "Proliferate." : When("proliferate.");
            case KeywordActionFamilies.Explore:
                return When("it explores.");
            case KeywordActionFamilies.Amass:
                return a.Trigger.Length == 0 ? $"Amass {a.Subtype} {amount}." : When($"amass {a.Subtype} {amount}.");
            case KeywordActionFamilies.Adapt:
                return $"{a.Cost}: Adapt {amount}.";
            case KeywordActionFamilies.Populate:
                return a.Cost.Length > 0 ? $"{a.Cost}: Populate." : a.Trigger.Length == 0 ? "Populate." : When("populate.");
            case KeywordActionFamilies.Exert:
                return a.As.Length > 0 ? $"You may exert this creature as {a.As}." : null;
            default:
                return null;
        }
    }

    private static int Number(string printed)
    {
        if (printed == "a card") return 1;
        var word = printed.Split(' ')[0];
        return int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : Array.IndexOf(Words, word);
    }
}

/// <summary>Scry and surveil as a spell paragraph or as a permanent's own entry or death trigger
/// (CR 603.2, 608.2c, 701.22, 701.25).</summary>
public abstract class LibraryLookLineFamily : KeywordActionLineFamily, IAbilitySourceWriter
{
    private readonly LibraryOperation _operation;

    private protected LibraryLookLineFamily(string action, LibraryOperation operation) : base(action) => _operation = operation;

    public override SpellDef? DefineSpell(LineReading reading)
    {
        if (reading is not { Self: null, Rest: null } || TryRender(reading) is not { } words) return null;
        var phrase = new Phrase(SliceInfo.Lower(words[..^1])) { AsStep = true };
        return Grammar.Engine.Start().Read<EffectDef.LibraryLook>(NodeKind.Effect, phrase) is { } instruction
            ? new SpellDef(default, instruction) : null;
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell is not { Targets.Count: 0, Effect: EffectDef.LibraryLook { Count: QuantityDef.Fixed { Value: > 0 } count } look }
            || look.Operation != _operation || count.Value > Action.MaxAmount) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return look.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell(static _ => {{ }}, {source})", [.. writer.Namespaces]) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Self is not { } kind || TryRender(reading) is not { } line || ReadAction(line) is not { Who: "you" } action)
            return null;
        var self = "this " + kind;
        TriggerDef? when = action.Trigger switch
        {
            "enters" => new TriggerDef.EntersSelf(self),
            "dies" => new TriggerDef.DiesSelf(self),
            "enters or dies" => new TriggerDef.EntersOrDiesSelf(self),
            _ => null,
        };
        return when is null ? null
            : Seq.Of<AbilityDef>(new TriggeredAbilityDef(when, new EffectDef.LibraryLook(_operation, QuantityDef.Of(action.Amount))));
    }
}

public sealed class ScryFamily() : LibraryLookLineFamily(KeywordActionFamilies.Scry, LibraryOperation.Scry);

public sealed class SurveilFamily() : LibraryLookLineFamily(KeywordActionFamilies.Surveil, LibraryOperation.Surveil);

public sealed class MillFamily() : KeywordActionLineFamily(KeywordActionFamilies.Mill), ISpellParagraph, IAbilitySourceWriter
{
    // CR 601.2c and 701.17: the spell and any following paragraphs share the same target list.
    public override SpellDef? DefineSpell(LineReading reading)
    {
        var grammar = Grammar.Engine.Start();
        return ReadInstruction(reading, grammar) is { } instruction
            ? new SpellDef(new Seq<TargetSpec>(grammar.Targets), instruction) : null;
    }

    EffectDef? ISpellParagraph.ReadIn(LineReading reading, CardEntity face, IGrammar session) =>
        ReadInstruction(reading, session);

    private EffectDef.Mill? ReadInstruction(LineReading reading, IGrammar grammar) =>
        reading is { Self: null, Rest: null } && TryRender(reading) is { } words
            ? MillEffectFamily.ReadNamed(SliceInfo.Lower(words[..^1]), grammar) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(SpellDef spell, string cardName)
    {
        if (spell.Effect is not EffectDef.Mill { Count: QuantityDef.Fixed { Value: > 0 } count, ExplicitYou: false } mill
            || count.Value > Action.MaxAmount)
            return null;
        var declare = (mill.Who, spell.Targets) switch
        {
            (Drawers.You or Drawers.Each, { Count: 0 }) => "static _ => { }",
            (Drawers.Target { Slot: 0 }, [var target]) when target == TargetSpec.Player() =>
                "static targets => targets.Target(TargetSpec.Player())",
            (Drawers.Target { Slot: 0 }, [var target]) when target == TargetSpec.Opponent() =>
                "static targets => targets.Target(TargetSpec.Opponent())",
            _ => null,
        };
        if (declare is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        if (spell.Targets.Count != 0) writer.Namespaces.Add("Majik.Core.Targeting");
        return mill.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing($"Spell({declare},\n            {source})", [.. writer.Namespaces]) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Self is not { } kind || TryRender(reading) is not { } line || ReadAction(line) is not { Who: "you" } action)
            return null;
        var self = "this " + kind;
        TriggerDef? when = action.Trigger switch
        {
            "enters" => new TriggerDef.EntersSelf(self),
            "dies" => new TriggerDef.DiesSelf(self),
            "enters or dies" => new TriggerDef.EntersOrDiesSelf(self),
            _ => null,
        };
        return when is null ? null
            : Seq.Of<AbilityDef>(new TriggeredAbilityDef(when, new EffectDef.Mill(new Drawers.You(), QuantityDef.Of(action.Amount))));
    }
}

public sealed class FightFamily() : KeywordActionLineFamily(KeywordActionFamilies.Fight), IAbilitySourceWriter
{
    // CR 701.14 — the spell of the line is the typed fight (CR 115.1a: its two targets are the spell's).
    public override Definitions.SpellDef? DefineSpell(LineReading reading) =>
        reading is { Family: KeywordActionFamilies.Fight, Self: null, Rest: null } && PrintLine(reading) is not null
            ? Families.TargetedFightEffectFamily.SpellOf(reading.Parameters.Split(';')[1])
            : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteSpell(Definitions.SpellDef spell, string cardName) =>
        spell is { Effect: Definitions.EffectDef.Fight { First: 0, Second: 1, MayFight: false } }
        && Families.TargetedFightEffectFamily.Sources([.. spell.Targets]) is var (mine, theirs)
            ? AbilitySourceCall.Needing(
                $"Spell(static targets => targets.Target({mine}).Target({theirs}),\n            new EffectDef.Fight(0, 1))",
                Families.TargetedFightEffectFamily.SourceNamespaces)
            : null;
}

public sealed class InvestigateFamily() : FixedKeywordActionLineFamily(KeywordActionFamilies.Investigate)
{
    private protected override bool Claims(KeywordActionLine action) => true;

    public override SpellDef? DefineSpell(LineReading reading) => ReadTargetlessSpell(reading);
}

public sealed class ProliferateFamily() : FixedKeywordActionLineFamily(KeywordActionFamilies.Proliferate)
{
    private protected override bool Claims(KeywordActionLine action) => true;

    public override SpellDef? DefineSpell(LineReading reading) => ReadTargetlessSpell(reading);
}

public sealed class ExploreFamily() : KeywordActionLineFamily(KeywordActionFamilies.Explore)
{
    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (reading.Self is not { } kind || TryRender(reading) is not { } line || ReadAction(line) is not { } action)
            return null;
        var self = "this " + kind;
        TriggerDef? when = action.Trigger switch
        {
            "enters" => new TriggerDef.EntersSelf(self),
            "dies" => new TriggerDef.DiesSelf(self),
            "enters or dies" => new TriggerDef.EntersOrDiesSelf(self),
            _ => null,
        };
        return when is null ? null : Seq.Of<AbilityDef>(new TriggeredAbilityDef(when,
            new EffectDef.ExploreTriggeringPermanent(new Affected.ThisObject("it"))));
    }
}

public sealed class AmassFamily() : FixedKeywordActionLineFamily(KeywordActionFamilies.Amass);

public sealed class AdaptFamily() : FixedKeywordActionLineFamily(KeywordActionFamilies.Adapt);

public sealed class PopulateFamily() : FixedKeywordActionLineFamily(KeywordActionFamilies.Populate);

/// <summary>The historical trigger and activation citations deliver the shared row's instruction.</summary>
public abstract class FixedKeywordActionLineFamily : KeywordActionLineFamily
{
    private static readonly IReadOnlyList<FixedKeywordActionLineFamily> ActivationFamilies = [new AdaptFamily(), new PopulateFamily()];

    private protected FixedKeywordActionLineFamily(string action) : base(action) { }

    internal static bool ReadsActivation(string line) => ActivationFamilies.Any(family => family.ReadAction(line) is not null);

    internal static ActivatedAbilityDef? ReadActivation(string words)
    {
        var source = TriggeredLineFamily.Host(null);
        var session = Grammar.Engine.Start(source);
        return ActivatedFrameFamily.Read(new Phrase(words, source), session,
            static (body, grammar) => InstructionRows.Read(body, grammar, InstructionHost.Activation,
                TriggerOffer.Source | TriggerOffer.SourcePermanent));
    }

    // An unframed action is the keyword-action row of InstructionSpellFamily.
    private protected override bool Claims(KeywordActionLine action) => action.Trigger.Length > 0 || action.Cost.Length > 0;

    private protected SpellDef? ReadTargetlessSpell(LineReading reading)
    {
        if (reading.Self is not null || TryRender(reading) is not { } words) return null;
        var session = Grammar.Engine.Start();
        return InstructionRows.Read(new Phrase(words.TrimEnd('.')), session, InstructionHost.Spell, TriggerOffer.Source)
            is { } effect && session.Targets.Count == 0 ? new SpellDef(Seq<Targeting.TargetSpec>.Empty, effect) : null;
    }

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (TryRender(reading) is not { } words || ReadAction(words) is not { } action) return null;
        if (action.Cost.Length > 0)
            return ReadActivation(words) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

        if (action.Trigger.Length == 0 || reading.Self is not { } kind) return null;
        var row = TriggeredLineFamily.Host("this " + kind);
        return Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(words, row, out _) is { } trigger ? Seq.Of<AbilityDef>(trigger) : null;
    }
}

public sealed class ExertFamily() : KeywordActionLineFamily(KeywordActionFamilies.Exert);

/// <summary>
/// "Connive" (CR 701.50): the action is proved (the mechanism proofs of <see cref="KeywordActionFamilies.Connive"/>), and
/// no printed line of the pool has a reader yet: a card that connives is proved card by card.
/// </summary>
public sealed class ConniveFamily() : KeywordActionLineFamily(KeywordActionFamilies.Connive)
{
    public override bool ReadsNoLineYet => true;
}

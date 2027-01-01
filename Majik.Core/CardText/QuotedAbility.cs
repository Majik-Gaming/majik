using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Combat;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Majik.Core.Tokens;

namespace Majik.Core.CardText;

/// <summary>
/// An ability a token is created with, printed in quotes inside the token instruction (CR 111.3). The quote is read by the
/// ability frames against a card that stands for the token, so "this token" is a whole reference to it (CR 201.5), and it is
/// read whole: it must print back exactly. A quote inside the quote is printed in single quotes, and a third level is not
/// read.
/// </summary>
internal static class QuotedAbility
{
    private const char Quote = '"';
    private const char Inner = '\'';

    /// <summary>What stands in a quote for the granting card's name (CR 201.5a) while the quote is read: a private-use
    /// character that no card text holds.</summary>
    internal const string GranterMark = "\uE000";

    /// <summary>A quote that names its granter is read only if the frame uses that reference, and a frame that uses it
    /// only from a quote that names it.</summary>
    internal static bool UsesGranterAsPrinted(string marked, TriggeredAbilityDef frame) =>
        marked.Contains(GranterMark, StringComparison.Ordinal) == frame.NamesGranter;

    /// <summary>Where the quote a phrase ends in opens: the first double quote, or the first single quote after "with" or "and",
    /// so an apostrophe in a word is no quote. Negative when the phrase ends in no quote.</summary>
    internal static int OpeningOf(string text)
    {
        var outer = text.IndexOf(Quote, StringComparison.Ordinal);
        if (outer >= 0) return outer;
        if (text.Length == 0 || text[^1] != Inner) return -1;
        var with = text.IndexOf($" with {Inner}", StringComparison.Ordinal);
        var and = text.IndexOf($" and {Inner}", StringComparison.Ordinal);
        if (with >= 0 && (and < 0 || with < and)) return with + " with ".Length;
        return and < 0 ? -1 : and + " and ".Length;
    }

    // The static grant families use one complete double-quoted ability at the end of the line.
    internal static bool TrySplitStatic(string line, out string head, out string quote)
    {
        return TrySplitStaticList(line, out head, out quote) && StaticList(quote) is { Second: null };
    }

    // CR 113.2c. Keep the printed join in the citation; an apostrophe is never a delimiter here.
    internal static bool TrySplitStaticList(string line, out string head, out string payload)
    {
        head = payload = "";
        var open = OpeningOf(line);
        if (open <= 1 || line[open - 1] != ' ' || line[^1] != Quote || line.Length <= open + 2) return false;
        payload = line[(open + 1)..^1];
        if (StaticList(payload) is null) return false;
        head = line[..(open - 1)];
        return true;
    }

    internal static (string First, string? Second)? StaticList(string payload)
    {
        const string join = "\" and \"";
        var close = payload.IndexOf(Quote);
        if (close < 0) return payload.Length == 0 ? null : (payload, null);
        if (close == 0 || !payload.AsSpan(close).StartsWith(join, StringComparison.Ordinal)) return null;
        var second = payload[(close + join.Length)..];
        return second.Length > 0 && !second.Contains(Quote, StringComparison.Ordinal)
            ? (payload[..close], second) : null;
    }

    /// <summary>Cut a phrase that ends in one quote into the words before " with " or " and " and the quoted words.</summary>
    internal static bool TrySplit(string text, out string head, out string join, out string quoted)
    {
        head = join = quoted = "";
        var open = OpeningOf(text);
        if (open <= 0 || text.Length < open + 2 || text[open] != text[^1]) return false;
        quoted = text[(open + 1)..^1];
        if (quoted.Contains(Quote, StringComparison.Ordinal) || text[^1] == Inner && OpeningOf(quoted) >= 0) return false;
        var before = text[..open];
        (join, var length) = before switch
        {
            _ when before.EndsWith(" with ", StringComparison.Ordinal) => ("with", " with ".Length),
            _ when before.EndsWith(" and ", StringComparison.Ordinal) => ("and", " and ".Length),
            _ when before.EndsWith(". It has ", StringComparison.Ordinal) => ("It has", ". It has ".Length),
            _ when before.EndsWith(". They have ", StringComparison.Ordinal) => ("They have", ". They have ".Length),
            _ => ("", 0),
        };
        if (length == 0) return false;
        head = before[..^length];
        return true;
    }

    /// <summary>The ability the quoted words are, or null when they are not one ability read whole.</summary>
    internal static FrameDef? Read(string quoted, Seq<CardSubtype> subtypes) => Read(quoted, Token(subtypes));

    /// <summary>The same, read against a card that stands for the permanent that has the ability, so "this creature" (or the
    /// permanent's other noun) is that permanent (CR 201.5).</summary>
    internal static FrameDef? Read(string quoted, CardEntity bearer)
    {
        try
        {
            return Grammar.Engine.ReadAbilitySyntax<FrameDef>(quoted, bearer, out _) is { } frame
                && Print(frame, bearer) == quoted ? frame : null;
        }
        catch (Grammar.ConflictException)
        {
            return null;
        }
    }

    internal static QuotedAbilityDef? ReadPermanent(string quoted, Seq<CardSubtype> subtypes,
        string? name, CardType? extraType, bool legendary, TokenQuoteJoin join)
    {
        using var ownScope = LineReadingCache.Current is null ? LineReadingCache.Enter() : null;
        var cache = LineReadingCache.Current!.TokenQuotes ??= [];
        var key = (quoted, subtypes, name, extraType, legendary, join);
        if (!cache.TryGetValue(key, out var read))
            cache[key] = read = ReadTokenLine(quoted, subtypes, name, extraType, legendary, join);
        return read;
    }

    private static QuotedAbilityDef? ReadTokenLine(string quoted, Seq<CardSubtype> subtypes,
        string? name, CardType? extraType, bool legendary, TokenQuoteJoin join)
    {
        // A nested token quote returns to double delimiters when read as its own permanent line.
        var open = OpeningOf(quoted);
        var standalone = open >= 0 && quoted[open] == Inner
            ? string.Concat(quoted.AsSpan(0, open), "\"", quoted.AsSpan(open + 1, quoted.Length - open - 2), "\"")
            : quoted;
        var type = (legendary ? "Legendary " : "") + "Token " + (extraType is { } extra ? extra + " " : "") + "Creature";
        var bearer = new CardEntity
        {
            Name = name ?? TokenFactory.UnstatedName(subtypes),
            TypeLine = $"{type} — {string.Join(' ', subtypes.Select(SubtypeNames.Printed))}",
            OracleText = standalone,
        };
        if (ReadPermanentLine(bearer, standalone) is not { } read)
            return null;
        var reference = read.Reading.Self?.ToLowerInvariant() switch
        {
            "this token" => TokenQuoteReference.Token,
            "this creature" => TokenQuoteReference.Creature,
            _ => TokenQuoteReference.None,
        };
        if (read.Abilities is [TriggeredAbilityDef or ActivatedAbilityDef]) reference = TokenQuoteReference.None;
        var ability = new QuotedAbilityDef(read.Abilities, join, reference);
        return ability.CanBind && TryRender(ability) == quoted ? ability : null;
    }

    internal static GeneratedLine? ReadPermanentLine(CardEntity bearer, string text)
    {
        var lines = PrintedLines.Of(bearer);
        return lines is [_, var line] && line.Text == text
            ? DefinitionGenerator.ReadPermanentLine(bearer, line) : null;
    }

    // CR 113.8, 201.5a. The standalone reading is on the bearer. An explicit granter reference still uses
    // the frame grammar, where the marked object is in scope.
    internal static TriggeredAbilityDef? ReadLiveTrigger(string quote, CardEntity bearer)
    {
        if (!quote.Contains(GranterMark, StringComparison.Ordinal))
        {
            var standalone = new CardEntity { Name = bearer.Name, TypeLine = bearer.TypeLine, OracleText = quote };
            if (ReadPermanentLine(standalone, quote)?.Abilities is [TriggeredAbilityDef trigger]) return trigger;
        }
        return Read(quote, bearer) as TriggeredAbilityDef;
    }

    // CR 113.8, 602.1. Use the reader of the same ability on a permanent that has it printed.
    internal static ActivatedAbilityDef? ReadActivation(string quote, string bearerType) =>
        ReadPermanentLine(new CardEntity { TypeLine = bearerType, OracleText = quote }, quote)?.Abilities is [ActivatedAbilityDef activation]
        && IsBattlefieldActivation(activation) ? activation : null;

    // Not given yet: a limit on its uses in a turn, which each giver would count apart (CR 602.5c), and an ability that makes
    // mana, alone or among other instructions, which would be a mana ability (CR 605.1a).
    internal static bool IsBattlefieldActivation(ActivatedAbilityDef activation) =>
        activation is { ActivatedFrom: null, Boast: false, MaxSpeed: false, Timing.OnceEachTurn: false }
        && !MakesMana(activation.Effect)
        && !activation.Reads.Any();

    private static bool MakesMana(EffectDef effect) =>
        effect is EffectDef.AddMana or EffectDef.AddFixedMana or EffectDef.AddManaOfChosenColor
        || effect.InnerEffects.Any(MakesMana);

    internal static TapManaDef? ReadTapMana(string quote, string bearerType)
    {
        var bearer = new CardEntity { Name = "", TypeLine = bearerType, OracleText = quote };
        return ReadPermanentLine(bearer, quote)?.Abilities is [TapManaDef { IsPlainTap: true, SacrificeSelf: false } mana]
            ? mana : null;
    }

    // CR 113.2c, 113.8. An ability a resolving effect gives: a trigger, an activation or a mana ability, read on a card
    // of the bearer's types and printed back exactly.
    internal static AbilityDef? ReadGiven(string quote, CardEntity bearer)
    {
        AbilityDef? ability;
        if (StaticGrantFamily.IsTriggerQuote(quote))
            ability = Read(quote, bearer) as TriggeredAbilityDef ?? ReadLiveTrigger(quote, bearer);
        else
        {
            var standalone = new CardEntity { Name = "", TypeLine = bearer.TypeLine, OracleText = quote };
            ability = ReadPermanentLine(standalone, quote)?.Abilities is [ActivatedAbilityDef or TapManaDef]
                and [var printed] ? printed : Read(quote, bearer) as ActivatedAbilityDef;
        }

        return ability is not null && EffectDef.GrantQuotedThisTurn.CanGive(ability) && PrintGiven(ability, bearer) == quote
            ? ability : null;
    }

    internal static string? PrintGiven(AbilityDef ability, CardEntity bearer)
    {
        try
        {
            return ability switch
            {
                TriggeredAbilityDef trigger => Print(trigger, bearer),
                ActivatedAbilityDef activation => AbilitySource.PrintedLine(activation, out _),
                TapManaDef mana => PrintMana(mana, bearer),
                _ => null,
            };
        }
        catch (InvalidOperationException)
        {
            // A frame no family prints is not read here.
            return null;
        }
    }

    private static string? PrintMana(TapManaDef mana, CardEntity bearer)
    {
        if (mana.SacrificeSelf)
            return SacrificeForManaFamily.Print(mana, "this " + bearer.TypeLine.Split(' ')[0].ToLowerInvariant());
        var output = mana.Outputs is [var one] ? one
            : mana.Outputs == Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}") ? "one mana of any color" : null;
        return mana.IsPlainTap && output is not null ? $"{{T}}: Add {output}." : null;
    }

    // CR 707.9a: a copy brings each complete frame to its new bearer. A linked half or an ability
    // referring to an outside granter cannot stand on its own.
    internal static bool CanCopy(FrameDef frame) => frame switch
    {
        TriggeredAbilityDef { NamesGranter: false, FunctionsIn: Zones.ZoneType.Battlefield } trigger =>
            trigger.When is not TriggerDef.Reflexive && !trigger.Reads.Any() && trigger.Sets is null,
        ActivatedAbilityDef { ActivatedFrom: null } activation => !activation.Reads.Any() && activation.Sets is null,
        TapManaDef { IsPlainTap: true, SacrificeSelf: false } => true,
        QuotedAbilityDef { Join: TokenQuoteJoin.With, CanBind: true, Reference: TokenQuoteReference.Creature or TokenQuoteReference.Token } quote =>
            quote.Abilities.All(ability => ability is AbilityDef.Keyword),
        _ => false,
    };

    private static readonly CardEntity CopyBearer = new() { Name = "", TypeLine = "Artifact Enchantment Creature" };

    internal static FrameDef? ReadCopy(string words) =>
        (Read(words, CopyBearer) ?? ReadGiven(words, CopyBearer) as FrameDef
            ?? (words.StartsWith("This ", StringComparison.Ordinal)
                ? ReadPermanent(words, default, null, null, legendary: false, TokenQuoteJoin.With) : null))
            is { } frame && CanCopy(frame) && PrintCopy(frame) == words ? frame : null;

    internal static string? PrintCopy(FrameDef frame) => CanCopy(frame)
        ? frame is QuotedAbilityDef quote ? TryRender(quote) : PrintGiven(frame, CopyBearer) : null;

    internal static string? SourceOfCopy(FrameDef frame, DefinitionSourceWriter writer) =>
        frame is QuotedAbilityDef quote ? SourceOf(quote, writer) : SourceOfGiven(frame, writer);

    internal static string? SourceOfGiven(AbilityDef ability, DefinitionSourceWriter writer) => ability switch
    {
        TriggeredAbilityDef trigger => TriggeredLineFamily.SourceOf(trigger, writer),
        ActivatedAbilityDef activation => ActivatedLineFamily.StaticGrantSource(activation, writer),
        TapManaDef mana => $"new TapManaDef(Seq.Of({string.Join(", ", mana.Outputs.Select(DefinitionLiterals.Literal))})"
            + (mana.SacrificeSelf ? ", SacrificeSelf: true" : "") + (mana.Tap ? ")" : ", Tap: false)"),
        _ => null,
    };

    internal static string Render(QuotedAbilityDef ability) =>
        TryRender(ability) ?? throw new InvalidOperationException("The quoted ability has no printed form.");

    private static string? TryRender(QuotedAbilityDef ability)
    {
        if (ability.Abilities is [FrameDef frame] && frame is TriggeredAbilityDef or ActivatedAbilityDef)
            return Print(frame, Token(default));

        var noun = ability.Reference switch
        {
            TokenQuoteReference.Token => "token",
            TokenQuoteReference.Creature => "creature",
            _ => null,
        };
        if (noun is null) return null;
        return ability.Abilities is [TapManaDef mana]
            ? SacrificeForManaFamily.Print(mana, "this " + noun)
            : BlockingRestrictionFamily.Print(ability.Abilities, "This " + noun);
    }

    internal static string? SourceOf(QuotedAbilityDef quote, DefinitionSourceWriter writer)
    {
        var sources = new List<string>(quote.Abilities.Count);
        foreach (var ability in quote.Abilities)
        {
            var source = ability switch
            {
                TriggeredAbilityDef trigger => TriggeredLineFamily.SourceOf(trigger, writer),
                AbilityDef.Keyword marker => MarkerSource(marker, writer),
                _ => NestedSource(ability, writer),
            };
            if (source is null) return null;
            sources.Add(source);
        }

        var reference = quote.Reference == TokenQuoteReference.None ? "" : $", TokenQuoteReference.{quote.Reference}";
        writer.Namespaces.Add("Majik.Core.Layers");
        return $"new QuotedAbilityDef(Seq.Of<AbilityDef>({string.Join(", ", sources)}), TokenQuoteJoin.{quote.Join}{reference})";
    }

    private static string? MarkerSource(AbilityDef.Keyword marker, DefinitionSourceWriter writer)
    {
        var name = marker.Name switch
        {
            CombatAbilities.CantBlock => nameof(CombatAbilities.CantBlock),
            CombatAbilities.Unblockable => nameof(CombatAbilities.Unblockable),
            CombatAbilities.CanBlockOnlyFlying => nameof(CombatAbilities.CanBlockOnlyFlying),
            _ => null,
        };
        return name is null ? null : writer.Using("Majik.Core.Combat", $"new AbilityDef.Keyword(CombatAbilities.{name})");
    }

    private static string? NestedSource(AbilityDef ability, DefinitionSourceWriter writer)
    {
        try
        {
            var call = AbilitySource.Write(writer.CardName, 0, ability, AbilitySource.Writers);
            if (!call.Call.StartsWith("WithAbility(", StringComparison.Ordinal)) return null;
            writer.Namespaces.UnionWith(call.Namespaces);
            return call.Call["WithAbility(".Length..^1];
        }
        catch (NotSupportedException)
        {
            return ability is ActivatedAbilityDef activation ? LegacyActivationSource(activation, writer) : null;
        }
    }

    internal static string? LegacyActivationSource(ActivatedAbilityDef activation, DefinitionSourceWriter writer) =>
        PumpUntilEndOfTurnFamily.TokenActivationSource(activation, writer);

    internal static string Render(FrameDef frame, Seq<CardSubtype> subtypes) =>
        frame is QuotedAbilityDef quote ? Render(quote) : Print(frame, Token(subtypes));

    // The ability is printed inside quotes, so a quote of its own is a single one.
    private static string Print(FrameDef frame, CardEntity token) =>
        Grammar.Engine.Start(token).Render(NodeKind.Ability, frame).Replace(Quote, Inner);

    // CR 111.4. A token is named for its subtypes; the reader needs only what it calls itself.
    private static CardEntity Token(Seq<CardSubtype> subtypes) =>
        new() { Name = "", TypeLine = $"Token Creature — {string.Join(' ', subtypes)}" };
}

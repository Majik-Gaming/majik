using System.Collections.Frozen;
using System.Reflection;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Layers;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Majik.Core.Tests.CardText;

/// <summary>Classifies string values in the syntax the definition writers emit. The approved inputs name
/// the engine declaration and parameter. The declarations supply the actual argument order and names.</summary>
internal sealed partial class GeneratedBuilderLiterals(CardEntity? suppliedCard, string? expectedClass)
{
    private enum Rule
    {
        Refuse, SacrificeNoun, TapNoun, FlavorWord, Source, MarkedSource, ThisObject, Keyword, ProtectionQualityText, Marker, PlainKeyword,
        FilterKeyword, KeywordSequence, KeywordFamilySequence, KeywordFamily, ManaSequence, SequenceItem, TargetCreature, TargetsLambda, CostsLambda,
        CardMana, ManaCost, PrintedPrice, FixedManaCost, ManaOutput, PrintedTokenName, VoteSequence, VoteWord, EventPermanent, ReturnNoun, PrintedPower, PrintedToughness,
        HeldSubject, PrintedFilterName, ExileDurationSource, PrintedSpendWords, PrintedClause, HostReference, CounterPlacementSource,
        DepartureController, CountingSpellName, CountedCardName,
    }

    private static readonly FrozenDictionary<string, Call[]> Constructors = new[]
    {
        Constructor(typeof(CostDef.Mana), "cost", Rule.ManaCost),
        Constructor(typeof(EquipDef), nameof(EquipDef.Cost), Rule.ManaCost),
        Constructor(typeof(HarmonizeDef), nameof(HarmonizeDef.Cost), Rule.ManaCost),
        Constructor(typeof(EscapeDef), nameof(EscapeDef.Cost), Rule.ManaCost),
        Constructor(typeof(SuspendDef), nameof(SuspendDef.Mana), Rule.FixedManaCost),
        Constructor(typeof(KickerDef), nameof(KickerDef.ManaText), Rule.PrintedPrice),
        Constructor(typeof(KickedEntryCountersDef), nameof(KickedEntryCountersDef.GrantedKeyword), Rule.PlainKeyword),
        Constructor(typeof(TapManaDef), nameof(TapManaDef.Outputs), Rule.ManaSequence),
        Constructor(typeof(AlternateTapManaDef), nameof(AlternateTapManaDef.Output), Rule.ManaOutput),
        Constructor(typeof(EffectDef.AddFixedMana), nameof(EffectDef.AddFixedMana.Mana), Rule.ManaOutput),
        Constructor(typeof(TappedForManaDef), nameof(TappedForManaDef.Adds), Rule.ManaOutput),
        Constructor(typeof(SpendOnlyDef), nameof(SpendOnlyDef.Words), Rule.PrintedSpendWords),
        Constructor(typeof(CostDef.Sacrifice), "noun", Rule.SacrificeNoun),
        Constructor(typeof(CostDef.TapPermanents), "noun", Rule.TapNoun),
        Constructor(typeof(CostDef.ReturnPermanents), "noun", Rule.ReturnNoun),
        Constructor(typeof(CostDef.PutCounters), nameof(CostDef.PutCounters.PrintedReference), Rule.CounterPlacementSource),
        Constructor(typeof(CostDef.RemoveCounters), nameof(CostDef.RemoveCounters.PrintedReference), Rule.Source),
        Constructor(typeof(CostDef.ExileSelf), nameof(CostDef.ExileSelf.PrintedReference), Rule.Source),
        Constructor(typeof(ActivatedAbilityDef), "flavorWord", Rule.FlavorWord),
        Constructor(typeof(LifeGainReplacementDef), nameof(LifeGainReplacementDef.AbilityWord), Rule.FlavorWord),
        Constructor(typeof(Affected.ThisObject), nameof(Affected.ThisObject.PrintedReference), Rule.ThisObject),
        Constructor(typeof(CopiedObject.ThisObject), nameof(CopiedObject.ThisObject.PrintedReference), Rule.ThisObject),
        Constructor(typeof(CopiedObject.TriggeringPermanent), nameof(CopiedObject.TriggeringPermanent.Words), Rule.EventPermanent),
        Constructor(typeof(Affected.TriggeringPermanent), nameof(Affected.TriggeringPermanent.PrintedReference), Rule.EventPermanent),
        Constructor(typeof(EffectDef.ReturnSelfToOwnersHand), nameof(EffectDef.ReturnSelfToOwnersHand.PrintedReference), Rule.Source),
        Constructor(typeof(EffectDef.AttachSource), nameof(EffectDef.AttachSource.PrintedSource), Rule.MarkedSource),
        Constructor(typeof(EffectDef.BecomeCopy), nameof(EffectDef.BecomeCopy.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersSelf), nameof(TriggerDef.EntersSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.DiesSelf), nameof(TriggerDef.DiesSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.SpellCast.ManaValueTest.EqualsCounters),
            nameof(TriggerDef.SpellCast.ManaValueTest.EqualsCounters.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersSelfDuringStep), nameof(TriggerDef.EntersSelfDuringStep.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.DamageReceivedSelf), nameof(TriggerDef.DamageReceivedSelf.PrintedReference), Rule.Source),
        Constructor(typeof(DamageSubject), nameof(DamageSubject.Self), Rule.Source),
        Constructor(typeof(TriggerDef.SelfCounterState), nameof(TriggerDef.SelfCounterState.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.AttacksSelf), nameof(TriggerDef.AttacksSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.BecomesTarget), nameof(TriggerDef.BecomesTarget.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.AttacksOrBlocksSelf), nameof(TriggerDef.AttacksOrBlocksSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersOrDiesSelf), nameof(TriggerDef.EntersOrDiesSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.EntersOrAttacksSelf), nameof(TriggerDef.EntersOrAttacksSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.CombatDamageSelf), nameof(TriggerDef.CombatDamageSelf.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.ObjectEnters), nameof(TriggerDef.ObjectEnters.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.ObjectLeaves), nameof(TriggerDef.ObjectLeaves.PrintedReference), Rule.Source),
        Constructor(typeof(DurationDef.Conditional), "sourceWords", Rule.Source),
        Constructor(typeof(AbilityDef.Keyword), nameof(AbilityDef.Keyword.Name), Rule.Keyword),
        Constructor(typeof(ProtectionGrantDef), "text", Rule.ProtectionQualityText),
        Constructor(typeof(CountAsNamedCardDef),
            (nameof(CountAsNamedCardDef.Spell), Rule.CountingSpellName),
            (nameof(CountAsNamedCardDef.CountedName), Rule.CountedCardName)),
        Constructor(typeof(ProtectionDef), "text", Rule.ProtectionQualityText),
        Constructor(typeof(GraveyardCreatureKeywordGrantDef), nameof(GraveyardCreatureKeywordGrantDef.KeywordName), Rule.PlainKeyword),
        Constructor(typeof(EffectDef.LoseKeyword), nameof(EffectDef.LoseKeyword.Keyword), Rule.PlainKeyword),
        Constructor(typeof(EffectDef.ShareKeywords), "families", Rule.KeywordFamilySequence),
        Constructor(typeof(EffectDef.CreateCreatureTokens), nameof(EffectDef.CreateCreatureTokens.Keywords), Rule.KeywordSequence),
        Constructor(typeof(EffectDef.Vote), nameof(EffectDef.Vote.Options), Rule.VoteSequence),
        Constructor(typeof(QuantityDef.VotesFor), nameof(QuantityDef.VotesFor.Option), Rule.VoteWord),
        Constructor(typeof(QuantityDef.SourceCounters), nameof(QuantityDef.SourceCounters.PrintedReference), Rule.ThisObject),
        Constructor(typeof(QuantityDef.SourcePower), nameof(QuantityDef.SourcePower.PrintedReference), Rule.Source),
        Constructor(typeof(ConditionDef.SelfHasFewerCounters), nameof(ConditionDef.SelfHasFewerCounters.PrintedReference), Rule.ThisObject),
        Constructor(typeof(ConditionDef.ChoseOtherRingBearer), nameof(ConditionDef.ChoseOtherRingBearer.Self), Rule.Source),
        Constructor(typeof(ConditionDef.SourceEnteredThisTurn), nameof(ConditionDef.SourceEnteredThisTurn.Subject), Rule.Source),
        Constructor(typeof(EffectDef.AnimateSelf), nameof(EffectDef.AnimateSelf.Keywords), Rule.KeywordSequence),
        Constructor(typeof(CopyExceptionsDef), nameof(CopyExceptionsDef.AddKeywords), Rule.KeywordSequence),
        Constructor(typeof(EffectDef.BecomeForm), nameof(EffectDef.BecomeForm.PrintedReference), Rule.Source),
        Constructor(typeof(TriggerDef.Reflexive), nameof(TriggerDef.Reflexive.Instruction), Rule.PrintedClause),
    }.Concat(TriggerProduct.Events.OfType<WatchedTriggerEventRow>()
        .Where(row => row.SourceReferenceParameter is not null)
        .Select(row => row.HostReferenceParameter is { } host
            // An Aura's or Equipment's form also names its host.
            ? Constructor(row.TriggerType, (row.SourceReferenceParameter!, Rule.Source), (host, Rule.HostReference))
            : Constructor(row.TriggerType, row.SourceReferenceParameter!, Rule.Source)))
        .SelectMany(entry => Names(entry.Owner).Select(name => (name, entry.Calls)))
        .ToFrozenDictionary(entry => entry.name, entry => entry.Calls, StringComparer.Ordinal);

    private static readonly Call[] WithKeyword = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.WithKeyword), "keyword", Rule.Marker);
    private static readonly Call[] PrintedPrice = Methods(typeof(AlternativeCastPriceFamily),
        nameof(AlternativeCastPriceFamily.ReadPrice), "words", Rule.PrintedPrice);
    private static readonly Call[] Grant = Methods(typeof(EffectDef), nameof(EffectDef.Grant), "keywords", Rule.Keyword);
    private static readonly Call[] AddKeywords = Methods(typeof(AbilityChange), nameof(AbilityChange.AddKeywords), "keywords", Rule.PlainKeyword);
    private static readonly Call[] RemoveKeyword = Methods(typeof(AbilityChange), nameof(AbilityChange.RemoveKeyword), "keyword", Rule.PlainKeyword);
    private static readonly Call[] HasKeyword = Methods(typeof(ObjectFilter), nameof(ObjectFilter.HasKeyword), "keyword", Rule.FilterKeyword);
    private static readonly Call[] Named = Methods(typeof(ObjectFilter), nameof(ObjectFilter.Named), "name", Rule.PrintedFilterName);
    private static readonly Call[] TapChosenX = Methods(typeof(CostDef.TapPermanents), nameof(CostDef.TapPermanents.ChosenX), "noun", Rule.TapNoun);
    private static readonly Call[] Mana = Methods(typeof(CostListBuilder), nameof(CostListBuilder.Mana), "cost", Rule.ManaCost);
    private static readonly Call[] Target = Methods(typeof(TargetListBuilder), nameof(TargetListBuilder.Target), "phrase", Rule.TargetCreature);
    private static readonly Call[] Sequence = Methods(typeof(Seq), nameof(Seq.Of), "items", Rule.SequenceItem);
    private static readonly FrozenDictionary<string, Call[]> CardFactories = typeof(CardDefinition)
        .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
        .Where(method => method.ReturnType == typeof(CardDefinitionBuilder))
        .GroupBy(method => method.Name, StringComparer.Ordinal)
        .ToFrozenDictionary(group => group.Key, group => group.Select(method => new Call(method, method.Name == nameof(CardDefinition.CreatureWithStarStats)
                ? [("manaCost", Rule.CardMana), ("power", Rule.PrintedPower), ("toughness", Rule.PrintedToughness)]
                : [("manaCost", Rule.CardMana)])).ToArray(), StringComparer.Ordinal);
    private static readonly FrozenSet<string> FluentMethods = typeof(CardDefinitionBuilder)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(method => method.ReturnType == typeof(CardDefinitionBuilder)).Select(method => method.Name)
        .Append(nameof(CrewDefinitions.WithCrew))
        .Append(nameof(MaxSpeedDefinitions.WithMaxSpeed))
        .Append(nameof(StationDefinitions.WithStation)).Append(nameof(StationSymbolDefinitions.WithStationSymbol)).ToFrozenSet(StringComparer.Ordinal);
    private static readonly FrozenSet<string> CostMethods = typeof(CostListBuilder)
        .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Where(method => method.ReturnType == typeof(CostListBuilder)).Select(method => method.Name).ToFrozenSet(StringComparer.Ordinal);
    private static readonly Call[] ActivatedTargets = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.Activated), "targets", Rule.TargetsLambda);
    private static readonly Call[] ActivatedCosts = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.Activated), "costs", Rule.CostsLambda);
    private static readonly Call[] Spell = Methods(typeof(CardDefinitionBuilder), nameof(CardDefinitionBuilder.Spell), "targets", Rule.TargetsLambda);

    private static readonly FrozenSet<string> Keywords = KeywordNames.All.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private TypeDeclarationSyntax? _cardType;
    private CardEntity? _card;
    private string? _lastReference;
    private bool _isLastReference;

    public bool Allows(LiteralExpressionSyntax literal)
    {
        if (!literal.IsKind(SyntaxKind.StringLiteralExpression) || literal.ContainsDiagnostics) return false;
        var value = literal.Token.ValueText;
        if (literal.Parent is EqualsValueClauseSyntax
            { Parent: VariableDeclaratorSyntax { Identifier.ValueText: "CardName", Parent.Parent: FieldDeclarationSyntax field } }
            && field.Modifiers.Any(SyntaxKind.ConstKeyword) && field.Declaration.Type is PredefinedTypeSyntax type
            && type.Keyword.IsKind(SyntaxKind.StringKeyword))
            return CardAt(literal)?.Name == value;
        if (FaceOrdinal(literal) is { } ordinal)
            return CardAt(literal)?.Faces is { Count: 2 } faces && faces[ordinal].Name == value;

        var rule = literal.Parent switch
        {
            ArgumentSyntax argument => ArgumentRule(argument),
            AssignmentExpressionSyntax assignment => InitializerRule(assignment),
            _ => Rule.Refuse,
        };
        return rule switch
        {
            Rule.SacrificeNoun => IsSacrificeNoun(value),
            Rule.TapNoun => PermanentNoun.Parse(value) is not null,
            // What the cost reader reads back: a count, then a noun in that number.
            Rule.ReturnNoun => new[] { "its", "their" }.Any(whose => Grammar.Engine.Start()
                .Read<CostDef>(NodeKind.Cost, new Phrase($"Return {value} you control to {whose} owner's hand")) is CostDef.ReturnPermanents),
            Rule.FlavorWord => ActivatedFrameFamily.IsAbilityWord(value) || PrintedLabel(literal, value),
            Rule.Source => ScopedSourceReference(literal, value),
            Rule.CounterPlacementSource => value.Length == 0
                && CardAt(literal)?.OracleText?.Contains("blight ", StringComparison.OrdinalIgnoreCase) == true
                || ScopedSourceReference(literal, value),
            // A printed pronoun can refer back to the damage source named by its cost or trigger (CR 201.5).
            Rule.MarkedSource => value is SelfReference.Mark or "It" or "it" or "he" or "she" || ScopedSourceReference(literal, value),
            Rule.ExileDurationSource => value is SelfReference.Mark or "it" || ScopedSourceReference(literal, value),
            Rule.ThisObject => value is "it" or "he" or "she" or "they" || ScopedSourceReference(literal, value),
            // "It" or "that [permanent type]": the words that name the permanent the event is about.
            Rule.EventPermanent => value == "it" || value.StartsWith("that ", StringComparison.Ordinal)
                && PermanentNoun.Parse(value["that ".Length..]) is not null,
            // CR 502.3: the printed words for what is held: a pronoun, "that [type]", "those [types]" or the source.
            Rule.HeldSubject => value is "it" or "they" || HeldNoun(value) || SourceReference(literal, value),
            // CR 118.9 — the whole printed line of an alternative price, as the card prints it.
            Rule.PrintedPrice => CardAt(literal)?.OracleText?.Contains(value, StringComparison.Ordinal) == true,
            Rule.Keyword => IsPlainKeyword(value) || IsProtection(value),
            Rule.ProtectionQualityText => ProtectionGrantDef.Read(value) is not null,
            Rule.Marker => IsPlainKeyword(value) || KeywordMarkers.IsIntrinsicCombatMarker(value),
            Rule.PlainKeyword => IsPlainKeyword(value),
            Rule.KeywordFamily => EffectDef.ShareKeywords.SupportedFamily(value),
            Rule.FilterKeyword => Keywords.Contains(value),
            Rule.PrintedFilterName => IsPrintedFilterName(CardAt(literal), value),
            Rule.CountingSpellName => IsPrintedCountingName(CardAt(literal), value, spell: true),
            Rule.CountedCardName => IsPrintedCountingName(CardAt(literal), value, spell: false),
            Rule.TargetCreature => value == "target creature",
            Rule.CardMana => value.Length == 0 || IsManaCost(value),
            // CR 208.2a: the starred numbers as the card prints them.
            Rule.PrintedPower => CardAt(literal)?.Power == value,
            Rule.PrintedToughness => CardAt(literal)?.Toughness == value,
            Rule.ManaCost => IsManaCost(value),
            Rule.FixedManaCost => IsManaCost(value) && ManaCostFamily.IsFixedCost(value),
            Rule.ManaOutput => IsProducedMana(value),
            Rule.PrintedTokenName => IsPrintedTokenName(CardAt(literal), value),
            Rule.PrintedClause => CardAt(literal)?.OracleText?.Contains(value, StringComparison.Ordinal) == true,
            Rule.HostReference => IsHostReference(value),
            Rule.DepartureController => IsDepartureController(CardAt(literal), value),
            Rule.VoteWord => IsPrintedVoteWord(CardAt(literal), value),
            // CR 106.6: the words the card prints after "Spend this mana only to", which the mana is shown with.
            Rule.PrintedSpendWords => CardAt(literal) is { } card
                && PrintedLines.Of(card).Any(line => line.Text.Contains($"Spend this mana only to {value}.", StringComparison.Ordinal)),
            _ => false,
        };
    }

    internal static bool IsDepartureController(CardEntity? card, string value) => WatchedDepartureRow.ControllerReference(value)
        && card?.OracleText?.Contains(value, StringComparison.Ordinal) == true;

    internal static bool IsHostReference(string value) => value == "equipped creature"
        || value.StartsWith("enchanted ", StringComparison.Ordinal) && PermanentNoun.Parse(value["enchanted ".Length..]) is not null;

    private static bool HeldNoun(string value) =>
        value.StartsWith("that ", StringComparison.Ordinal) && PermanentNoun.Parse(value["that ".Length..]) is not null
        || value.StartsWith("those ", StringComparison.Ordinal) && PermanentNoun.Parse(value["those ".Length..]) is not null;

    // CR 111.3, 201.5: the ability can name its own token, including a name stated in the same token instruction.
    private bool TokenSelfReference(LiteralExpressionSyntax literal, string value)
    {
        var assignment = literal.Ancestors().OfType<AssignmentExpressionSyntax>().FirstOrDefault(assignment =>
            assignment is { Left: IdentifierNameSyntax { Identifier.ValueText: nameof(EffectDef.CreateCreatureTokens.Abilities) },
                Parent: InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax owner } }
            && NamesType(owner.Type, typeof(EffectDef.CreateCreatureTokens)));
        if (assignment?.Parent is not InitializerExpressionSyntax initializer) return false;
        var name = initializer.Expressions.OfType<AssignmentExpressionSyntax>()
            .FirstOrDefault(member => member.Left is IdentifierNameSyntax
                { Identifier.ValueText: nameof(EffectDef.CreateCreatureTokens.Named) })?.Right as LiteralExpressionSyntax;
        return IsTokenSelfReference(CardAt(literal), value, name?.Token.ValueText);
    }

    // CR 201.5: a static grant's quoted ability names its bearer with "this" and the bearer's noun.
    internal static bool IsGrantedBearerReference(string value) =>
        value.ToLowerInvariant() is "this creature" or "this land" or "this artifact" or "this permanent";

    private bool ScopedSourceReference(LiteralExpressionSyntax literal, string value) =>
        TokenSelfReference(literal, value) || (BearerReference(literal, value) ?? SourceReference(literal, value));

    private static bool? BearerReference(LiteralExpressionSyntax literal, string value)
    {
        if (!IsGrantedBearerReference(value)) return null;
        var grant = literal.Ancestors().OfType<InvocationExpressionSyntax>().FirstOrDefault(call =>
            call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: nameof(ContinuousEffectDef.Of) } of
            && NamesType(of.Expression, typeof(ContinuousEffectDef))
            && call.ArgumentList.Arguments.Count > 0
            && literal.Ancestors().OfType<InvocationExpressionSyntax>().TakeWhile(inner => inner != call).Any(inner =>
                inner.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: nameof(AbilityChange.Add) } add
                && NamesType(add.Expression, typeof(AbilityChange))));
        return grant is null ? null : SelectsBearer(grant, value);
    }

    private static bool? SelectsBearer(InvocationExpressionSyntax grant, string value) => grant.ArgumentList.Arguments[0].Expression switch
    {
        MemberAccessExpressionSyntax { Name.Identifier.ValueText: nameof(Selector.AttachedTo) } attached =>
            NamesType(attached.Expression, typeof(Selector))
            && (value.Equals("this creature", StringComparison.OrdinalIgnoreCase)
                || value.Equals("this permanent", StringComparison.OrdinalIgnoreCase)) ? true : null,
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax selector } call
            when NamesType(selector.Expression, typeof(Selector)) => selector.Name.Identifier.ValueText switch
            {
                nameof(Selector.Permanents) => value.Equals("this permanent", StringComparison.OrdinalIgnoreCase)
                    || call.ArgumentList.Arguments is [{ Expression: var group }]
                    && (RequiresBearerType(group, value["this ".Length..]) || AddsBearerType(grant, value["this ".Length..])),
                nameof(Selector.AttachedToMatching) => call.ArgumentList.Arguments is
                    [{ Expression: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax filter,
                        ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax type }] } }]
                    && NamesType(filter.Expression, typeof(ObjectFilter)) && filter.Name.Identifier.ValueText == nameof(ObjectFilter.Is)
                    && NamesType(type.Expression, typeof(CardType))
                    && (value.Equals($"this {type.Name.Identifier.ValueText}", StringComparison.OrdinalIgnoreCase)
                        || value.Equals("this permanent", StringComparison.OrdinalIgnoreCase)) ? true : null,
                _ => null,
            },
        _ => null,
    };

    // CR 613.1d, 613.1f: the same effect can add a type before it grants the ability.
    private static bool AddsBearerType(InvocationExpressionSyntax grant, string type) =>
        grant.ArgumentList.Arguments.Skip(1).Any(part => part.Expression is ObjectCreationExpressionSyntax
            { Type: var layer, ArgumentList.Arguments: [{ Expression: InvocationExpressionSyntax
                { Expression: MemberAccessExpressionSyntax add, ArgumentList.Arguments: [var types, ..] } }] }
            && NamesType(layer, typeof(LayerPart.Type)) && NamesType(add.Expression, typeof(TypeChange))
            && add.Name.Identifier.ValueText == nameof(TypeChange.Add)
            && (types.NameColon is null || types.NameColon.Name.Identifier.ValueText == "types")
            && types.Expression is CollectionExpressionSyntax collection && collection.Elements.OfType<ExpressionElementSyntax>().Any(
                element => element.Expression is MemberAccessExpressionSyntax member && NamesType(member.Expression, typeof(CardType))
                    && type.Equals(member.Name.Identifier.ValueText, StringComparison.OrdinalIgnoreCase)));

    private static bool RequiresBearerType(ExpressionSyntax filter, string type) => filter switch
    {
        ParenthesizedExpressionSyntax parens => RequiresBearerType(parens.Expression, type),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.BitwiseAndExpression) =>
            RequiresBearerType(binary.Left, type) || RequiresBearerType(binary.Right, type),
        BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.BitwiseOrExpression) =>
            RequiresBearerType(binary.Left, type) && RequiresBearerType(binary.Right, type),
        InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax test,
            ArgumentList.Arguments: [{ Expression: MemberAccessExpressionSyntax cardType }] } =>
            NamesType(test.Expression, typeof(ObjectFilter)) && test.Name.Identifier.ValueText == nameof(ObjectFilter.Is)
            && NamesType(cardType.Expression, typeof(CardType))
            && type.Equals(cardType.Name.Identifier.ValueText, StringComparison.OrdinalIgnoreCase),
        _ => false,
    };

    // A multi-face factory's first argument names the card. Each following argument builds one face in order.
    private static int? FaceOrdinal(LiteralExpressionSyntax literal)
    {
        if (literal.Parent is not ArgumentSyntax
                { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax factory } call } list } name
            || list.Arguments.IndexOf(name) != 0 || !NamesType(factory.Expression, typeof(CardDefinition))
            || !CardFactories.ContainsKey(factory.Name.Identifier.ValueText))
            return null;
        SyntaxNode face = call;
        while (face.Parent is MemberAccessExpressionSyntax { Parent: InvocationExpressionSyntax next }) face = next;
        if (face.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax
            { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText:
                nameof(CardDefinition.Adventurer) or nameof(CardDefinition.Split) } outer } } faces } argument
            || !NamesType(outer.Expression, typeof(CardDefinition))) return null;
        var ordinal = faces.Arguments.IndexOf(argument) - 1;
        return ordinal is 0 or 1 ? ordinal : null;
    }

    public bool ExpectedCardIsDeclared(SyntaxNode root) => expectedClass is null
        || root is CompilationUnitSyntax { Members: [FileScopedNamespaceDeclarationSyntax
            { Name: var name, Members: [ClassDeclarationSyntax type] }] }
        && NameOf(name) == DefinitionGenerator.GeneratedNamespace && CardAt(type) is not null;

    private static Rule ArgumentRule(ArgumentSyntax argument)
    {
        if (argument.Parent is not ArgumentListSyntax list) return Rule.Refuse;
        if (list.Parent is ObjectCreationExpressionSyntax created)
            return ConstructorRule(created, list, argument);
        if (list.Parent is not InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } call)
            return Rule.Refuse;
        if (member.Name is GenericNameSyntax && member.Name.Identifier.ValueText != nameof(Seq.Of)) return Rule.Refuse;
        return member.Name.Identifier.ValueText switch
        {
            nameof(CardDefinitionBuilder.WithKeyword) when IsCardBuilder(member.Expression) => Bind(WithKeyword, list, argument),
            nameof(EffectDef.Grant) when NamesType(member.Expression, typeof(EffectDef)) => Bind(Grant, list, argument),
            nameof(AlternativeCastPriceFamily.ReadPrice) when NamesType(member.Expression, typeof(AlternativeCastPriceFamily)) =>
                Bind(PrintedPrice, list, argument),
            nameof(AbilityChange.AddKeywords) when NamesType(member.Expression, typeof(AbilityChange)) => Bind(AddKeywords, list, argument),
            nameof(AbilityChange.RemoveKeyword) when NamesType(member.Expression, typeof(AbilityChange)) => Bind(RemoveKeyword, list, argument),
            nameof(CostDef.TapPermanents.ChosenX) when NamesType(member.Expression, typeof(CostDef.TapPermanents)) => Bind(TapChosenX, list, argument),
            nameof(ObjectFilter.HasKeyword) when NamesType(member.Expression, typeof(ObjectFilter)) => Bind(HasKeyword, list, argument),
            nameof(ObjectFilter.Named) when NamesType(member.Expression, typeof(ObjectFilter))
                && call.Ancestors().OfType<ObjectCreationExpressionSyntax>()
                    .Any(owner => NamesType(owner.Type, typeof(EffectDef.SearchForLands))) => Bind(Named, list, argument),
            nameof(CostListBuilder.Mana) when IsLambdaBuilder(member.Expression, Rule.CostsLambda) => Bind(Mana, list, argument),
            nameof(TargetListBuilder.Target) when IsLambdaBuilder(member.Expression, Rule.TargetsLambda) => Bind(Target, list, argument),
            nameof(Seq.Of) when NamesType(member.Expression, typeof(Seq)) && IsStringSequence(member.Name)
                => SequenceRule(call, list, argument),
            var name when NamesType(member.Expression, typeof(CardDefinition)) && CardFactories.TryGetValue(name, out var factory)
                => Bind(factory, list, argument),
            _ => Rule.Refuse,
        };
    }

    private static Rule SequenceRule(InvocationExpressionSyntax call, ArgumentListSyntax list, ArgumentSyntax argument)
    {
        if (Bind(Sequence, list, argument) != Rule.SequenceItem) return Rule.Refuse;
        // A form's keywords are an optional member, so the writer sets them in the initializer.
        if (IsFormKeywords(call))
            return list.Arguments.All(item => item.Expression.IsKind(SyntaxKind.StringLiteralExpression))
                ? Rule.PlainKeyword : Rule.Refuse;
        if (call.Parent is not ArgumentSyntax
                { Parent: ArgumentListSyntax { Parent: ObjectCreationExpressionSyntax owner } parameters } sequence)
            return Rule.Refuse;

        // The writer emits literal strings throughout a string sequence. In an inferred Seq.Of,
        // a sibling enum or another expression changes what this call can bind to.
        if (list.Arguments.Any(item => !item.Expression.IsKind(SyntaxKind.StringLiteralExpression)))
            return Rule.Refuse;

        return ConstructorRule(owner, parameters, sequence) switch
        {
            Rule.KeywordSequence => Rule.PlainKeyword,
            Rule.KeywordFamilySequence => Rule.KeywordFamily,
            Rule.ManaSequence => Rule.ManaOutput,
            Rule.VoteSequence => Rule.VoteWord,
            _ => Rule.Refuse,
        };
    }

    private static bool IsFormKeywords(InvocationExpressionSyntax call) =>
        call.Parent is AssignmentExpressionSyntax
        {
            Left: IdentifierNameSyntax { Identifier.ValueText: nameof(EffectDef.BecomeForm.Keywords) },
            Parent: InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax owner },
        } && NamesType(owner.Type, typeof(EffectDef.BecomeForm));

    private static Rule ConstructorRule(ObjectCreationExpressionSyntax owner, ArgumentListSyntax list, ArgumentSyntax argument) =>
        Constructors.TryGetValue(NameOf(owner.Type), out var constructors) ? Bind(constructors, list, argument) : Rule.Refuse;

    private static Rule InitializerRule(AssignmentExpressionSyntax assignment)
    {
        if (assignment.Left is not IdentifierNameSyntax member || !assignment.IsKind(SyntaxKind.SimpleAssignmentExpression)
            || assignment.Parent is not InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax owner } initializer
            || initializer.ContainsDiagnostics || !initializer.IsKind(SyntaxKind.ObjectInitializerExpression)
            || initializer.Expressions.OfType<AssignmentExpressionSyntax>().Count(item =>
                item.Left is IdentifierNameSyntax name && name.Identifier.ValueText == member.Identifier.ValueText) != 1)
            return Rule.Refuse;
        return member.Identifier.ValueText switch
        {
            nameof(TriggeredAbilityDef.Word) when NamesType(owner.Type, typeof(TriggeredAbilityDef)) => Rule.FlavorWord,
            // A group-damage instruction read from marked words keeps the mark, which is no printed text.
            nameof(EffectDef.DealDamage.PrintedSource) when NamesType(owner.Type, typeof(EffectDef.DealDamage)) => Rule.MarkedSource,
            nameof(EffectDef.Exile.UntilSourceLeaves) when NamesType(owner.Type, typeof(EffectDef.Exile)) =>
                Rule.ExileDurationSource,
            nameof(EffectDef.DoesNotUntapNextStep.Subject) when NamesType(owner.Type, typeof(EffectDef.DoesNotUntapNextStep)) =>
                Rule.HeldSubject,
            nameof(ChapterDef.PrintedReference) when NamesType(owner.Type, typeof(ChapterDef)) => Rule.Source,
            nameof(Affected.TriggeringPermanentController.PrintedReference) when NamesType(owner.Type,
                typeof(Affected.TriggeringPermanentController)) => Rule.DepartureController,
            nameof(EffectDef.CreateCreatureTokens.Named) when NamesType(owner.Type, typeof(EffectDef.CreateCreatureTokens)) =>
                Rule.PrintedTokenName,
            _ => Rule.Refuse,
        };
    }

    private static bool IsCardBuilder(ExpressionSyntax expression)
    {
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member })
        {
            if (NamesType(member.Expression, typeof(CardDefinition))) return CardFactories.ContainsKey(member.Name.Identifier.ValueText);
            if (!FluentMethods.Contains(member.Name.Identifier.ValueText)) return false;
            expression = member.Expression;
        }
        return IsSymbolBuilder(expression);
    }

    // CR 702.178, 722.2: a conditional grant's lambda writes its children on a card builder.
    private static bool IsSymbolBuilder(ExpressionSyntax expression) =>
        expression is IdentifierNameSyntax identifier
        && expression.FirstAncestorOrSelf<LambdaExpressionSyntax>() is SimpleLambdaExpressionSyntax lambda
        && lambda.Parameter.Identifier.ValueText == identifier.Identifier.ValueText
        && lambda.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax
            { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax
                { Identifier.ValueText: nameof(MaxSpeedDefinitions.WithMaxSpeed) or nameof(StationSymbolDefinitions.WithStationSymbol) } } method } } }
        && IsCardBuilder(method.Expression);

    private static bool IsLambdaBuilder(ExpressionSyntax expression, Rule role)
    {
        // A fluent series of declarations returns the lambda's original builder.
        while (expression is InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } member }
               && (role == Rule.CostsLambda ? CostMethods.Contains(member.Name.Identifier.ValueText)
                   : member.Name.Identifier.ValueText == nameof(TargetListBuilder.Target)))
            expression = member.Expression;
        if (expression is not IdentifierNameSyntax identifier) return false;
        var lambda = expression.FirstAncestorOrSelf<LambdaExpressionSyntax>();
        var parameter = lambda switch
        {
            SimpleLambdaExpressionSyntax simple => simple.Parameter,
            ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [var only] } => only,
            _ => null,
        };
        if (parameter?.Identifier.ValueText != identifier.Identifier.ValueText
            || lambda!.Parent is not ArgumentSyntax { Parent: ArgumentListSyntax
                { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name: IdentifierNameSyntax } method } } list } argument
            || !IsCardBuilder(method.Expression)) return false;
        var signatures = method.Name.Identifier.ValueText switch
        {
            nameof(CardDefinitionBuilder.Activated) => role == Rule.CostsLambda ? ActivatedCosts : ActivatedTargets,
            nameof(CardDefinitionBuilder.Spell) when role == Rule.TargetsLambda => Spell,
            _ => [],
        };
        return Bind(signatures, list, argument) == role;
    }

    private static bool IsStringSequence(SimpleNameSyntax name) => name is IdentifierNameSyntax
        || name is GenericNameSyntax { TypeArgumentList.Arguments: [var element] }
        && (element is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.StringKeyword } || NamesType(element, typeof(string)));

    private bool SourceReference(SyntaxNode location, string value)
    {
        var row = CardAt(location);
        if (row is null || value == SelfReference.Mark) return false;
        if (value != _lastReference)
        {
            _lastReference = value;
            _isLastReference = SelfReference.IsWholeReference(value, row);
        }
        return _isLastReference;
    }

    internal static bool IsTokenSelfReference(CardEntity? card, string value, string? tokenName) =>
        value is "This token" or "this token" || value == tokenName && IsPrintedTokenName(card, value);

    internal static bool IsPrintedTokenName(CardEntity? card, string value)
    {
        if (card is null || !CreatureTokenEffectFamily.IsStatedName(value)) return false;
        var creation = $"{value}, a legendary ";
        var attackingName = $" named {value} that's tapped and attacking.";
        var countedName = $" creature tokens named {value}, where X is ";
        return PrintedLines.Of(card).Any(line => line.RecordText.Contains(" create " + creation, StringComparison.Ordinal)
            || line.RecordText.Contains("Create " + creation, StringComparison.Ordinal)
            || (line.RecordText.Contains("creature token", StringComparison.Ordinal)
                && line.RecordText.Contains(attackingName, StringComparison.Ordinal))
            || (line.RecordText.Contains("create X ", StringComparison.OrdinalIgnoreCase)
                && line.RecordText.Contains(countedName, StringComparison.Ordinal)));
    }

    // A named filter comes from the same reader as the definition. Only its exact printed name is data (CR 201.2, 201.5).
    internal static bool IsPrintedFilterName(CardEntity? card, string value)
    {
        if (card is null) return false;
        // Compare whole typed operands read from the card, including each alternative in a search.
        if (DefinitionGenerator.Generate(card).Card is { } readCard)
            return ContainsNamedFilter(readCard.Definition, value);
        // The source audit also sees single generated fragments on cards we cannot yet generate whole.
        // A count of the cards with one name (CR 201.2, 608.2h).
        if (PrintedLines.Of(card).Any(line => line.Text.Contains($"card named {value} in each graveyard", StringComparison.Ordinal)))
            return true;
        const string each = " for each ";
        const string number = "the number of ";
        if (PrintedLines.Of(card).Any(line => line.Text.EndsWith('.') && line.Text.Contains(" named ", StringComparison.Ordinal)
            && (NamesCountedObjects(line.Text, each, plural: false) || NamesCountedObjects(line.Text, number, plural: true))))
            return true;
        var attachment = new StaticBonusFamily();
        if (PrintedLines.Of(card).Any(line => line.Text.Contains($"Equipment named {value} is attached", StringComparison.Ordinal)
            && attachment.Read(card, line) is { } read && StaticBonusFamily.Parse(read.Parameters) is { } parts
            && !parts.AttachmentFollowing.IsDefaultOrEmpty
            && parts.AttachmentFollowing.Any(arm => arm.AttachmentFilter is { } filter && NamesOperand(filter)))) return true;
        var reader = new TriggeredLineFamily();
        return PrintedLines.Of(card).Any(line => reader.Read(card, line) is { } reading
            && (TriggeredLineFamily.Frame(reading)?.Effect switch
            {
                EffectDef.SearchForLands { Finds: var finds } => NamesOperand(finds),
                EffectDef.PutCounters { Who: Affected.Each { Filter: ZoneSelector group } } put
                    when ControlledCreatureGroupCountersRow.IsPlacement(put) => NamesOperand(group.Filter),
                _ => false,
            }));

        bool NamesOperand(ObjectFilter filter) => filter switch
        {
            ObjectFilter.HasName named => named.Name == value,
            ObjectFilter.SourceMatches(var inner) => NamesOperand(inner),
            ObjectFilter.AnyOnTheBattlefield(var noun) => NamesOperand(noun),
            ObjectFilter.And(var left, var right) => NamesOperand(left) || NamesOperand(right),
            ObjectFilter.Or(var left, var right) => NamesOperand(left) || NamesOperand(right),
            _ => false,
        };

        bool NamesCountedObjects(string sentence, string prefix, bool plural) =>
            sentence.IndexOf(prefix, StringComparison.Ordinal) is >= 0 and var start
            && CountNoun.Read(sentence[(start + prefix.Length)..^1], plural) is Quantity.CountOf
                { Selector: ZoneSelector { Filter: var filter } } && NamesOperand(filter);
    }

    private static bool ContainsNamedFilter(object? part, string name)
    {
        if (part is null) return false;
        if (part is ObjectFilter.HasName filter) return filter.Name == name;
        var type = part.GetType();
        if (DefinitionValues.IsScalar(type)) return false;
        var children = DefinitionValues.Components(type) is not null
            ? DefinitionValues.Items(type, part)
            : DefinitionSchema.Shared.Get(type).TakeApart(part);
        return children?.Any(child => ContainsNamedFilter(child, name)) == true;
    }

    internal static bool IsPrintedCountingName(CardEntity? card, string value, bool spell)
    {
        if (card is null) return false;
        var family = new CountAsNamedCardFamily();
        return PrintedLines.Of(card).Any(line => family.Read(card, line) is { } reading
            && family.Define(reading) is { Count: 1 } definitions
            && definitions[0] is CountAsNamedCardDef names
            && value == (spell ? names.Spell : names.CountedName));
    }

    /// <summary>A choice of a printed vote, as the vote reader takes it from the card.</summary>
    internal static bool IsPrintedVoteWord(CardEntity? card, string value)
    {
        if (card is null) return false;
        var reader = new VoteSpellFamily();
        return PrintedLines.Of(card).Any(line => reader.Read(card, line)?.Parameters.Split('/').Contains(value) == true);
    }

    private bool PrintedLabel(SyntaxNode location, string value) =>
        CardAt(location) is { } card && HasPrintedLabel(card, value);

    internal static bool HasPrintedLabel(CardEntity card, string value)
    {
        var prefix = value + " — ";
        return PrintedLines.Of(card).Any(line => line.RecordText.StartsWith(prefix, StringComparison.Ordinal))
            || StationSections.Of(card, out _)?.Lines.Any(line => line.Body.StartsWith(prefix, StringComparison.Ordinal)) == true;
    }

    private CardEntity? CardAt(SyntaxNode location)
    {
        if (suppliedCard is not null && expectedClass is null) return suppliedCard;
        var type = location.FirstAncestorOrSelf<TypeDeclarationSyntax>();
        if (ReferenceEquals(_cardType, type)) return _card;
        _cardType = type;
        _lastReference = null;
        _card = null;
        if (PrintedCardName(type) is not { } name) return null;
        var row = suppliedCard ?? EmbeddedCardRepository.Shared.GetByName(name);
        if (row?.Name == name && (expectedClass is null
            || type!.Identifier.ValueText == expectedClass && DefinitionGenerator.ClassName(row.Name) == expectedClass))
            _card = row;
        return _card;
    }

    private static string? PrintedCardName(TypeDeclarationSyntax? type)
    {
        if (type is null) return null;
        string? result = null;
        foreach (var member in type.Members)
        {
            if (member is not FieldDeclarationSyntax field) continue;
            foreach (var variable in field.Declaration.Variables)
            {
                if (variable.Identifier.ValueText != "CardName") continue;
                if (result is not null || !field.Modifiers.Any(SyntaxKind.ConstKeyword)
                    || field.Declaration.Type is not PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.StringKeyword }
                    || variable.Initializer?.Value is not LiteralExpressionSyntax name
                    || !name.IsKind(SyntaxKind.StringLiteralExpression) || name.ContainsDiagnostics) return null;
                result = name.Token.ValueText;
            }
        }
        return result;
    }

    internal static bool IsManaCost(string value) => value.EndsWith('}') && ManaCostFamily.IsCost(value);

    internal static bool IsPlainKeyword(string value) => Keywords.TryGetValue(value, out var printed) && value == printed;

    internal static bool IsProtection(string value) => value.StartsWith(KeywordNames.ProtectionPrefix, StringComparison.Ordinal)
        && ProtectionQuality.Parse(value) is { Count: > 0 } qualities && qualities.All(quality => quality.IsKnown);

    // A noun the cost grammar reads back into the same cost ("another creature or artifact"), never a sentence.
    internal static bool IsSacrificeNoun(string value)
    {
        var fixture = WriterTestKit.Row("Zz Fixture");
        return Grammar.Engine.Start(fixture).Read<CostDef>(NodeKind.Cost, new Phrase($"Sacrifice {value}", fixture))
            is CostDef.Sacrifice cost && cost.Noun == value
            || PrintedSacrificeCostFamily.CostOf(value) is not null
            // A flashback cost also counts what it sacrifices: "three creatures" (CR 702.34a).
            || FlashbackCostRows.Read($"Sacrifice {value}", fixture) is CostDef.Sacrifice counted && counted.Noun == value;
    }

    [GeneratedRegex(@"^(?:\{[WUBRGC]\})+\z")]
    private static partial Regex ProducedMana();

    internal static bool IsProducedMana(string value) => ProducedMana().IsMatch(value);

    private static (Type Owner, Call[] Calls) Constructor(Type owner, string parameter, Rule rule) =>
        Constructor(owner, (parameter, rule));

    private static (Type Owner, Call[] Calls) Constructor(Type owner, params (string Parameter, Rule Rule)[] rules) =>
        (owner, RulesFor(owner.GetConstructors(), rules));

    private static Call[] Methods(Type owner, string name, string parameter, Rule rule) =>
        RulesFor(owner.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.Name == name), parameter, rule);

    private static Call[] RulesFor(IEnumerable<MethodBase> declarations, string parameter, Rule rule) =>
        RulesFor(declarations, [(parameter, rule)]);

    private static Call[] RulesFor(IEnumerable<MethodBase> declarations, (string Parameter, Rule Rule)[] rules)
    {
        var signatures = declarations.Select(declaration => new Call(declaration, rules)).Where(call => call.HasRule).ToArray();
        if (signatures.Length == 0)
            throw new InvalidOperationException($"No builder signature declares {string.Join(", ", rules.Select(rule => rule.Parameter))}.");
        return signatures;
    }

    private static Rule Bind(Call[] candidates, ArgumentListSyntax list, ArgumentSyntax argument)
    {
        if (list.ContainsDiagnostics) return Rule.Refuse;
        Rule? matched = null;
        var ordinal = list.Arguments.IndexOf(argument);
        foreach (var candidate in candidates)
        {
            if (!candidate.TryBind(list.Arguments, ordinal, out var rule)) continue;
            if (matched is not null) return Rule.Refuse;
            matched = rule;
        }
        return matched ?? Rule.Refuse;
    }

    private static IEnumerable<string> Names(Type type)
    {
        yield return type.DeclaringType is { } owner ? $"{owner.Name}.{type.Name}" : type.Name;
        var full = type.FullName!.Replace('+', '.');
        yield return full;
        yield return $"global::{full}";
    }

    private static string NameOf(SyntaxNode syntax) => syntax is IdentifierNameSyntax name ? name.Identifier.ValueText : syntax.ToString();

    private static bool NamesType(SyntaxNode syntax, Type type)
    {
        if (syntax is IdentifierNameSyntax name) return type.DeclaringType is null && name.Identifier.ValueText == type.Name;
        if (syntax is not (QualifiedNameSyntax or AliasQualifiedNameSyntax or MemberAccessExpressionSyntax)) return false;
        var written = NameOf(syntax);
        foreach (var candidate in Names(type))
            if (candidate == written) return true;
        return false;
    }

    private sealed class Call
    {
        private readonly Parameter[] _parameters;

        internal Call(MethodBase declaration, string parameter, Rule rule) : this(declaration, [(parameter, rule)]) { }

        internal Call(MethodBase declaration, (string Parameter, Rule Rule)[] rules) => _parameters = declaration.GetParameters()
            .Select(input =>
            {
                var isParams = input.IsDefined(typeof(ParamArrayAttribute));
                var destination = rules.SingleOrDefault(rule => input.Name == rule.Parameter
                    && MatchesType(input.ParameterType, isParams, rule.Rule)).Rule;
                return new Parameter(input.Name!, input.IsOptional, isParams, destination);
            }).ToArray();

        internal bool HasRule => _parameters.Any(input => input.Rule != Rule.Refuse);

        private static bool MatchesType(Type type, bool isParams, Rule rule) => rule switch
        {
            Rule.KeywordSequence or Rule.KeywordFamilySequence or Rule.ManaSequence or Rule.VoteSequence => type == typeof(Seq<string>),
            Rule.SequenceItem => isParams && type.IsArray && type.GetElementType() is { IsGenericParameter: true },
            Rule.TargetsLambda => type == typeof(Action<TargetListBuilder>),
            Rule.CostsLambda => type == typeof(Action<CostListBuilder>),
            _ => type == typeof(string) || isParams && type == typeof(string[]),
        };

        internal bool TryBind(SeparatedSyntaxList<ArgumentSyntax> arguments, int literalOrdinal, out Rule rule)
        {
            rule = Rule.Refuse;
            Span<bool> occupied = stackalloc bool[_parameters.Length];
            occupied.Clear();
            var reordered = false;
            var namedParams = false;
            var last = _parameters.Length - 1;
            for (var ordinal = 0; ordinal < arguments.Count; ordinal++)
            {
                var argument = arguments[ordinal];
                if (argument.RefKindKeyword.RawKind != 0) return false;
                var parameter = ordinal;
                if (argument.NameColon is { Name.Identifier.ValueText: var named })
                {
                    parameter = FindParameter(named);
                    if (parameter < 0 || occupied[parameter]) return false;
                    reordered |= parameter != ordinal;
                    namedParams |= _parameters[parameter].Params;
                }
                else
                {
                    if (reordered || last < 0) return false;
                    if (parameter > last && _parameters[last].Params && !namedParams) parameter = last;
                    if (parameter > last || (occupied[parameter] && (!_parameters[parameter].Params || namedParams))) return false;
                }
                occupied[parameter] = true;
                if (ordinal == literalOrdinal) rule = _parameters[parameter].Rule;
            }

            for (var index = 0; index < occupied.Length; index++)
                if (!occupied[index] && !_parameters[index].Optional && !_parameters[index].Params) return false;
            return true;
        }

        private int FindParameter(string name)
        {
            for (var i = 0; i < _parameters.Length; i++)
                if (_parameters[i].Name == name) return i;
            return -1;
        }
    }

    private readonly record struct Parameter(string Name, bool Optional, bool Params, Rule Rule);
}

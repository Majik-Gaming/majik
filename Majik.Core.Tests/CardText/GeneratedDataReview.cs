using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using static Majik.Core.Tests.CardText.GeneratedBuilderLiterals;

namespace Majik.Core.Tests.CardText;

/// <summary>Checks the stored definition values after decoding, independently of the C# renderer.</summary>
internal static class GeneratedDataReview
{
    private static readonly ZoneKeywordFamily ZoneKeywords = new();

    private readonly record struct ReferenceScope(ContinuousEffectDef? Grant, bool IsBearer = false);

    internal static IReadOnlyList<string> Problems(CardEntity row, CardDefinition definition)
    {
        var problems = new List<string>();
        var station = PrintedLines.IsStation(row.OracleText);
        Visit(definition, null, "", default, token: null);
        return problems;

        void Visit(object? value, object? owner, string member, ReferenceScope scope, EffectDef.CreateCreatureTokens? token)
        {
            switch (value)
            {
                case null: return;
                case string text:
                    if (!Allows(row, owner!, member, text, scope, token))
                        problems.Add($"{owner!.GetType().Name}.{member}: unexpected literal '{text}'");
                    return;
                case CounterType counter when counter == CounterType.Charge
                    && (owner is ObjectFilter.SourceCounters || station && owner is not (EffectDef.PutCounters or EffectDef.PutCountedCounters)):
                    problems.Add($"{owner!.GetType().Name}.{member}: use StationSymbolDef for a charge threshold (CR 722.2)");
                    return;
            }

            var type = value.GetType();
            if (DefinitionValues.IsScalar(type)) return;
            if (DefinitionValues.Components(type) is not null)
            {
                foreach (var item in DefinitionValues.Items(type, value) ?? [])
                    Visit(item, owner, member, scope, token);
                return;
            }
            var shape = DefinitionSchema.Shared.Get(type);
            var parts = shape.TakeApart(value);
            for (var i = 0; i < parts.Length; i++)
            {
                var name = shape.Members[i].Name;
                var child = value switch
                {
                    ContinuousEffectDef { Affects: AttachedToSelector or ZoneSelector { Zone: ZoneType.Battlefield } } grant
                        when name == nameof(ContinuousEffectDef.Parts) => new ReferenceScope(grant),
                    AbilityChange.AddAbilities when scope.Grant is not null => scope with { IsBearer = true },
                    // CR 113.2c: the animated permanent has the quoted ability, so "this creature" is it.
                    EffectDef.AnimateSelf when name == nameof(EffectDef.AnimateSelf.Grants) => new ReferenceScope(null, true),
                    EffectDef.GrantQuotedThisTurn when name == nameof(EffectDef.GrantQuotedThisTurn.Ability) => new ReferenceScope(null, true),
                    EffectDef.BecomeForm when name == nameof(EffectDef.BecomeForm.Quoted) => new ReferenceScope(null, true),
                    _ => scope,
                };
                var childToken = value is EffectDef.CreateCreatureTokens creation
                    && name == nameof(EffectDef.CreateCreatureTokens.Abilities)
                    ? creation : token;
                Visit(parts[i], value, name, child, childToken);
            }
        }
    }

    private static readonly HashSet<string> Counters = typeof(CounterType).GetFields()
        .Where(field => field.IsStatic && field.FieldType == typeof(CounterType))
        .Select(field => ((CounterType)field.GetValue(null)!).Name).ToHashSet(StringComparer.Ordinal);

    private static bool Allows(CardEntity row, object owner, string member, string text, ReferenceScope scope, EffectDef.CreateCreatureTokens? token) => (owner, member) switch
    {
        (CardDefinition, nameof(CardDefinition.Name)) => text == row.Name,
        (ConditionDef.ChoseOtherRingBearer, nameof(ConditionDef.ChoseOtherRingBearer.Self)) =>
            SelfReference.IsWholeReference(text, row),
        (Affected.TriggeringPermanentController, nameof(Affected.TriggeringPermanentController.PrintedReference)) =>
            IsDepartureController(row, text),
        // CR 702.74a, 702.137a — the whole of a keyword price is on the card's own line; spectacle has no words of its own to compare.
        (PrintedAlternativeCostSpec { Keyword: not null } price, "Words") =>
            PrintedLines.Of(row).Any(line => AlternativeCastPriceFamily.ReadPrice(line.Text) is { } printed && printed.Equals(price)),
        (AlternativeCostPart part, "Words") when PrintedLines.Of(row).Any(line =>
            AlternativeCastPriceFamily.ReadPrice(LineText.Bare(line.Text)) is { Keyword: not null } price
            && price.Parts.Contains(part)) => true,
        // CR 118.9 — a printed alternative price and its parts keep the words the offer shows.
        // A part after "and" shares its verb ("discard an Island card and another card").
        (PrintedAlternativeCostSpec or AlternativeCostPart, "Words") =>
            row.OracleText?.Contains(owner is AlternativeCostPart ? text[(text.IndexOf(' ') + 1)..] : text,
                StringComparison.OrdinalIgnoreCase) == true,
        (ManaCost, "BraceText") => IsManaCost(text),
        (CardDefinition, nameof(CardDefinition.DefinitionKey)) => text == "definition:" + row.Name,
        (PrintedFace, nameof(PrintedFace.Name)) => text == row.Name || row.Faces.Any(face => face.Name == text),
        (PrintedFace, nameof(PrintedFace.ManaCost)) => text.Length == 0 || IsManaCost(text),
        (PrintedFace, nameof(PrintedFace.PrintedPower)) => row.Power == text || row.Faces.Any(face => face.Power == text),
        (PrintedFace, nameof(PrintedFace.PrintedToughness)) => row.Toughness == text || row.Faces.Any(face => face.Toughness == text),
        (FaceParagraph paragraph, nameof(FaceParagraph.Text)) =>
            text.StartsWith(SpeedRules.MaxSpeedPrefix, StringComparison.Ordinal)
            && PrintedLines.Of(row).Any(line => line.Number == paragraph.Number && line.Text == text),
        (CastWayDef { From: ZoneType.Graveyard }, nameof(CastWayDef.CastKeyword)) =>
            text is "Retrace" or "Jump-start" && PrintedLines.Of(row).Any(line => line.Text == text),
        (CostDef.Mana or EquipDef or HarmonizeDef or EscapeDef, "Cost") => IsManaCost(text),
        (KickerDef price, nameof(KickerDef.ManaText)) => PrintedCastCosts.OracleKickers(row).Contains(price),
        (ConditionDef.SourceWasKicked { KickerIndex: { } index }, nameof(ConditionDef.SourceWasKicked.KickerPrice)) =>
            PrintedCastCosts.OracleKickers(row).ElementAtOrDefault(index)?.ManaText == text,
        (ConditionDef.SourceWasKicked, nameof(ConditionDef.SourceWasKicked.Pronoun)) =>
            row.OracleText?.Contains($", if {text.ToLowerInvariant()} was kicked,", StringComparison.Ordinal) == true,
        (ConditionDef.DamageToDepartingPermanent, nameof(ConditionDef.DamageToDepartingPermanent.Dealer)) =>
            SelfReference.IsWholeReference(text, row)
            && row.OracleText?.Contains($", if {text} dealt damage to it this turn,", StringComparison.Ordinal) == true,
        (ConditionDef.DepartingPermanent { Test: ObjectFilter.PowerCompared }, nameof(ConditionDef.DepartingPermanent.Pronoun)) =>
            text is "Its" or "Her" or "His"
            && row.OracleText?.Contains($", if {text.ToLowerInvariant()} power was ", StringComparison.Ordinal) == true,
        (ConditionDef.DepartingPermanent { Test: ObjectFilter.Not { A: ObjectFilter.IsAToken } } departure,
            nameof(ConditionDef.DepartingPermanent.Pronoun)) => text == "It" && row.OracleText?.Contains(
                departure.ContractedSubject ? ", if it's not a token," : ", if it isn't a token,", StringComparison.Ordinal) == true,
        (ConditionDef.DepartingPermanent, nameof(ConditionDef.DepartingPermanent.Pronoun)) =>
            text == "It" && row.OracleText?.Contains(", if it had ", StringComparison.Ordinal) == true,
        (SuspendDef, nameof(SuspendDef.Mana)) => IsManaCost(text) && ManaCostFamily.IsFixedCost(text),
        (TapManaDef, nameof(TapManaDef.Outputs)) or (EffectDef.AddFixedMana, nameof(EffectDef.AddFixedMana.Mana))
            or (TappedForManaDef, nameof(TappedForManaDef.Adds)) or (AlternateTapManaDef, nameof(AlternateTapManaDef.Output))
            => IsProducedMana(text),
        (AbilityDef.Keyword, nameof(AbilityDef.Keyword.Name)) =>
            IsPlainKeyword(text) || IsProtection(text) || KeywordMarkers.IsIntrinsicCombatMarker(text)
            || text is KeywordMarkers.Uncounterable or KeywordMarkers.Uncopiable,
        (ZoneKeywordDef zone, nameof(ZoneKeywordDef.Parameter)) =>
            PrintedLines.Of(row).Any(line => ZoneKeywords.ReadKeywords(row, line.Text)?.Contains(zone.AsPrinted()) == true),
        (GraveyardCreatureKeywordGrantDef, nameof(GraveyardCreatureKeywordGrantDef.KeywordName))
            or (KickedEntryCountersDef, nameof(KickedEntryCountersDef.GrantedKeyword))
            or (AbilityChange.RemoveKeywordAbility, nameof(AbilityChange.RemoveKeywordAbility.Keyword))
            or (EffectDef.CreateCreatureTokens or EffectDef.AnimateSelf or EffectDef.AnimatePermanent, "Keywords")
            or (CopyExceptionsDef, nameof(CopyExceptionsDef.AddKeywords))
            or (RuleEffects.StaticAttackRule, nameof(RuleEffects.StaticAttackRule.GrantedKeywordName))
            or (EffectDef.BecomeForm, nameof(EffectDef.BecomeForm.Keywords))
            or (EffectDef.LoseKeyword, nameof(EffectDef.LoseKeyword.Keyword))
            or (RuleEffects.AttachmentBonus, nameof(RuleEffects.AttachmentBonus.Keyword)) => IsPlainKeyword(text),
        (EffectDef.ShareKeywords, nameof(EffectDef.ShareKeywords.Families)) => EffectDef.ShareKeywords.SupportedFamily(text),
        (ObjectFilter.WithKeyword, "Keyword") => KeywordNames.All.Contains(text, StringComparer.OrdinalIgnoreCase),
        (ProtectionGrantDef or ProtectionDef, "Text") => ProtectionGrantDef.Read(text) is not null,
        (CostDef.Sacrifice, "Noun") => IsSacrificeNoun(text),
        (CostDef.ExileSelf { FromYourGraveyard: true } exile, nameof(CostDef.ExileSelf.PrintedReference)) =>
            exile == CostDef.ExileSelf.FromGraveyard,
        (CostDef.TapPermanents, "Noun") => PermanentNoun.Parse(text) is not null,
        (CostDef.ReturnPermanents, "Noun") => new[] { "its", "their" }.Any(whose => Grammar.Engine.Start()
            .Read<CostDef>(NodeKind.Cost, new Phrase($"Return {text} you control to {whose} owner's hand")) is CostDef.ReturnPermanents),
        (CounterType, nameof(CounterType.Name)) => Counters.Contains(text),
        (PredefinedToken, "Name") => owner.Equals(PredefinedToken.Named(text)),
        (PlayerRef, "Symbol") => text == "DefendingPlayer",
        (TemporaryCreatureEntryCopyDef or QualifiedCreatureEntryCopyDef or EntersAsCopyDef, "Origin")
            or (KickedEntryCountersDef or ConditionDef.SourceWasKicked or QuantityDef.CastCount, "LinkedCardName")
            or (CopyExceptionsDef, nameof(CopyExceptionsDef.Name)) => text == row.Name,
        (EffectDef.RedirectDamage, nameof(EffectDef.RedirectDamage.PrintedSelf)) => SelfReference.IsWholeReference(text, row),
        (TargetSpec target, nameof(TargetSpec.Description)) => IsTargetLabel(target, text),
        (ModeDef mode, nameof(ModeDef.Text)) => IsModeLabel(row, mode, text),
        (DrawReplacementDef, nameof(DrawReplacementDef.May)) => text == DrawReplacementDef.RevealOrDrawQuestion,
        (LifeGainReplacementDef, nameof(LifeGainReplacementDef.AbilityWord)) =>
            PrintedLines.Of(row).Any(line => line.RecordText.StartsWith(text + " — ", StringComparison.Ordinal)),
        // A creature or a card type is asked for in the line's own words (CR 614.12).
        (AsEntersChoiceDef choice, nameof(AsEntersChoiceDef.Prompt)) => text == new AsEntersChoiceDef().Prompt
            || text == AsEntersChoiceDef.OfColor().Prompt
            || choice.Slot == ChoiceSlot.CardName && text == AsEntersChoiceDef.OfCardName().Prompt
            || choice.Slot is ChoiceSlot.Creature or ChoiceSlot.CardType && text.Length > 1
                && row.OracleText?.Contains(", " + char.ToLowerInvariant(text[0]) + text[1..], StringComparison.Ordinal) == true,
        (ActivatedAbilityDef, nameof(ActivatedAbilityDef.FlavorWord)) or (TriggeredAbilityDef, nameof(TriggeredAbilityDef.Word)) =>
            ActivatedFrameFamily.IsAbilityWord(text) || HasPrintedLabel(row, text),
        (EffectDef.Exile, nameof(EffectDef.Exile.UntilSourceLeaves)) =>
            text is SelfReference.Mark or "it" || NamedSource(row, text, scope, token),
        (ObjectFilter.HasName, "Name") => IsPrintedFilterName(row, text),
        (CountAsNamedCardDef, nameof(CountAsNamedCardDef.Spell)) => IsPrintedCountingName(row, text, spell: true),
        (CountAsNamedCardDef, nameof(CountAsNamedCardDef.CountedName)) => IsPrintedCountingName(row, text, spell: false),
        (EffectDef.CreateCreatureTokens, nameof(EffectDef.CreateCreatureTokens.Named)) => IsPrintedTokenName(row, text),
        (EffectDef.Vote, nameof(EffectDef.Vote.Options)) or (QuantityDef.VotesFor, nameof(QuantityDef.VotesFor.Option)) =>
            IsPrintedVoteWord(row, text),
        (SpendOnlyDef, nameof(SpendOnlyDef.Words)) => PrintedLines.Of(row).Any(line =>
            SpendLimitPhrase.Split(line.Text, out _, out var words) && SpendLimitPhrase.Read(words)?.Only.Words == text),
        (Affected.TriggeringPermanent, "PrintedReference") => EventNoun(text, "that ")
            || text == "the other creature" && PrintedLines.Of(row).Any(line =>
                line.Text.Contains("destroy the other creature at end of combat", StringComparison.Ordinal)),
        (CopiedObject.TriggeringPermanent, "Words") => EventNoun(text, "that "),
        (EffectDef.DoesNotUntapNextStep, nameof(EffectDef.DoesNotUntapNextStep.Subject)) =>
            text is "it" or "they" || EventNoun(text, "that ") || EventNoun(text, "those ") || Source(row, text, scope, token),
        (EffectDef.DealDamage, nameof(EffectDef.DealDamage.PrintedSource))
            or (EffectDef.AttachSource, nameof(EffectDef.AttachSource.PrintedSource)) =>
            text == SelfReference.Mark || Source(row, text, scope, token),
        (ConditionDef.SourceEnteredThisTurn, nameof(ConditionDef.SourceEnteredThisTurn.Subject)) => Source(row, text, scope, token),
        // A linked "when you do" prints the instruction the card itself prints.
        (TriggerDef.Reflexive, nameof(TriggerDef.Reflexive.Instruction)) =>
            PrintedLines.Of(row).Any(line => line.Text.Contains(text, StringComparison.Ordinal)),
        (TriggerDef.BecomesTapped, nameof(TriggerDef.BecomesTapped.Attached)) => IsHostReference(text),
        (DamageSubject { Kind: DamageSubjectKind.Self }, nameof(DamageSubject.Self)) => Source(row, text, scope, token),
        (CostDef.PutCounters { Recipient: CounterRecipient.ControlledCreature } put, "PrintedReference") =>
            AdditionalCostSentence.Find(row.OracleText) is { } clause && CastCostRows.ReadRequired(clause)
                .SelectMany(cost => cost is CostDef.CastChoice choice ? choice.Options : Seq.Of(cost)).Contains(put)
            || put.Blights && put.RequiredCastWords() is { } price && PrintedLines.Of(row).Any(line =>
                line.Text.Contains(price + ".", StringComparison.OrdinalIgnoreCase)
                || line.Text.IndexOf(':') is var colon && colon >= 0
                    && line.Text[..colon].Split(',').Any(cost => cost.Trim().Equals(price, StringComparison.OrdinalIgnoreCase))),
        (TriggerDef or Affected.ThisObject or CopiedObject.ThisObject or ConditionDef.SelfHasFewerCounters
            or QuantityDef.SourcePower or QuantityDef.SourceToughness or QuantityDef.SourceCounters
            or ChapterDef or CostDef.PutCounters or CostDef.RemoveCounters
            or CombatDamagedPlayerSelector or CostDef.SacrificeSelf or CostDef.ExileSelf or EffectDef.ReturnSelfToOwnersHand or EffectDef.BecomeCopy
            or EffectDef.BecomeCopyOfTriggeringPermanent or EffectDef.BecomeForm or EffectDef.ExileThisSpell
            or TriggerDef.SpellCast.ManaValueTest.EqualsCounters, "PrintedReference")
            or (DurationDef.Conditional, "SourceWords") or (Affected.Each, nameof(Affected.Each.SourceReference)) => Source(row, text, scope, token),
        _ => false,
    };

    private static bool Source(CardEntity row, string text, ReferenceScope scope, EffectDef.CreateCreatureTokens? token) =>
        text.ToLowerInvariant() is "it" or "its" or "they" or "their" or "he" or "she" or "her"
        || NamedSource(row, text, scope, token);

    private static bool NamedSource(CardEntity row, string text, ReferenceScope scope, EffectDef.CreateCreatureTokens? token) =>
        token is not null && IsTokenSelfReference(row, text, token.Named)
        || (scope.IsBearer && IsGrantedBearerReference(text)
            ? scope.Grant is not { Affects: ZoneSelector group } grant || text.Equals("this permanent", StringComparison.OrdinalIgnoreCase)
                || RequiresBearerType(group.Filter, text["this ".Length..])
                || grant.Parts.OfType<LayerPart.Type>().Any(part => part.Change is TypeChange.AddTypes add
                    && add.Types.Any(type => text.Equals($"this {type}", StringComparison.OrdinalIgnoreCase)))
            : text != SelfReference.Mark && (SelfReference.IsWholeReference(text, row)
                || row.Faces.Any(face => SelfReference.IsWholeReference(text, LineText.IndividualFace(face)))));

    private static bool RequiresBearerType(ObjectFilter filter, string type) => filter switch
    {
        ObjectFilter.HasCardType card => type.Equals(card.Type.ToString(), StringComparison.OrdinalIgnoreCase),
        ObjectFilter.And(var left, var right) => RequiresBearerType(left, type) || RequiresBearerType(right, type),
        ObjectFilter.Or(var left, var right) => RequiresBearerType(left, type) && RequiresBearerType(right, type),
        _ => false,
    };

    private static bool EventNoun(string text, string prefix) =>
        text == "it" || text.StartsWith(prefix, StringComparison.Ordinal) && PermanentNoun.Parse(text[prefix.Length..]) is not null;

    private static readonly HashSet<TargetSpec> CountIndependentTargets =
    [
        TargetSpec.AnyTarget(), TargetSpec.Creature(), TargetSpec.CreaturePermanent, TargetSpec.Permanent(), TargetSpec.NonlandPermanent(),
        TargetSpec.Player(), TargetSpec.Opponent(), TargetSpec.PlayerOrPlaneswalker(), TargetSpec.OpponentOrPlaneswalker(),
    ];

    private static readonly HashSet<TargetSpec> FixedTargets =
    [
        TargetSpec.CreatureThatPlayerControls, TargetSpec.CreatureDefendingPlayerControls,
        TargetSpec.UpToOneCreatureDefendingPlayerControls, TargetSpec.ArtifactThatOpponentControls,
        TargetSpec.OpposingNonlandPermanentWithinCastManaValue, TargetSpec.PlaneswalkerThatPlayerControls,
        TargetSpec.ArtifactThatPlayerControls, TargetSpec.EquipmentThatPlayerControls,
        TargetSpec.CreaturePermanentYouDontControl,
        TargetSpec.CreatureOrPlaneswalkerYouDontControl, TargetSpec.AnyNumberOfCreaturesOrPlaneswalkersOpponentsControl,
        GraveyardTargetPhrase.AnyGraveyardCard, GraveyardTargetPhrase.UpToOnePermanent,
    ];

    private static bool IsTargetLabel(TargetSpec target, string text)
    {
        // Some fixed prompt labels also carry independent count and division restrictions.
        if (text.Length == 0 || CountIndependentTargets.Contains(target with { Min = 1, Max = 1 }) || FixedTargets.Contains(target))
            return true;
        if (GraveyardTargetPhrase.Print(target) == text || GraveyardTargetPhrase.PrintForLibrary(target) == text || GraveyardTargetPhrase.PrintForExile(target) == text
            || target.Filter is DamageTargetExceptSelector damage && damage.Description == text
            || StackTargetPhrase.Print(target) == text
            || SpellOrPermanentTargetPhrase.Print(target) == text) return true;
        try { return TargetPhraseFamily.Print(target) == text; }
        catch (InvalidOperationException) { return false; }
    }

    private static bool IsModeLabel(CardEntity row, ModeDef mode, string text) =>
        // CR 700.2a: a mode may carry the card's own bullet.
        row.OracleText?.Split('\n').Contains("• " + text) == true
        || text == EffectDef.Modal.CreateMode(mode.Targets, mode.Effect, row.Name).Text
        || text == EffectDef.Modal.CreateMode(mode.Targets, mode.Effect).Text;
}

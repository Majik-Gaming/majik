using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// The C# of the terms of a definition record (#6076), for one card's generated file. Each record spells itself
/// (<c>SourceIn</c>), as each does its own behaviour; this holds what they share: the card's name, the namespaces the
/// calls need and the filters. A term with no spelling answers null, and then nothing is written for the whole record.
/// </summary>
internal sealed class DefinitionSourceWriter(string cardName, bool turnChangeFilters = false)
{
    public SortedSet<string> Namespaces { get; } = new(StringComparer.Ordinal);

    /// <summary>The name of the card the file is for.</summary>
    public string CardName => cardName;

    /// <summary>The argument that names the words a printed line uses for the card (CR 201.5).</summary>
    public string Self(string? reference) => DefinitionLiterals.SelfReference(reference, cardName);

    public string Using(string name, string source)
    {
        Namespaces.Add(name);
        return source;
    }

    public string? Duration(DurationDef duration)
    {
        if (duration == DurationDef.Indefinite) return Using("Majik.Core.Layers", "DurationDef.Indefinite");
        if (duration == DurationDef.UntilEndOfTurn) return Using("Majik.Core.Layers", "DurationDef.UntilEndOfTurn");
        if (duration == DurationDef.UntilEndOfCombat) return Using("Majik.Core.Layers", "DurationDef.UntilEndOfCombat");
        if (duration is not DurationDef.Conditional c) return null;
        var conditions = string.Join(", ", c.Conditions.Select(t =>
            $"new DurationCondition(DurationObject.{t.Object}, DurationState.{t.State})"
            + (t.Counter is { } counter
                ? Using("Majik.Core.Counters", $" {{ Counter = new CounterType({DefinitionLiterals.Literal(counter.Name)}) }}")
                : "")));
        var words = c.SourceWords is null ? "" : $", {Self(c.SourceWords)}";
        return Using("Majik.Core.Layers", $"new DurationDef.Conditional(Seq.Of({conditions}){words})");
    }

    public string? Filter(ObjectFilter filter)
    {
        Namespaces.UnionWith(["Majik.Core.Targeting", "Majik.Core.Cards.Types"]);
        return filter switch
        {
            _ when filter == ObjectFilter.PermanentCard => "ObjectFilter.PermanentCard",
            ObjectFilter.AnyObject => "ObjectFilter.Any",
            ObjectFilter.HasName n => $"ObjectFilter.Named({Self(n.Name)})",
            ObjectFilter.AttachedToMatching item when Filter(item.Host) is { } host => $"new ObjectFilter.AttachedToMatching({host})",
            ObjectFilter.WithAttached w when Filter(w.Attachment) is { } worn =>
                w is { AtLeast: 1, AtMost: null } ? $"ObjectFilter.HasAttached({worn})"
                    : $"ObjectFilter.HasAttached({worn}, {DefinitionLiterals.Number(w.AtLeast)}"
                        + (w.AtMost is { } upper ? $", {DefinitionLiterals.Number(upper)})" : ")"),
            ObjectFilter.And(var left, var right) => Join(left, "&", right),
            ObjectFilter.Or(var left, var right) => Join(left, "|", right),
            ObjectFilter.Not(var inner) => Filter(inner) is { } negated ? $"!{negated}" : null,
            ObjectFilter.HasCardType t => $"ObjectFilter.Is(CardType.{t.Type})",
            ObjectFilter.HasCardSubtype t => $"ObjectFilter.Is(CardSubtype.{t.Subtype})",
            ObjectFilter.IsHistoricObject => "ObjectFilter.Historic",
            ObjectFilter.HasChosenCreatureType => "ObjectFilter.OfChosenCreatureType",
            ObjectFilter.HasChosenColor => "ObjectFilter.OfChosenColor",
            ObjectFilter.HasCardSupertype t => $"ObjectFilter.Is(CardSupertype.{t.Supertype})",
            ObjectFilter.GraveyardArrival g => Using("Majik.Core.Zones", $"new ObjectFilter.GraveyardArrival(ZoneType.{g.Origin})"),
            ObjectFilter.SpellManaValue { Value: { } atMost, AtLeast: false } =>
                $"ObjectFilter.SpellManaValueAtMost({DefinitionLiterals.Number(atMost)})",
            ObjectFilter.CardManaValue m => $"ObjectFilter.CardManaValueAtMost({DefinitionLiterals.Number(m.AtMost)})",
            ObjectFilter.HasColor c => Using("Majik.Core.ValueObjects", $"ObjectFilter.Is(ManaColor.{c.Color})"),
            ObjectFilter.ControlledByYou => "ObjectFilter.YouControl",
            ObjectFilter.ControlledByAnOpponent => "ObjectFilter.AnOpponentControls",
            ObjectFilter.OwnedByTheController => "ObjectFilter.OwnedByYou",
            ObjectFilter.IsAttachedToTheSource => "ObjectFilter.AttachedToSource",
            ObjectFilter.IsTheAttachedHost => "ObjectFilter.AttachedHost",
            ObjectFilter.SharesTypeWithHost => "ObjectFilter.SharesCreatureTypeWithAttachedHost",
            ObjectFilter.ControllerDealtCombatDamage => "ObjectFilter.ControllerDealtCombatDamageBySource",
            ObjectFilter.InYourTurn => "ObjectFilter.DuringYourTurn",
            ObjectFilter.InAnotherTurn => "new ObjectFilter.InAnotherTurn()",
            ObjectFilter.PlayerCount count when Condition(count.Condition) is { } condition =>
                $"new ObjectFilter.PlayerCount({condition})",
            ObjectFilter.TurnCountAtLeast turn when turn.CanProject && turn.Count.SourceIn(this) is { } count =>
                Using("Majik.Core.Definitions", $"new ObjectFilter.TurnCountAtLeast({count}, {DefinitionLiterals.Number(turn.Minimum)})"),
            ObjectFilter.YouHoldTheCrown => "ObjectFilter.YouAreTheMonarch",
            ObjectFilter.YouHoldTheBlessing => "ObjectFilter.YouHaveTheCitysBlessing",
            ObjectFilter.YouCompletedDungeon => "ObjectFilter.YouHaveCompletedDungeon",
            ObjectFilter.YouHoldInitiative => "ObjectFilter.YouHaveTheInitiative",
            ObjectFilter.PermanentManaValue m => $"ObjectFilter.PermanentManaValue{(m.AtLeast switch { true => "AtLeast", false => "AtMost", null => "Exactly" })}"
                + $"({DefinitionLiterals.Number(m.Value)})",
            ObjectFilter.ColorsCounted n => n.Several ? "ObjectFilter.Multicolored" : "ObjectFilter.Monocolored",
            ObjectFilter.NotTheSource => "ObjectFilter.Other",
            ObjectFilter.IsAttackingNow => "ObjectFilter.Attacking",
            ObjectFilter.IsAttackingAlone when turnChangeFilters => "new ObjectFilter.IsAttackingAlone()",
            ObjectFilter.EnteredThisTurn entry => $"new ObjectFilter.EnteredThisTurn({(entry.SpellsOutBattlefield ? "true" : "false")})",
            ObjectFilter.YouControlOne one when Filter(one.Matching) is { } matching => $"ObjectFilter.YouControlA({matching})",
            ObjectFilter.YouControlSeveral many when Filter(many.Matching) is { } matching =>
                $"ObjectFilter.YouControlAtLeast({DefinitionLiterals.Number(many.Count)}, {matching})",
            ObjectFilter.AnyOnTheBattlefield any when Filter(any.Matching) is { } matching => $"ObjectFilter.OnTheBattlefield({matching})",
            ObjectFilter.DeclarationBattlefieldCount count when Filter(count.Matching) is { } matching =>
                $"new ObjectFilter.DeclarationBattlefieldCount({matching}, {DefinitionLiterals.Number(count.Minimum)})",
            ObjectFilter.ControlsMoreThanCombatOpponent count => $"new ObjectFilter.ControlsMoreThanCombatOpponent(CardType.{count.Type})",
            ObjectFilter.ControlsMostPermanents count => $"new ObjectFilter.ControlsMostPermanents(CardType.{count.Type})",
            ObjectFilter.ControlsCreaturesOfOneType count => $"new ObjectFilter.ControlsCreaturesOfOneType({DefinitionLiterals.Number(count.Minimum)})",
            ObjectFilter.ReadAs { Who: var player } read when player == Players.PlayerRef.DefendingPlayer
                && Filter(read.Condition) is { } condition =>
                Using("Majik.Core.Players", $"ObjectFilter.For(PlayerRef.DefendingPlayer, {condition})"),
            ObjectFilter.GraveyardQuantity count when Condition(count.Condition) is { } condition =>
                $"new ObjectFilter.GraveyardQuantity({condition})",
            ObjectFilter.ReadAsController other when Filter(other.Condition) is { } condition =>
                $"new ObjectFilter.ReadAsController({condition})",
            ObjectFilter.SourceMatches source when Filter(source.Condition) is { } condition => $"new ObjectFilter.SourceMatches({condition})",
            ObjectFilter.IsTappedNow => "ObjectFilter.Tapped",
            ObjectFilter.IsTransformed or ObjectFilter.IsModified or ObjectFilter.IsSuspected => TargetSpecSource.WriteFilter(filter),
            ObjectFilter.IsAToken => "ObjectFilter.Token",
            ObjectFilter.IsCommander => "new ObjectFilter.IsCommander()",
            ObjectFilter.Blocking => "new ObjectFilter.Blocking()",
            ObjectFilter.BlocksSource when turnChangeFilters => "new ObjectFilter.BlocksSource()",
            ObjectFilter.IsBlockedNow => "ObjectFilter.Blocked",
            ObjectFilter.IsUnblockedNow => "ObjectFilter.Unblocked",
            ObjectFilter.ExactPt pt when turnChangeFilters =>
                $"new ObjectFilter.ExactPt({DefinitionLiterals.Number(pt.Power)}, {DefinitionLiterals.Number(pt.Toughness)})",
            ObjectFilter.WithKeyword k => $"ObjectFilter.HasKeyword({DefinitionLiterals.Literal(k.Keyword)})",
            ObjectFilter.WithCounters { Kind: null } => "ObjectFilter.HasCounters()",
            ObjectFilter.WithCounters { Kind: { } kind, AtLeast: var atLeast } => Using("Majik.Core.Counters",
                $"ObjectFilter.HasCounters({Families.PutCountersEffectFamily.SourceOf(kind)}"
                + (atLeast == 1 ? ")" : $", {DefinitionLiterals.Number(atLeast)})")),
            ObjectFilter.LowerPowerThanSource => "ObjectFilter.PowerLessThanSource",
            ObjectFilter.HigherPowerThanSource => "ObjectFilter.PowerGreaterThanSource",
            ObjectFilter.PowerCompared p =>
                $"ObjectFilter.PowerAt{(p.AtLeast ? "Least" : "Most")}({DefinitionLiterals.Number(p.Value)})",
            ObjectFilter.PowerEqualsToughness => "new ObjectFilter.PowerEqualsToughness()",
            ObjectFilter.BaseSize b => $"new ObjectFilter.BaseSize({DefinitionLiterals.Number(b.Power)}, {DefinitionLiterals.Number(b.Toughness)})",
            ObjectFilter.ToughnessCompared t =>
                $"ObjectFilter.ToughnessAt{(t.AtLeast ? "Least" : "Most")}({DefinitionLiterals.Number(t.Value)})",
            _ => null,
        };
    }

    /// <summary>The condition a frame holds (CR 603.4, 602.5b), spelled as the record that makes it; null when a term has no
    /// spelling. One spelling for every slot that holds a <see cref="ConditionDef"/>.</summary>
    public string? Condition(ConditionDef condition)
    {
        Namespaces.Add("Majik.Core.Definitions");
        return condition switch
        {
            ConditionDef.MaxSpeed => "new ConditionDef.MaxSpeed()",
            ConditionDef.TreasureManaSpentOnTriggeringSpell => "new ConditionDef.TreasureManaSpentOnTriggeringSpell()",
            ConditionDef.TriggeringSpellWasKicked => "new ConditionDef.TriggeringSpellWasKicked()",
            ConditionDef.NoManaSpentOnTriggeringSpell noMana =>
                $"new ConditionDef.NoManaSpentOnTriggeringSpell({(noMana.NamesThatSpell ? "true" : "false")})",
            ConditionDef.TargetIs target when Filter(target.What) is { } what =>
                $"new ConditionDef.TargetIs({DefinitionLiterals.Number(target.Slot)}, {what})",
            ConditionDef.YouControlYourCommander => "new ConditionDef.YouControlYourCommander()",
            ConditionDef.LandEnteredUnderYourControl => "new ConditionDef.LandEnteredUnderYourControl()",
            ConditionDef.AnOpponentControlsMoreLands => "new ConditionDef.AnOpponentControlsMoreLands()",
            ConditionDef.YouControlDifferentPowers => "new ConditionDef.YouControlDifferentPowers()",
            ConditionDef.NonlandPermanentsEnteredUnderYourControl c =>
                $"new ConditionDef.NonlandPermanentsEnteredUnderYourControl({DefinitionLiterals.Number(c.AtLeast)})",
            ConditionDef.YouArePoisoned => "new ConditionDef.YouArePoisoned()",
            ConditionDef.YouAreTheMonarch => "new ConditionDef.YouAreTheMonarch()",
            ConditionDef.CitysBlessing => "new ConditionDef.CitysBlessing()",
            ConditionDef.NoRingBearer => "new ConditionDef.NoRingBearer()",
            ConditionDef.ChoseOtherRingBearer choice =>
                $"new ConditionDef.ChoseOtherRingBearer({Self(choice.Self)})",
            ConditionDef.CompletedDungeon => "new ConditionDef.CompletedDungeon()",
            ConditionDef.HasInitiative => "new ConditionDef.HasInitiative()",
            ConditionDef.GraveyardCount count => count.SourceIn(this),
            ConditionDef.SourceInZone inZone => Using("Majik.Core.Zones", $"new ConditionDef.SourceInZone(ZoneType.{inZone.Zone})"),
            ConditionDef.Joined joined when Condition(joined.Left) is { } left && Condition(joined.Right) is { } right =>
                $"new ConditionDef.Joined({left}, {right}, Either: {(joined.Either ? "true" : "false")}"
                + (joined.SharedPredicate ? ", SharedPredicate: true)" : ")"),
            ConditionDef.YourTurn => "new ConditionDef.YourTurn()",
            ConditionDef.CountAtLeast bound when bound.Count.SourceIn(this) is { } quantity =>
                $"new ConditionDef.CountAtLeast({quantity}, {DefinitionLiterals.Number(bound.Minimum)})"
                + (bound.Negated ? " { Negated = true }" : "")
                + (bound.OtherWording ? " { OtherWording = true }" : ""),
            ConditionDef.PlayerCount count =>
                $"new ConditionDef.PlayerCount(ConditionDef.CountSubject.{count.Who}, ConditionDef.CountMeasure.{count.Measure}, "
                + $"ConditionDef.CountComparison.{count.Comparison}, {DefinitionLiterals.Number(count.Count)}"
                + (count.InYourHand ? ", InYourHand: true)" : ")"),
            ConditionDef.YouControlGreatest c => Using("Majik.Core.Cards.Types",
                $"new ConditionDef.YouControlGreatest(CardType.{c.Of}, GreatestMeasure.{c.By})"),
            ConditionDef.AttackingAlone => "new ConditionDef.AttackingAlone()",
            ConditionDef.EchoAcquisition => "new ConditionDef.EchoAcquisition()",
            ConditionDef.AttackedWithTotalPower c => $"new ConditionDef.AttackedWithTotalPower({DefinitionLiterals.Number(c.Minimum)})",
            ConditionDef.HasLinkedExiledCards => "new ConditionDef.HasLinkedExiledCards()",
            ConditionDef.SourceWasCastByYou => "new ConditionDef.SourceWasCastByYou()",
            ConditionDef.CountersPutThisWay counters => Using("Majik.Core.Counters", $"new ConditionDef.CountersPutThisWay("
                + $"{Families.PutCountersEffectFamily.SourceOf(counters.Kind)}, {DefinitionLiterals.Number(counters.Minimum)})"),
            ConditionDef.SourceEnteredThisTurn entry => $"new ConditionDef.SourceEnteredThisTurn({Self(entry.Subject)}, "
                + $"{(entry.SpellsOutBattlefield ? "true" : "false")})"
                + (entry.Negated ? " { Negated = true }" : ""),
            ConditionDef.EntryOrControl either when Condition(either.Entry) is { } entry && Condition(either.Control) is { } control =>
                $"new ConditionDef.EntryOrControl({entry}, {control})",
            ConditionDef.SourceWasKicked kicked => $"new ConditionDef.SourceWasKicked({Self(kicked.LinkedCardName)})"
                + (kicked.LinkedPrice is { } kind ? $" {{ LinkedPrice = OptionalPriceKind.{kind} }}"
                    : kicked.KickerIndex is { } index
                    ? $" {{ KickerIndex = {index}, KickerPrice = {DefinitionLiterals.Literal(kicked.KickerPrice!)} }}"
                    : kicked.ExactCount is { } count ? $" {{ ExactCount = {count} }}"
                    : kicked.Pronoun is { } pronoun ? $" {{ Pronoun = {DefinitionLiterals.Literal(pronoun)} }}" : ""),
            ConditionDef.SourceSuspected status when status.Source.SourceIn(this) is { } source =>
                $"new ConditionDef.SourceSuspected({source}, {(status.Suspected ? "true" : "false")})",
            ConditionDef.SourceCardType type when type.Source.SourceIn(this) is { } source =>
                Using("Majik.Core.Cards.Types", $"new ConditionDef.SourceCardType({source}, CardType.{type.Type})"),
            ConditionDef.SourceTapState status when status.Source.SourceIn(this) is { } source =>
                $"new ConditionDef.SourceTapState({source}, {(status.Tapped ? "true" : "false")})"
                    + (status.ChecksEnchantedCreature ? " { ChecksEnchantedCreature = true }" : ""),
            ConditionDef.EntrantHasNoNamesake => "new ConditionDef.EntrantHasNoNamesake()",
            ConditionDef.EntrantComparedWithSource comparison when comparison.Source.SourceIn(this) is { } source =>
                $"new ConditionDef.EntrantComparedWithSource(EntrantMeasure.{comparison.Measure}, "
                + $"{(comparison.Greater ? "true" : "false")}, {source}, EntrantComparisonWords.{comparison.Words})",
            ConditionDef.DeclaredAttackersAgainstYou c => $"new ConditionDef.DeclaredAttackersAgainstYou({DefinitionLiterals.Number(c.Minimum)})",
            ConditionDef.CreaturesYouControlTotalPower c => $"new ConditionDef.CreaturesYouControlTotalPower({DefinitionLiterals.Number(c.AtLeast)})",
            ConditionDef.YouControlAtLeast c => Filter(c.Filter) is { } filter
                ? $"new ConditionDef.YouControlAtLeast({DefinitionLiterals.Number(c.Count)}, {filter})" : null,
            ConditionDef.YouControl c => Filter(c.Filter) is { } filter
                ? $"new ConditionDef.YouControl({filter}{(c.ArticleEach ? ", ArticleEach: true" : "")})" : null,
            ConditionDef.YouControlBoth c when Filter(c.First) is { } first && Filter(c.Second) is { } second =>
                $"new ConditionDef.YouControlBoth({first}, {second})",
            ConditionDef.OpponentControls c when Condition(c.Condition) is { } inner =>
                $"new ConditionDef.OpponentControls({inner}{(c.Negated ? ", Negated: true" : "")})",
            ConditionDef.YouControlNone c => Filter(c.Filter) is { } filter ? $"new ConditionDef.YouControlNone({filter})" : null,
            ConditionDef.YouControlExactlyOne c => Filter(c.Filter) is { } filter ? $"new ConditionDef.YouControlExactlyOne({filter})" : null,
            ConditionDef.ThereIsOnTheBattlefield c => Filter(c.Filter) is { } filter
                ? $"new ConditionDef.ThereIsOnTheBattlefield({filter}, {(c.Contracted ? "true" : "false")})" : null,
            ConditionDef.PreviousTurn c =>
                $"new ConditionDef.PreviousTurn(ConditionDef.PreviousTurnFact.{c.Fact}, {DefinitionLiterals.Number(c.Minimum)})",
            ConditionDef.HasAttached c => Using("Majik.Core.Cards.Types", $"new ConditionDef.HasAttached(CardSubtype.{c.Attachment})"
                + (c.SaysThisCreature ? " { SaysThisCreature = true }" : "")),
            ConditionDef.DepartingPermanent departure when Filter(departure.Test) is { } test =>
                $"new ConditionDef.DepartingPermanent({test}, {DefinitionLiterals.Literal(departure.Pronoun)}"
                + (departure.ContractedSubject ? ", ContractedSubject: true)" : ")"),
            ConditionDef.DamageToDepartingPermanent damage =>
                $"new ConditionDef.DamageToDepartingPermanent({DefinitionLiterals.Number(damage.AtLeast)}"
                + (damage.Dealer is { } dealer ? $", {DefinitionLiterals.Literal(dealer)})" : ")"),
            ConditionDef.DepartedWithout without => $"new ConditionDef.DepartedWithout(ConditionDef.DepartureFact.{without.Fact})",
            ConditionDef.PowerIs c => $"new ConditionDef.PowerIs({DefinitionLiterals.Literal(c.Whose)}, {DefinitionLiterals.Number(c.Value)}, "
                + $"{(c.AtLeast ? "true" : "false")})",
            ConditionDef.SelfHasCounters c => Using("Majik.Core.Counters",
                $"new ConditionDef.SelfHasCounters({Families.PutCountersEffectFamily.SourceOf(c.Kind)}, {DefinitionLiterals.Number(c.AtLeast)})"),
            ConditionDef.SelfHasFewerCounters c => Using("Majik.Core.Counters",
                $"new ConditionDef.SelfHasFewerCounters({Families.PutCountersEffectFamily.SourceOf(c.Kind)}, "
                + $"{DefinitionLiterals.Number(c.Below)}, {Self(c.PrintedReference)})"
                + (c.SpellsHasNo ? " { SpellsHasNo = true }" : "")),
            _ => null,
        };
    }

    private string? Join(ObjectFilter left, string op, ObjectFilter right) =>
        Filter(left) is { } a && Filter(right) is { } b ? $"({a} {op} {b})" : null;
}

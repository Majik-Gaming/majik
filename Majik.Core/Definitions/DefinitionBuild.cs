using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Adventures;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Layers;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>
/// The one path from a <see cref="CardDefinition"/> to a card. The card it makes is wholly
/// the definition's: the printed line 0, a keyword marker for each keyword line and the
/// runtime object each frame makes (<see cref="FrameDef.Materialize"/>), and nothing else.
/// The builder refuses layouts and authored abilities it cannot materialize. A printed
/// transform frame registers its abilities on their face with the paragraph they came from.
/// A two-faced card is built as its front, with both faces' abilities on their own face; the
/// casting and land paths decide what reaches the other one. A meld card is one printed face,
/// tied to its pair (<see cref="CardDefinition.Meld"/>); the melded result is a card of its
/// own, never a face of either front (CR 713.1). A Saga face, on a card of any layout, is read
/// into its chapters (<see cref="PrintedSagaFaces"/>), and a Class or Case face into its levels or
/// its solve sections (<see cref="PrintedClassAndCaseFaces"/>).
/// </summary>
public static class DefinitionBuild
{
    /// <summary>How many printed faces a card of this layout is built with; null for a layout
    /// the builder has no handler for. An Adventure-layout card whose inset has a spell is also cast as that
    /// inset (CR 716.3, 721.3). A ModalDfc card is built with both faces' abilities and is cast as its front
    /// only (#5485): DefinitionLayoutGuardTests lets no card be authored in that layout.</summary>
    internal static int? PrintedFaceCount(Layout layout) => layout switch
    {
        Layout.Normal or Layout.Meld or Layout.Saga or Layout.Class or Layout.Case
            or Layout.Leveler or Layout.Prototype => 1,
        Layout.Transform or Layout.Flip or Layout.ModalDfc or Layout.Adventure or Layout.Split => 2,
        _ => null,
    };

    private static readonly AsyncLocal<Func<CardDefinition, CardDefinition>?> Altered = new();

    /// <summary>Until disposed, every card this flow builds from a definition is built from what
    /// <paramref name="alter"/> returns. Test seam: a test takes one line's abilities off a real card to show that
    /// the games playing the card notice.</summary>
    internal static IDisposable Altering(Func<CardDefinition, CardDefinition> alter)
    {
        var before = Altered.Value;
        Altered.Value = alter;
        return new Restore(before);
    }

    private sealed class Restore(Func<CardDefinition, CardDefinition>? before) : IDisposable
    {
        public void Dispose() => Altered.Value = before;
    }

    /// <summary>The card for <paramref name="owner"/>, built against the game the owner sits in or, for a
    /// player in none, a game of its own that nothing else sees (as the by-name build of a card is).</summary>
    public static ICard Build(CardDefinition definition, Player owner) =>
        Build(definition, ContextFor(owner));

    internal static ICard BuildDeclared(CardDefinition definition, string registeredName, Player owner) =>
        BuildDeclared(definition, registeredName, ContextFor(owner));

    internal static ICard BuildDeclared(CardDefinition definition, string registeredName, CardBuildContext context) =>
        Build(definition, context, isDeclared: registeredName == definition.Name);

    private static CardBuildContext ContextFor(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        return new CardBuildContext(owner, null, owner.Game?.Services ?? GameBuilder.BuildDetached().Services);
    }

    public static ICard Build(CardDefinition definition, CardBuildContext context) =>
        Build(definition, context, isDeclared: false);

    private static ICard Build(CardDefinition definition, CardBuildContext context, bool isDeclared)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(context);
        using var origin = BuildOrigin.Begin(context.Services.Replacements, context.Services.EventBus);

        if (isDeclared || NamedCardFactory.IsDeclared(definition))
            // A row with no card type holds no printed card to read (a stand-in repository).
            definition = context.Entity is { HoldsAPrintedCard: true } row
                ? row.Print : EmbeddedCardRepository.Shared.GetByName(definition.Name)?.Print ?? definition;

        if (Altered.Value is { } alter) definition = alter(definition);

        var expectedFaces = PrintedFaceCount(definition.Layout)
            ?? throw new NotSupportedException($"{definition.Name}: the {definition.Layout} layout has no handler yet.");
        if (definition.Faces.Count != expectedFaces)
            throw new NotSupportedException($"{definition.Name}: {definition.Layout} needs {expectedFaces} printed faces.");
        if (definition.Layout == Layout.Split && (!definition.HasSplitSpellFaces
            || SplitCards.Named(definition.Name) is { Aftermath: true }
            || definition.HasFuseKeyword && !definition.HasFusableSpellFaces))
            throw new NotSupportedException($"{definition.Name}: the split definition has unsupported halves or cast ways.");
        if (definition.Layout == Layout.Meld ? definition.Meld?.Includes(definition.Name) != true : definition.Meld is not null)
            throw new NotSupportedException(
                $"{definition.Name}: a meld card, and no other, names the meld pair it belongs to.");

        var printedTransformCreature = PrintedTransformCreatureFaces.CanBuild(definition);
        if (printedTransformCreature) definition = PrintedTransformCreatureFaces.Read(definition);
        if (PrintedSiegeFaces.CanBuild(definition)) definition = PrintedSiegeFaces.Read(definition);
        var printedFlip = definition.Layout == Layout.Flip;
        if (printedFlip) definition = PrintedFlipFaces.Read(definition);
        // Last: a Saga face of any layout, and only the lines the readers above left.
        var printedSaga = PrintedSagaFaces.CanRead(definition);
        if (printedSaga) definition = PrintedSagaFaces.Read(definition);
        var printedSections = PrintedClassAndCaseFaces.CanRead(definition);
        if (printedSections) definition = PrintedClassAndCaseFaces.Read(definition);
        var front = definition.Faces[0].Printed;
        var card = DeckCardShellBuilder.Shell(definition.Layout == Layout.Split ? front with { Name = definition.Name } : front,
            DeckCardShellBuilder.PickPrimaryType(front.Types) ?? front.Types[0], requireStats: true);
        var owner = context.Owner;
        card.SetOwner(owner);
        card.SetController(owner);
        // CR 702.114a. A card of two faces reads its colour from the selected face (CardColors).
        if (expectedFaces == 1 && definition.Faces[0].Abilities.OfType<AbilityDef.Keyword>().Any(k => k.Name == "Devoid"))
            card.SetDevoid(true);
        // CR 702.73a, 604.3 — every creature type, in every zone.
        if (expectedFaces == 1 && definition.Faces[0].Abilities.OfType<AbilityDef.Keyword>().Any(k => k.Name == Changeling.Keyword))
            Changeling.Define(card);

        if (expectedFaces == 2 || definition.Layout == Layout.Meld) card.PrintedDefinition = definition;
        if (definition.Layout == Layout.Split) card.SetSplitCard(SplitCards.FromDefinition(definition));
        // Which face is up. A modal card carries no way to cast or play its back from here (#5485).
        if (definition.Layout == Layout.ModalDfc)
            card.MdfcState = new MdfcState(front.Name, definition.Faces[1].Printed.Name);
        if (definition.Layout == Layout.Transform)
        {
            var back = definition.Faces[1].Printed;
            card.MdfcState = new MdfcState(front.Name, back.Name, new BackFaceCharacteristics(
                back.Name, back.Types.Contains(CardType.Creature), back.Power ?? 0, back.Toughness ?? 0,
                back.Types, back.Subtypes, back.Supertypes, colors: [.. back.ToCharacteristics().Colors],
                loyalty: back.Loyalty, oracleText: back.OracleText,
                hasPrintedPowerToughness: back.PrintedPower is not null || back.PrintedToughness is not null || back.Types.Contains(CardType.Creature)));
        }
        var readFaces = printedTransformCreature || printedFlip || printedSaga || printedSections
            ? definition.Faces.ToArray() : null;
        for (var i = 0; i < expectedFaces; i++)
        {
            var face = definition.Faces[i];
            var frames = new FrameBuildContext(card, context, i);
            MaterializeFace(definition, face, frames, owner, markers: true);
            if (readFaces is not null)
            {
                // Copies only rebind a legacy activation if its original build produced an ability.
                var bound = face.Abilities.Where(frame => frame is not PrintedTransformCreatureFaces.BinderActivation binder
                    || card.PrintedAbilitiesOnFace(i, binder.SourceParagraph).Any());
                readFaces[i] = new FaceDef(face.Printed, new Seq<AbilityDef>(bound), face.Spell);
            }
        }

        if (readFaces is not null)
        {
            definition = new CardDefinition(definition.Name, definition.Layout, new Seq<FaceDef>(readFaces), definition.DefinitionKey)
            {
                Meld = definition.Meld,
            };
            card.PrintedDefinition = definition;
        }
        card.PrintedBuild = definition;
        // CR 716.3, 721.3 — the inset is a way to cast the card, not an ability of the permanent.
        if (definition.Layout == Layout.Adventure && definition.Faces[1].Spell is not null)
            card.AdventureSpec = AdventureSpec.Of(definition.Faces[1]);
        origin.Stamp(card);
        ConstructionAudit.Current?.RecordRoute(card, "definition");
        return card;
    }

    // CR 208.2a. The definition supplies exactly the numbers the card prints as a star.
    internal static bool PrintsStarsFor(PrintedFace printed, FrameDef defining) =>
        Starred(printed.Power, printed.PrintedPower) == defining.DefinesPower
        && Starred(printed.Toughness, printed.PrintedToughness) == defining.DefinesToughness;

    // "*", "1+*", "*+1": a number the face leaves to an ability.
    private static bool Starred(int? number, string? printed) => number is null && printed?.Contains('*') == true;

    /// <summary>
    /// The one place a face's abilities become runtime objects: for a card being built
    /// (<paramref name="markers"/>: validate the printed face and install keyword markers) and for a copy of one
    /// (CR 707.2: the same frames, onto the copy; its keywords are copiable values the layers give it).
    /// </summary>
    internal static void MaterializeFace(
        CardDefinition definition, FaceDef face, FrameBuildContext frames, Player owner, bool markers) =>
        MaterializeAbilities(definition, face.Printed, face.Abilities, frames, owner, markers);

    // A line comparison can materialize an individual ability from a validated face. Its linked
    // ability is proved from its own printed occurrence and does not install a second copy here.
    internal static void MaterializeAbilities(CardDefinition definition, PrintedFace printed, Seq<AbilityDef> abilities,
        FrameBuildContext frames, Player owner, bool markers)
    {
        var card = frames.Card;
        var face = frames.Face;
        frames.Face = (definition, printed);
        MaterializeEach(definition, printed, abilities, frames, owner, markers);
        frames.Face = face;

        // CR 305.6: a land has the intrinsic mana ability of each basic land type it prints. A copy of the card
        // gets them too, as it gets every printed line (CR 707.2).
        if (printed.Types.Contains(CardType.Land) && card is Permanent land)
            foreach (var landType in printed.Subtypes.Where(Majik.Core.Rules.Domain.BasicLandTypes.Contains).Distinct())
                frames.Add(EffectiveManaAbilities.BuildBasicMana(land, owner, landType));
    }

    // The abilities alone, for a face and for the abilities a frame carries (a station symbol's, CR 722.2).
    internal static void MaterializeEach(CardDefinition? definition, PrintedFace? printed, Seq<AbilityDef> abilities,
        FrameBuildContext frames, Player owner, bool markers)
    {
        var card = frames.Card;
        var name = definition?.Name ?? card.Name;
        for (var i = 0; i < abilities.Count; i++)
        {
            var ability = abilities[i];
            frames.SourceParagraph = (ability as FrameDef)?.SourceParagraph;
            switch (ability)
            {
                // Rule 702.102a. The split cast route consumes the card-wide keyword.
                case AbilityDef.Keyword { Name: SplitCards.FuseKeyword, Value: null }
                    when definition?.Layout == Layout.Split:
                    if (markers) frames.Add(new KeywordAbility(SplitCards.FuseKeyword, card, owner));
                    break;
                // CR 702.88a. The typed marker is read as the instant or sorcery resolves.
                case AbilityDef.Keyword { Name: Rebound.Keyword, Value: null }
                    when printed is not null && (printed.Types.Contains(CardType.Instant) || printed.Types.Contains(CardType.Sorcery)):
                    if (markers) frames.Add(new KeywordAbility(Rebound.Keyword, card, owner));
                    break;
                // CR 702.40, 702.85, 702.144. These triggers function while the card is a spell.
                case AbilityDef.Keyword { Name: StormHelper.Keyword or CascadeHelper.Keyword or Demonstrate.Keyword, Value: null } spellKeyword:
                    if (markers) frames.Add(new KeywordAbility(spellKeyword.Name, card, owner));
                    frames.Add(spellKeyword.Name switch
                    {
                        StormHelper.Keyword => StormHelper.Build(card, owner),
                        CascadeHelper.Keyword => CascadeHelper.Build(card, owner),
                        _ => Demonstrate.Build(card, owner),
                    });
                    break;
                // A keyword that is a triggered ability built from its bearer: the marker on a card being
                // built, and the trigger on it or on a copy of it (CR 707.2).
                case AbilityDef.Keyword keyword
                    when KeywordTriggers.Has(keyword.Name) && card is Permanent bearer:
                    var trigger = KeywordTriggers.Build(keyword.Name, bearer, owner, keyword.Value);
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner, keyword.Value));
                    frames.Add(trigger);
                    break;
                // CR 702.92a, 702.163a, 702.182a. Copies build the same entry program as printed Equipment.
                case AbilityDef.Keyword { Value: null } keyword
                    when EquipmentEntry.PrintedToken(keyword.Name) is { } token && card is Permanent equipment:
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner));
                    frames.Add(EquipmentEntry.Build(equipment, owner, keyword.Name, token));
                    break;
                // CR 702.165a — consume the marker and its matching entry frame together.
                case AbilityDef.Keyword { Name: EffectDef.Backup.Keyword } keyword:
                    if (printed is null || !printed.Types.Contains(CardType.Creature) || i + 1 == abilities.Count
                        || abilities[i + 1] is not TriggeredAbilityDef
                            { When: TriggerDef.EntersSelf, Effect: EffectDef.Backup backup, Targets: [var target] } entry
                        || target != Targeting.TargetSpec.CreaturePermanent || keyword.Value != backup.Count
                        || !backup.MatchesSuffix(abilities, i + 2))
                        throw new NotSupportedException($"{name}: Backup needs its matching entry frame and printed abilities.");
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner, keyword.Value));
                    frames.SourceParagraph = entry.SourceParagraph;
                    entry.Materialize(frames);
                    i++;
                    break;
                case TriggeredAbilityDef { Effect: EffectDef.Backup }:
                    throw new NotSupportedException($"{name}: Backup needs its numbered marker.");
                case AbilityDef.Keyword keyword when BloodthirstReplacement.IsKeyword(keyword.Name) && card is Permanent:
                    if (markers) frames.Add(BloodthirstReplacement.Marker(card, owner, keyword.Value));
                    break;
                // CR 702.44a, 614.1c: sunburst's own replacement; the marker tells a payment and a bot's X that colours count.
                case AbilityDef.Keyword { Name: Keywords.SunburstFactory.Keyword, Value: null } keyword when card is Permanent:
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner));
                    frames.Replace(Keywords.SunburstFactory.Replacement(card));
                    break;
                // A numbered keyword read from its markers, one for each instance (CR 702.164b).
                case AbilityDef.Keyword { Value: > 0 } keyword when KeywordMarkers.IsNumbered(keyword.Name) && card is Permanent:
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner, keyword.Value));
                    break;
                case AbilityDef.Keyword { Name: Keywords.AscendRules.Keyword } when card is not Permanent:
                    throw new NotSupportedException($"{name}: spell Ascend needs a resolution instruction.");
                case AbilityDef.Keyword keyword:
                    // A keyword with a rule of its own (ward, flashback) expands through its family.
                    // Devoid is read as the card's colour, not from the marker (CR 702.114, CardColors); changeling
                    // as the creature types of a card of one face (CR 702.73a).
                    // Partner changes deck construction only (CR 702.124a): the deck check reads it from the text.
                    if (keyword.Value is not null || KeywordMarkers.IsNumbered(keyword.Name)
                        || keyword.Name is not ("Devoid" or "Partner") && !(keyword.Name == Changeling.Keyword && definition?.Faces.Count == 1)
                        && !KeywordMarkers.IsReadFromMarker(keyword.Name))
                        throw new NotSupportedException(
                            $"{name}: the keyword {keyword.Name} is more than a marker the rules read; its family brings it.");
                    if (markers) frames.Add(new KeywordAbility(keyword.Name, card, owner));
                    break;
                case AbilityDef.Static fixedAbility:
                    frames.AddStatic(fixedAbility);
                    break;
                // CR 707.9b–d: a copy may change the type line and retain its definition of power and toughness.
                case FrameDef { DefinesPowerToughness: true } defining when markers
                    && (definition?.Layout != Layout.Normal || printed is null || !printed.Types.Contains(CardType.Creature)
                        || !PrintsStarsFor(printed, defining)
                        || abilities.Count(a => a is FrameDef { DefinesPowerToughness: true }) != 1):
                    throw new NotSupportedException($"{name}: this characteristic-defining ability needs a normal creature with "
                        + "the stars it supplies.");
                // CR 702.41a, 702.125a. A cost line printed as a keyword keeps the keyword on the card.
                case CostModifierDef { PrintedKeyword: not CostKeyword.None } reduction:
                    if (markers) frames.Add(new KeywordAbility(reduction.PrintedKeyword.ToString(), card, owner));
                    reduction.Materialize(frames);
                    break;
                case FrameDef frame:
                    frame.Materialize(frames);
                    break;
                default:
                    throw new NotSupportedException($"{name}: {ability.GetType().Name} has no frame.");
            }
        }
    }
}

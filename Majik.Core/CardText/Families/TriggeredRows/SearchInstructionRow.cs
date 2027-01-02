using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The controller, each player or each opponent searches their library once, moves the found cards, then
/// shuffles (CR 101.4, 701.23, 701.24). An X bound is a spell's, whose cost announces it (CR 107.3a).</summary>
internal sealed class SearchInstructionRow : TriggerInstructionRow
{
    internal const string Name = "search-library";
    internal override string Id => Name;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.SearchForLands),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger,
        ["search your library for ", "each player may search their library for ", "each opponent may search their library for "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.SearchForLands { Zones: SearchZones.Library };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.SearchForLands search && Admits(search);

    // The established spell, activation and fetch-land families keep their library land searches.
    // The trigger product uses Matches and can combine those same words with the watched events.
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.SearchForLands search
        && (search.Searchers != LibrarySearchers.You || search.ManaValue is not null || !LandQuality.IsSingleLand(search.Finds)
            || search.Count > 2 || search.Amount is not null || search.Reveal == false || search.To == FoundLandsGo.IntoExile)
        && Admits(search);
    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        (host != InstructionHost.Trigger || !BindsX(effect))
        && (host != InstructionHost.Spell || effect is not EffectDef.SearchForLands search || !LandSearchSpellFamily.Owns(search));
    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) => !BindsX(effect);
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool UsesOnlyController => true;
    internal override bool UsesControllerAlone(EffectDef effect) =>
        effect is EffectDef.SearchForLands { Searchers: LibrarySearchers.You };

    private static bool BindsX(EffectDef effect) =>
        effect is EffectDef.SearchForLands { ReadsAnnouncedX: true };
    internal override bool ReservesLegacyRecords => false;
    internal override bool Joins(EffectDef effect) => false;

    internal static bool Admits(EffectDef.SearchForLands search) => NamedLibrarySearchWords.Print(search) is not null || search is
        {
            Zones: SearchZones.Library, ShareALandType: false, UntapFoundIf: null,
            ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false,
            To: FoundLandsGo.IntoYourHand or FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped
                or FoundLandsGo.IntoYourGraveyard or FoundLandsGo.IntoExile or FoundLandsGo.TopAfterShuffle
                or FoundLandsGo.TappedBattlefieldThenHand,
        } && (LandQuality.IsSingleLand(search.Finds) || LandQuality.Words(search.Finds) is null)
          && LandSearchEffectFamily.Print(search) is not null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        LandSearchEffectFamily.ReadLibrary(phrase.Text, phrase.Card);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.SearchForLands { Zones: SearchZones.Library } search ? LandSearchEffectFamily.Print(search) : null;
}

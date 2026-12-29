using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The controller searches their library once, moves the found cards, then shuffles (CR 701.23, 701.24).</summary>
internal sealed class SearchInstructionRow : TriggerInstructionRow
{
    internal const string Name = "search-library";
    internal override string Id => Name;
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.SearchForLands),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger, ["search your library for "]);

    internal override bool Records(EffectDef effect) => effect is EffectDef.SearchForLands { Zones: SearchZones.Library };
    internal override bool Matches(EffectDef effect) => effect is EffectDef.SearchForLands search && Admits(search);

    // The established spell, activation and fetch-land families keep their library land searches.
    // The trigger product uses Matches and can combine those same words with the watched events.
    internal override bool MatchesExposed(EffectDef effect) =>
        effect is EffectDef.SearchForLands search && !LandQuality.IsSingleLand(search.Finds) && Admits(search);
    internal override bool MayBeOptional(EffectDef effect) => true;
    internal override bool UsesOnlyController => true;
    internal override bool ReservesLegacyRecords => false;
    internal override bool Joins(EffectDef effect) => false;

    internal static bool Admits(EffectDef.SearchForLands search) => search is
        {
            Zones: SearchZones.Library, ShareALandType: false, UntapFoundIf: null,
            ConditionalShuffle: false, GraveyardFirst: false, ThenPutInHand: false, Reveal: null,
            To: FoundLandsGo.IntoYourHand or FoundLandsGo.OntoTheBattlefield or FoundLandsGo.OntoTheBattlefieldTapped,
        } && search is { Count: 1, UpTo: false } or { Count: 2, UpTo: true }
          && (LandQuality.IsSingleLand(search.Finds)
              || (search.To == FoundLandsGo.IntoYourHand || LibrarySearchQuality.GuaranteesPermanent(search.Finds))
              && LibrarySearchQuality.Words(search.Finds) is not null);

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session) =>
        LandSearchEffectFamily.ReadLibrary(phrase.Text);

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.SearchForLands { Zones: SearchZones.Library } search ? LandSearchEffectFamily.Print(search) : null;
}

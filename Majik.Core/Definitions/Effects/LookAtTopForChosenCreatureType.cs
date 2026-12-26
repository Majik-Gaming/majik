using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Look privately, then optionally reveal a matching creature and put that same object into hand
    /// (CR 607.2d, 608.2c, 701.20, 400.7).</summary>
    public sealed record LookAtTopForChosenCreatureType : EffectDef
    {
        private static readonly LinkDef.Chosen TypeChoice = new(ChoiceSlot.CreatureType);

        internal override IEnumerable<LinkDef> Links => [TypeChoice];
        internal override BotIntent Intent => BotIntent.CardAdvantage;
        internal override string SourceIn(CardText.DefinitionSourceWriter writer) =>
            "new EffectDef.LookAtTopForChosenCreatureType()";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var you = context.Controller;
            var library = you.Zones.Library;
            if (library.CardsView.FirstOrDefault() is not Card top || you.HasLost) return;
            var resolution = context.Resolution;
            if (resolution.DecisionsOf(you) is not { } decisions) return;

            var original = top.Ref;
            var type = TypeChoice.Read(context) is string name ? CreatureTypes.ToSubtype(name) : null;
            ICard[] eligible = type is { } chosen
                && CurrentCharacteristics.HasType(top, CardType.Creature) && CurrentCharacteristics.HasSubtype(top, chosen) ? [top] : [];
            using var showing = RevealAndChoose.ShowLibraryCards(you, [top], context.SourceName, reveals: false);
            var picked = await decisions.FromLookedAtAsync(you, resolution.Game, [top], eligible,
                "Reveal a creature card of the chosen type", resolution.Ct).ConfigureAwait(false);
            if (eligible.Length == 0 || !ReferenceEquals(picked, top) || !StillInLibrary()) return;

            LibrarySearch.PublishRevealIfRequested(you, top, context.SourceName);
            if (!StillInLibrary()) return;
            if (ZoneServiceRegistry.Get(you) is { } zones)
                await zones.MoveCardsToAsync([new ZoneMove(top, ZoneType.Hand)], resolution).ConfigureAwait(false);
            else
                ZoneService.MoveNonbattlefieldCards([top], ZoneType.Hand);

            bool StillInLibrary() => !you.HasLost && top.Ref == original
                && top.Zone == ZoneType.Library && ReferenceEquals(top.HeldBy, library);
        }
    }
}

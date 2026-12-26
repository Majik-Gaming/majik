using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.CardData.SpellTemplates;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.CardData.SpellTemplates.Templates.Bespoke;

/// <summary>
/// Recross the Paths: "Reveal cards from the top of your library until you
/// reveal a land card. Put that card onto the battlefield and the rest on the
/// bottom of your library in any order. Clash with an opponent…"
///
/// The clash is not built here: a game takes the card's own spell from
/// <c>RecrossThePathsFactory</c>, which shares <see cref="PutOntoBattlefieldAsync"/>.
/// </summary>
public sealed class RevealUntilLandToBattlefieldTemplate : ISpellTemplate
{
    private static readonly Regex Pattern = new(
        @"^reveal\s+cards\s+from\s+the\s+top\s+of\s+your\s+library\s+until\s+you\s+reveal\s+a\s+land\s+card\.\s*put\s+that\s+card\s+onto\s+the\s+battlefield\s+and\s+the\s+rest\s+on\s+the\s+bottom\s+of\s+your\s+library\s+in\s+any\s+order",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    public int Priority => 70;
    public string Name => "RevealUntilLandToBattlefield";
    public BotIntent Intent => BotIntent.Ramp;

    public SpellDefinition? TryBind(SpellBindContext ctx) =>
        SpellTemplateBindHelper.DefaultTryBind(this, ctx);

    public IReadOnlyDictionary<string, string>? TryExtractParams(string oracleText) =>
        Pattern.IsMatch(oracleText) ? EmptyParams.Instance : null;

    public SpellDefinition Rehydrate(IReadOnlyDictionary<string, string> @params, SpellBindContext ctx) =>
        RecrossThePathsSpell(ctx.Caster);

    private static SpellDefinition RecrossThePathsSpell(Player caster) => new(
        Modes: Array.Empty<string>(), HasVariableX: false,
        TargetRequests: Array.Empty<TargetRequest>(),
        EffectFactory: _ => new IEffect[] { new Effect("Recross the Paths", rc =>
            PutOntoBattlefieldAsync(rc.YouOf(caster), rc, "Recross the Paths")) });

    /// <summary>
    /// Rule 701.20a: reveal cards off the top of
    /// <paramref name="caster"/>'s library in order until a land card is
    /// revealed; put that land onto the battlefield and every other revealed
    /// card on the bottom of the library in the order they choose. If the library is exhausted without a land,
    /// every revealed card is on the bottom and nothing enters.
    /// </summary>
    internal static async ValueTask PutOntoBattlefieldAsync(Player caster, ResolutionContext ctx, string cardName)
    {
        var (showing, revealedCards, hits) = RevealAndChoose.RevealUntil(caster, static card => CurrentCharacteristics.HasType(card, CardType.Land), cardName);
        using var shown = showing;
        var land = hits.FirstOrDefault();
        var bottomed = revealedCards.Where(card => !ReferenceEquals(card, land)).ToList();

        // CR 614.1c, 614.12: a choice made as the land enters is asked.
        if (land is not null)
            await ZoneService.PutOntoBattlefieldAsync([new ZoneMove(land, ZoneType.Battlefield, caster)], ctx).ConfigureAwait(false);

        await LibraryBottom.PutInChosenOrderAsync(ctx, caster, bottomed, shown).ConfigureAwait(false);
    }
}

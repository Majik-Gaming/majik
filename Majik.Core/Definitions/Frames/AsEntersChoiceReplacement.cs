using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

/// <summary>
/// CR 614.12 — the replacement effect an <see cref="AsEntersChoiceDef"/> makes: as the card's
/// own move onto the battlefield happens, its controller chooses one object the
/// definition's filter picks, a printed card type, or a printed anchor word (CR 109.5, 614.12).
/// A link reads the entering permanent's choice (CR 607.2d, 607.2m).
/// With no candidate, nothing is chosen and the link reads nothing. A
/// move that cannot ask (no decision context) leaves nothing chosen and is reported like
/// the other as-enters choices (#3929).
/// </summary>
internal sealed class AsEntersChoiceReplacement : IReplacementEffect<ZoneMoveIntent>
{
    private readonly Card _card;
    private readonly AsEntersChoiceDef _choice;
    private readonly ZoneService _zones;
    private readonly ReplacementBus _bus;
    private Layers.Timestamp _copyEffect;

    public AsEntersChoiceReplacement(Card card, AsEntersChoiceDef choice, ZoneService zones, ReplacementBus bus)
    {
        _card = card;
        _choice = choice;
        _zones = zones;
        _bus = bus;
    }

    /// <summary>The choice is made on every path that puts the card onto the battlefield, a token that is a
    /// copy of it included (CR 614.12, 707.2): where no move can wait for an answer it is asked through the
    /// game, as a copy's choice is.</summary>
    public bool AsksOnEveryPath => true;

    public ICard EntryAbilitySource => _card;
    public bool OneShot => false;

    public object? Tag => this;

    public bool RequiresChoice => true;

    internal void StampCopy(Layers.Timestamp copyEffect) => _copyEffect = copyEffect;

    public bool Applies(ZoneMoveIntent intent, IReadOnlyList<object> history) =>
        ReferenceEquals(intent.Card, _card)
        && intent.ToZone == ZoneType.Battlefield
        && intent.FromZone != ZoneType.Battlefield;

    public ZoneMoveIntent? Replace(ZoneMoveIntent intent, IReadOnlyList<object> history)
    {
        Clear();
        var chooser = intent.Controller ?? _card.Owner;
        var askNow = _bus.AskNow;
        var decisions = chooser is null ? null : Decisions.PlayerDecisions.Of(chooser);
        if (chooser is null || askNow is null || decisions is null || !decisions.IsSeated(chooser))
        {
            _zones.ReportChoiceSkipped(_card, this);
            return intent;
        }

        var candidates = Candidates(chooser);
        if (candidates.Count == 0) return intent;
        // A move with no context to await through: the game asks and its thread waits (CR 616.1).
        askNow(async ct =>
        {
            intent = Record(intent, await decisions.Ask(Question(chooser, candidates), ct).ConfigureAwait(false));
            return true;
        });
        return intent;
    }

    public async ValueTask<ZoneMoveIntent?> ReplaceAsync(ZoneMoveIntent intent, IReadOnlyList<object> history, ResolutionContext ctx)
    {
        Clear();
        // The entering permanent's controller chooses (CR 614.12).
        var chooser = intent.Controller ?? _card.Owner;
        var decisions = chooser is null ? null : ctx.DecisionsOf(chooser);
        if (chooser is null || decisions is null)
        {
            _zones.ReportChoiceSkipped(_card, this);
            return intent;
        }

        var candidates = Candidates(chooser);
        if (candidates.Count == 0) return intent;
        return Record(intent, await decisions.Ask(Question(chooser, candidates, ctx.Game), ctx.Ct).ConfigureAwait(false));
    }

    // "Another creature you control": the permanents on the battlefield the filter matches,
    // read for the entering card, which is not on the battlefield yet (CR 614.12).
    // A card type: the types the line names, in printed order.
    private List<object> Candidates(Player chooser)
    {
        if (_choice.Slot == ChoiceSlot.CardType) return [.. _choice.CardTypes.Select(type => (object)type)];
        if (_choice.Slot == ChoiceSlot.AnchorWord) return [.. _choice.AnchorWords.Select(word => (object)word)];
        var scope = new LiveScope(_card as Permanent, chooser, null);
        return chooser.Zones.Battlefield.GetCards().OfType<Permanent>()
            .Where(permanent => LiveDefinition.Matches(_choice.Among!, scope, permanent))
            .Cast<object>().ToList();
    }

    private Decisions.DeclarativeChoice Question(Player chooser, List<object> candidates, Majik.Core.Game.GameContext? view = null) =>
        Decisions.DeclarativeChoice.Of(
            chooser, view,
            new ChoiceRequest(ChoiceKind.PickOne, _choice.Prompt, Min: 1, Max: 1, candidates,
                Intent: _choice.Slot == ChoiceSlot.Creature ? BotIntent.Protection : BotIntent.None));

    private ZoneMoveIntent Record(ZoneMoveIntent intent, IReadOnlyList<object> picked)
    {
        switch (_choice.Slot)
        {
            case ChoiceSlot.CardType:
                _card.ChoicesToWrite.CardType = (Cards.Types.CardType)picked[0];
                _card.ChoicesToWrite.CardTypeCopyEffect = _copyEffect;
                break;
            case ChoiceSlot.AnchorWord: return intent with { EntryAnchorChoice = (_copyEffect, (EntryAnchor)picked[0]) };
            case ChoiceSlot.Creature:
                _card.ChoicesToWrite.Creature = ((Permanent)picked[0]).Ref;
                _card.ChoicesToWrite.CreatureCopyEffect = _copyEffect;
                break;
        }
        return intent;
    }

    // The choice belongs to one object (CR 400.7): a move that skips this replacement leaves none.
    private void Clear()
    {
        if (_card.ChoicesMade is not { } made) return;
        switch (_choice.Slot)
        {
            case ChoiceSlot.CardType: made.CardType = null; break;
            case ChoiceSlot.Creature: made.Creature = null; break;
        }
    }
}

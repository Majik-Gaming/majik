using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    // CR 613.1b. A new or expiring grant only needs the other grants on its own anchor.
    private Dictionary<Permanent, List<DefinedEffect>>? _controlEffects;

    internal IReadOnlyList<DefinedEffect> ControlOn(Permanent anchor) =>
        _controlEffects?.GetValueOrDefault(anchor) is { } effects ? effects : [];

    private void IndexControl(ContinuousEffect effect)
    {
        if (effect is not DefinedEffect { Control: not null, Anchor: { } anchor } defined) return;
        _controlEffects ??= new(ReferenceEqualityComparer.Instance);
        if (!_controlEffects.TryGetValue(anchor, out var effects)) _controlEffects.Add(anchor, effects = []);
        effects.Add(defined);
    }

    private void ForgetControl(ContinuousEffect effect)
    {
        if (effect is not DefinedEffect { Control: not null, Anchor: { } anchor } defined
            || _controlEffects?.GetValueOrDefault(anchor) is not { } effects) return;
        effects.Remove(defined);
        if (effects.Count == 0) _controlEffects.Remove(anchor);
    }

    private ControlBatch? _controlBatch;

    internal IDisposable? TransferTogether(bool several) =>
        several && _controlBatch is null ? _controlBatch = new(this) : null;

    internal void SettleControl(Permanent target, Player recipient)
    {
        if (_controlBatch is { } batch) batch.Set(target, recipient);
        else if (!ExileForLostController(target, recipient)) target.ChangeController(recipient);
    }

    private static bool ExileForLostController(Permanent target, Player recipient)
    {
        // CR 800.4c. The default controller has left; ownership never determines who gets control.
        if (!recipient.HasLost || target.HeldBy is not Zone { Type: ZoneType.Battlefield }
            || target.Controller is not { HasLost: false } || ReferenceEquals(target.Owner, recipient)
            || target.Owner?.Game?.Services.Zones is not { } zones) return false;
        zones.MoveCard(target, ZoneType.Battlefield, ZoneType.Exile);
        return true;
    }

    private void PublishEffect(ContinuousEffect effect, bool added)
    {
        if (_eventBus is not { } bus) return;
        if (_controlBatch is { } batch) batch.Record(effect, added);
        else if (added) bus.Publish(new ContinuousEffectAddedEvent(effect));
        else bus.Publish(new ContinuousEffectRemovedEvent(effect));
    }

    private sealed class ControlBatch(ContinuousEffectsService service) : IDisposable
    {
        private Dictionary<Permanent, Player>? _recipients;
        private List<(ContinuousEffect Effect, bool Added)>? _events;

        internal void Set(Permanent target, Player recipient) => (_recipients ??= new(ReferenceEqualityComparer.Instance))[target] = recipient;

        internal void Record(ContinuousEffect effect, bool added) => (_events ??= []).Add((effect, added));

        public void Dispose()
        {
            try
            {
                while (_recipients is { } recipients)
                {
                    _recipients = null;
                    Apply(recipients);
                }
            }
            finally
            {
                service._controlBatch = null;
            }
            if (_events is not null)
                foreach (var (effect, added) in _events) service.PublishEffect(effect, added);
        }

        private void Apply(Dictionary<Permanent, Player> recipients)
        {
            var transfers = new List<(Permanent Card, Zone From, Zone To)>(recipients.Count);
            var former = new List<Player>(recipients.Count);
            foreach (var (card, recipient) in recipients)
            {
                if (card.HeldBy is not Zone { Type: ZoneType.Battlefield } from
                    || card.StageBattlefieldControl(recipient) is not { } previous) continue;
                transfers.Add((card, from, (Zone)recipient.Zones.Battlefield));
                former.Add(previous);
            }
            Zone.HandOverTogether(transfers);
            if (transfers.Count > 0) service.Invalidate();
            for (var i = 0; i < transfers.Count; i++) transfers[i].Card.FinishControl(former[i], handedOver: true);
            foreach (var (card, recipient) in recipients) ExileForLostController(card, recipient);
        }
    }
}

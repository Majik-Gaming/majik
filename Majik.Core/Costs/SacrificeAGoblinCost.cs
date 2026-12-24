using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// "Sacrifice a Goblin" additional cost — controller must have at least
/// one Goblin on the battlefield (includes self per oracle: no "another"
/// qualifier). Pays by sacrificing one Goblin via raw-zone manipulation,
/// preferring another Goblin first and falling back to self when self is
/// the only candidate. Mirrors the deterministic v1 picker used by
/// <c>SkirkProspectorFactory</c>'s mana-ability cost.
/// </summary>
public sealed class SacrificeAGoblinCost : SacrificeFilteredCost, IRebindableCost
{
    private readonly Permanent _self;
    private readonly Player _controller;

    public Permanent Self => _self;

    public new Creature? Sacrificed => base.Sacrificed as Creature;

    public SacrificeAGoblinCost(Permanent self, Player controller)
        : base(p => p.IsEffectivelyCreature() && p.HasSubtype(CardSubtype.Goblin), "Sacrifice a Goblin")
    {
        _self = self ?? throw new ArgumentNullException(nameof(self));
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        Source = self;
    }

    ICost IRebindableCost.RebindTo(object oldSource, object newSource)
    {
        if (!ReferenceEquals(oldSource, _self)) return this;
        if (newSource is not Permanent newSelf) return this;
        return new SacrificeAGoblinCost(newSelf, newSelf.Controller ?? _controller);
    }
}

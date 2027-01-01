using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A fixed gain for the resolving controller, target or group (CR 109.5, 115.1, 119.3).
/// The trigger frame supplies the choice for "you may gain" (CR 603.5).</summary>
internal sealed class GainLifeRow : TriggerInstructionRow
{
    internal override string Id => "gain-life";
    internal override InstructionHost JoinedHosts => InstructionHost.Activation;
    internal override IReadOnlyList<string> JoinedWords { get; } = ["gain ", "you gain "];
    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.GainLife),
        InstructionHost.Activation | InstructionHost.Spell | InstructionHost.Trigger,
        ["you gain ", .. GainLifeEffectFamily.Players.Prefixes], RequiredText: " life");

    private const string Both = "you and that player each gain that much life";
    private const string Opponents = "each opponent gains that much life";

    internal override bool Records(EffectDef effect) => effect is EffectDef.GainLife;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.GainLife
        { Who: null or Drawers.You or Drawers.ObjectController or Drawers.DefendingPlayer or Drawers.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: > 0 } }
        || effect is EffectDef.GainLife { Amount: var amount }
            && (QuantityDef.TriggeringEventAmount.IsDamage(amount)
                || amount is QuantityDef.TriggeringCreatureToughness or QuantityDef.TriggeringCreaturePower { SaysIts: true });

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness or QuantityDef.TriggeringCreaturePower }
        || trigger is TriggerDef.ObjectLeaves { OneOrMore: false, OrSelf: false } death
            && TriggerDef.ObjectLeaves.OnlyType(death.What, Cards.Types.CardType.Creature)
        || effect is EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness }
            && trigger is TriggerDef.ObjectHitsAPlayer or TriggerDef.YourCreatureSubtypeHitsAPlayer;
    internal override bool MatchesExposed(EffectDef effect) => effect is EffectDef.GainLife
        { Who: null or Drawers.You or Drawers.Target or Drawers.Each or Drawers.ObjectController or Drawers.DefendingPlayer or Drawers.TriggeringPlayer, Amount: QuantityDef.Fixed { Value: > 0 } }
        || GainsAnnouncedX(effect);

    private const string AnnouncedLife = "X life";

    // Only a spell announces an X that its words name (CR 107.3a).
    private static bool GainsAnnouncedX(EffectDef effect) =>
        effect is EffectDef.GainLife { Who: Drawers.Target, Amount: QuantityDef.X };

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        !GainsAnnouncedX(effect) || host == InstructionHost.Spell;

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect.EventAmountNeeds | NamedPlayerWords.Needs((effect as EffectDef.GainLife)?.Who)
        | (effect is EffectDef.GainLife { Who: Drawers.YouAnd { Others: Drawers.TriggeringPlayer } }
            ? TriggerOffer.Player : TriggerOffer.None);

    internal override bool MayBeOptional(EffectDef effect) => Matches(effect) && effect is EffectDef.GainLife { Who: null or Drawers.You };
    internal override string OptionalWords(string words) => words["you ".Length..];

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        TargetSlot(effect) is not null ? targets is [var target] && LoseLifeEffectFamily.IsPlayer(target) : base.Takes(effect, targets);
    internal override int? TargetSlot(EffectDef effect) =>
        effect is EffectDef.GainLife { Who: Drawers.Target target } ? target.Slot : null;

    internal override EffectDef? ReadExposed(Phrase phrase, Grammar.Session session)
    {
        var words = SliceInfo.Lower(phrase.Text);
        if (words.EndsWith(AnnouncedLife, StringComparison.Ordinal)
            && GainLifeEffectFamily.Players.Read(words.AsSpan(0, words.Length - AnnouncedLife.Length), session.Targets.Count)
                is { Who: Drawers.Target who, Target: { } player } named && named.Offset == words.Length - AnnouncedLife.Length)
        {
            session.DeclareTarget(player);
            return new EffectDef.GainLife(QuantityDef.AnnouncedX, who);
        }
        return GainLifeEffectFamily.ReadFixed(words, session, optional: false);
    }

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (phrase.Text == "you gain life equal to that creature's toughness")
            return session.Read<EffectDef.GainLife>(NodeKind.Effect, phrase);
        if (QuantityDef.TriggeringEventAmount.DamageOf(phrase.EventAmount) is not { } amount)
            return phrase.Text.StartsWith("its controller gains ", StringComparison.Ordinal)
                || phrase.Text.StartsWith("that creature's controller gains ", StringComparison.Ordinal)
                || phrase.Text.StartsWith("defending player gains ", StringComparison.Ordinal)
                || phrase.Text.StartsWith("that player gains ", StringComparison.Ordinal)
                ? GainLifeEffectFamily.ReadFixed(phrase.Text, session, optional: false, eventPlayer: true)
                : null;
        return phrase.Text switch
        {
            Both when QuantityDef.TriggeringEventAmount.IsCombatDamage(amount) =>
                new EffectDef.GainLife(amount, new Drawers.YouAnd(new Drawers.TriggeringPlayer())),
            Opponents => new EffectDef.GainLife(amount, new Drawers.Each(DamagedPlayers.Opponents)),
            "you gain that much life" => session.Read<EffectDef.GainLife>(NodeKind.Effect, phrase),
            _ when GainsDamage(phrase.Text, session) is { } who => new EffectDef.GainLife(amount, who),
            _ => null,
        };
    }

    private static Drawers? GainsDamage(string words, Grammar.Session session) =>
        GainLifeEffectFamily.Players.Read(words, session.Targets.Count) is { } named
            && named.Who is Drawers.ObjectController or Drawers.TriggeringPlayer
            && words.AsSpan(named.Offset).SequenceEqual("that much life") ? named.Who : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.GainLife { Who: Drawers.YouAnd { Others: Drawers.TriggeringPlayer },
            Amount: var paired } && QuantityDef.TriggeringEventAmount.IsCombatDamage(paired) ? Both :
        effect is EffectDef.GainLife { Who: Drawers.Each { Group: DamagedPlayers.Opponents }, Amount: var amount }
            && QuantityDef.TriggeringEventAmount.IsDamage(amount) ? Opponents :
        effect is EffectDef.GainLife { Amount: QuantityDef.TriggeringCreatureToughness } ? renderer.Render(NodeKind.Effect, effect) :
        GainsAnnouncedX(effect)
            ? GainLifeEffectFamily.Players.Render(((EffectDef.GainLife)effect).Who!, renderer) + AnnouncedLife :
        MatchesExposed(effect)
            ? GainLifeEffectFamily.RenderFixed((EffectDef.GainLife)effect, renderer) : null;
}

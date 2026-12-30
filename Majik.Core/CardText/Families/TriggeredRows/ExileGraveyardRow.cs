using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"exile [up to one] target card from a graveyard", "exile all graveyards", "exile each opponent's graveyard"
/// and "target player exiles a card from their graveyard" (CR 404.2, 608.2b, 608.2d, 701.13a). One reader for the words
/// of a spell, an ability, a mode and a trigger, as a whole instruction or a step.</summary>
internal sealed class ExileGraveyardRow : TriggerInstructionRow
{
    internal const string Key = "exile-graveyard";

    private const string Exile = "exile ";
    private const string AllGraveyards = "exile all graveyards";
    private const string AllGraveyardCards = "exile all cards from all graveyards";
    private const string PlayerGraveyard = "exile target player's graveyard";
    private const string OpponentGraveyard = "exile target opponent's graveyard";
    private const string SeveralGraveyards = "exile any number of target players' graveyards";
    private const string OpposingGraveyards = "exile each opponent's graveyard";
    private const string Chooses = " exiles a card from their graveyard";

    internal override string Id => Key;

    internal override InstructionExposure Exposure { get; } = new(typeof(EffectDef.ExileFromGraveyards),
        InstructionHost.Trigger | InstructionHost.Activation | InstructionHost.Spell,
        [Exile, "target player" + Chooses, "target opponent" + Chooses], RequiredText: "graveyard");

    internal override InstructionHost JoinedHosts =>
        InstructionHost.Spell | InstructionHost.Trigger | InstructionHost.Activation;

    internal override IReadOnlyList<string> JoinedWords { get; } =
        [Exile];

    internal override bool Records(EffectDef effect) => effect is EffectDef.ExileFromGraveyards;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.ExileFromGraveyards { Then: null };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? ReadJoined(Phrase phrase, IGrammar grammar, InstructionHost host) =>
        grammar is Grammar.Session session ? Read(phrase, session, host == InstructionHost.Trigger) : null;

    internal override bool MayBeOptional(EffectDef effect) =>
        effect is EffectDef.ExileFromGraveyards { What: GraveyardCards.Target };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.ExileFromGraveyards { What: var what, Then: null } && what switch
        {
            GraveyardCards.Target => targets is [var card] && IsGraveyardCard(card),
            GraveyardCards.TargetPlayers => targets is [var players] && WholeGraveyardWords(players) is not null,
            GraveyardCards.ChosenBy => targets is [var player] && (player == TargetSpec.Player() || player == TargetSpec.Opponent()),
            _ => targets.Count == 0,
        };

    private static bool IsGraveyardCard(TargetSpec spec) =>
        spec.Filter is ZoneSelector { IsGraveyard: true } && GraveyardTargetPhrase.PrintForExile(spec) == spec.Description;

    internal override bool AcceptsHost(EffectDef effect, InstructionHost host, IReadOnlyList<TargetSpec> targets) =>
        (host == InstructionHost.Trigger || targets is not [{ Filter: ZoneSelector { UsesGraveyardEventPlayer: true } }])
        && (host != InstructionHost.Spell || effect is EffectDef.ExileFromGraveyards { What: not GraveyardCards.ChosenBy });

    private static string? WholeGraveyardWords(TargetSpec spec) =>
        spec == TargetSpec.Player() ? PlayerGraveyard :
        spec == TargetSpec.Opponent() ? OpponentGraveyard :
        spec == TargetSpec.AnyNumberOfPlayers ? SeveralGraveyards : null;

    internal override int? TargetSlot(EffectDef effect) => effect is EffectDef.ExileFromGraveyards { What: var what, Then: null }
        ? what switch
        {
            GraveyardCards.Target card => card.Slot,
            GraveyardCards.TargetPlayers players => players.Slot,
            GraveyardCards.ChosenBy player => player.PlayerSlot,
            _ => null,
        }
        : null;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => Read(phrase, session, hasEvent: true);

    private static EffectDef? Read(Phrase phrase, Grammar.Session session, bool hasEvent)
    {
        // Every step of every joined line is asked here: turn the others down before a string is built.
        if (!phrase.Text.Contains("graveyard", StringComparison.Ordinal)) return null;
        var words = SliceInfo.Lower(phrase.Text);
        if (words == AllGraveyards || words == AllGraveyardCards)
            return new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(DamagedPlayers.Each, words == AllGraveyardCards));
        var whole = words switch
        {
            PlayerGraveyard => TargetSpec.Player(),
            OpponentGraveyard => TargetSpec.Opponent(),
            SeveralGraveyards => TargetSpec.AnyNumberOfPlayers,
            _ => null,
        };
        if (whole is not null)
            return new EffectDef.ExileFromGraveyards(new GraveyardCards.TargetPlayers(session.DeclareTarget(whole)));
        if (words == OpposingGraveyards)
            return new EffectDef.ExileFromGraveyards(new GraveyardCards.AllOf(DamagedPlayers.Opponents));
        if (words.EndsWith(Chooses, StringComparison.Ordinal))
        {
            var player = words[..^Chooses.Length] switch
            {
                "target player" => TargetSpec.Player(),
                "target opponent" => TargetSpec.Opponent(),
                _ => null,
            };
            return player is null ? null
                : new EffectDef.ExileFromGraveyards(new GraveyardCards.ChosenBy(session.DeclareTarget(player)));
        }

        return words.StartsWith(Exile, StringComparison.Ordinal)
            && GraveyardTargetPhrase.ReadForExile(words[Exile.Length..], phrase) is { } card
            && (hasEvent || card.Filter is not ZoneSelector { UsesGraveyardEventPlayer: true })
            ? new EffectDef.ExileFromGraveyards(new GraveyardCards.Target(session.DeclareTarget(card)))
            : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.ExileFromGraveyards { What: var what, Then: null }
            ? what switch
            {
                GraveyardCards.AllOf { Group: DamagedPlayers.Each, ExplicitCards: true } => AllGraveyardCards,
                GraveyardCards.AllOf { Group: DamagedPlayers.Each } => AllGraveyards,
                GraveyardCards.TargetPlayers players => renderer.Target(players.Slot) is { } spec
                    ? WholeGraveyardWords(spec) : null,
                GraveyardCards.AllOf => OpposingGraveyards,
                GraveyardCards.ChosenBy chosen => renderer.Target(chosen.PlayerSlot) is { } player
                    ? player == TargetSpec.Opponent() ? "target opponent" + Chooses : "target player" + Chooses : null,
                GraveyardCards.Target card => renderer.Target(card.Slot) is { } spec && IsGraveyardCard(spec)
                    ? Exile + spec.Description : null,
                _ => null,
            }
            : null;
}

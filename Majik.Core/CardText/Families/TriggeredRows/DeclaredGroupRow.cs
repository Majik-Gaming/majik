using Majik.Core.Definitions;
using static Majik.Core.Definitions.TriggerDef.DeclaredGroupForm;

namespace Majik.Core.CardText.Families;

/// <summary>The group of declared attackers, without an arbitrary singular creature or defender (CR 508.3b–e).</summary>
internal sealed class DeclaredGroupRow : WatchedTriggerEventRow<TriggerDef.DeclaredGroup>
{
    internal override string Id => "declared-attack-group";

    internal override IEnumerable<TriggerDef> Examples => [new TriggerDef.DeclaredGroup(YouAttackPlayer)];

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.AttackDeclaration
        | (((TriggerDef.DeclaredGroup)trigger).NamesPlayer ? TriggerOffer.Player : TriggerOffer.None)
        | (((TriggerDef.DeclaredGroup)trigger).Form is YouAttackPlayer or YourCreaturesAttackPlayer
            ? TriggerOffer.ControllerAttacks : TriggerOffer.None);

    protected override string? SourceIn(TriggerDef.DeclaredGroup trigger, DefinitionSourceWriter writer)
    {
        var filter = trigger.With is { } with ? writer.Filter(with) : "null";
        return filter is null ? null :
            $"new TriggerDef.DeclaredGroup(TriggerDef.DeclaredGroupForm.{trigger.Form}, {filter}, {trigger.AtLeast})";
    }
}

public sealed class DeclaredGroupTriggerFamily : INodeFamily<TriggerDef.DeclaredGroup>
{
    private const string Whenever = "Whenever ";
    private const string OneOrMore = "one or more ";
    private const string AttackPlayer = " attack a player";
    private const string AttackWith = "an opponent attacks ";
    private const string YouWith = "you with ";
    private const string WalkerWith = "a planeswalker you control with ";
    private const string OrMore = " or more creatures";
    private const string Equipped = "equipped creature and at least ";
    private const string Others = " other creature attack";
    private const string YouAttack = "you attack a player";
    private const string PlayerAttacked = "a player is attacked";
    private const string AttackYou = "one or more creatures attack you";

    public string Id => "trigger.declared-group";
    public NodeKind Kind => NodeKind.Trigger;
    public Type NodeType => typeof(TriggerDef.DeclaredGroup);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 508.3b", "CR 508.3d", "CR 508.3e", "CR 508.4", "CR 603.2c");

    public TriggerDef.DeclaredGroup? Read(Phrase phrase, IGrammar grammar)
    {
        var text = phrase.Text.AsSpan();
        if (!text.StartsWith(Whenever, StringComparison.Ordinal)) return null;
        text = text[Whenever.Length..];
        if (text is YouAttack) return new(YouAttackPlayer);
        if (text is PlayerAttacked) return new(PlayerIsAttacked);
        if (text is AttackYou) return new(CreaturesAttackYou);

        if (text.StartsWith(OneOrMore, StringComparison.Ordinal) && text.EndsWith(AttackPlayer, StringComparison.Ordinal)
            && text.Length > OneOrMore.Length + AttackPlayer.Length
            && PermanentPhrase.Read(text[OneOrMore.Length..^AttackPlayer.Length].ToString(), phrase.Card,
                plural: true, atAttack: true) is { Whose: TriggerPlayer.You, Another: false } subject)
            return new(YourCreaturesAttackPlayer, subject.What);

        if (text.StartsWith(AttackWith, StringComparison.Ordinal) && text.EndsWith(OrMore, StringComparison.Ordinal))
        {
            var rest = text[AttackWith.Length..^OrMore.Length];
            if (rest.StartsWith(YouWith, StringComparison.Ordinal)
                && LineText.NumberOf(rest[YouWith.Length..].ToString()) is > 0 and var you)
                return new(OpponentAttacksYou, AtLeast: you);
            if (rest.StartsWith(WalkerWith, StringComparison.Ordinal)
                && LineText.NumberOf(rest[WalkerWith.Length..].ToString()) is > 0 and var walker)
                return new(OpponentAttacksYourPlaneswalker, AtLeast: walker);
        }
        if (text.StartsWith(Equipped, StringComparison.Ordinal) && text.EndsWith(Others, StringComparison.Ordinal)
            && text.Length > Equipped.Length + Others.Length && text[Equipped.Length..^Others.Length] is "one")
            return new(EquippedCreatureAndOthers);
        return null;
    }

    internal static string Body(TriggerDef.DeclaredGroup node) => node.Form switch
    {
        YouAttackPlayer => YouAttack,
        PlayerIsAttacked => PlayerAttacked,
        CreaturesAttackYou => AttackYou,
        YourCreaturesAttackPlayer when node.With is { } with => OneOrMore
            + PermanentPhrase.Print(new(with, TriggerPlayer.You, false), plural: true, atAttack: true) + AttackPlayer,
        OpponentAttacksYou => AttackWith + YouWith + LineText.NumberWord(node.AtLeast) + OrMore,
        OpponentAttacksYourPlaneswalker => AttackWith + WalkerWith + LineText.NumberWord(node.AtLeast) + OrMore,
        EquippedCreatureAndOthers => Equipped + "one" + Others,
        _ => throw new InvalidOperationException($"Unknown declared group: {node}."),
    };

    public string Render(TriggerDef.DeclaredGroup node, IRenderer renderer) => Whenever + Body(node);
}

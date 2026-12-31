using Majik.Core.Definitions;
using static Majik.Core.Definitions.ConditionDef.PreviousTurnFact;

namespace Majik.Core.CardText.Families;

internal sealed class PreviousTurnConditionRow : TriggerConditionRow
{
    internal override string Id => "previous-turn";
    internal override bool Matches(ConditionDef condition) =>
        condition is ConditionDef.PreviousTurn { Fact: OnePlayerCastSpells or AnotherCreatureEntered };
}

public sealed class PreviousTurnConditionFamily : INodeFamily<ConditionDef.PreviousTurn>
{
    private const string Cast = "A player cast ";
    private const string Spells = " or more spells last turn";
    private const string Lose = "You lost life last turn";
    private const string Opponent = "An opponent lost life last turn";
    private const string Creature = "You had another creature enter the battlefield under your control last turn";

    public string Id => "condition.previous-turn";
    public NodeKind Kind => NodeKind.Condition;
    public Type NodeType => typeof(ConditionDef.PreviousTurn);
    public FamilyInfo Info { get; } = TriggerPhrases.Info("CR 500.1", "CR 603.4", "CR 608.2i");

    public ConditionDef.PreviousTurn? Read(Phrase phrase, IGrammar grammar) => phrase.Text switch
    {
        Lose => new(ControllerLostLife),
        Opponent => new(OpponentLostLife),
        Creature => new(AnotherCreatureEntered),
        var words when words.StartsWith(Cast, StringComparison.Ordinal) && words.EndsWith(Spells, StringComparison.Ordinal)
            && LineText.NumberOf(words[Cast.Length..^Spells.Length]) is > 0 and var minimum => new(OnePlayerCastSpells, minimum),
        _ => null,
    };

    public string Render(ConditionDef.PreviousTurn node, IRenderer renderer) => node.Fact switch
    {
        OnePlayerCastSpells => Cast + LineText.NumberWord(node.Minimum) + Spells,
        ControllerLostLife => Lose,
        OpponentLostLife => Opponent,
        AnotherCreatureEntered => Creature,
        _ => throw new ArgumentOutOfRangeException(nameof(node)),
    };
}

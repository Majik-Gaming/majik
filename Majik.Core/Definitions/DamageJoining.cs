namespace Majik.Core.Definitions;

/// <summary>How one damage sentence joins its two amounts: the words before the second number and after it.</summary>
public enum DamageJoining
{
    /// <summary>"... and 1 damage to ...".</summary>
    And,

    /// <summary>"... and an additional 1 damage to ...".</summary>
    AnAdditional,

    /// <summary>"... and 1 additional damage to ...".</summary>
    Additional,
}

using SeaPower;

namespace Pacific2027.Battle;

/// <summary>
/// Who the add-on's rules for fighting on one's own apply to (sure shots, spread shots, not waiting on a fighter that can't shoot, missile pairs, harder dodges, strikers
/// shooting aircraft, four defence fighters up per airfield): every unit in the battle, the enemy's and our AI-run allies' too, or with
/// <see cref="Settings.SameRulesForAll"/> off only the player's own.
/// </summary>
internal static class SameRules
{
    internal static bool For(ObjectBase unit) => unit.IsPlayerObject || Settings.SameRulesForAll.Value;
}

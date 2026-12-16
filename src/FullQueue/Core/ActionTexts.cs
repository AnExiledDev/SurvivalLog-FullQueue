using System.Collections.Generic;

namespace FullQueue.Core;

/// <summary>What the queue bar shows for one action: its icon and its name in the game's language.</summary>
public sealed record ActionText(string Icon, string Name);

/// <summary>
/// The game tables an action's text is read from: the action table and the language's text table, each by address
/// and size, and the language. A reloaded table or a new language gives a different key.
/// </summary>
public readonly record struct TableKey(long Actions, int ActionCount, long Texts, int TextCount, int Language);

/// <summary>
/// What an order's text is read from: its action, the furniture button it came from (0 for none) and the order's name key
/// (empty for none). Two orders for the same action can show different text when they came from different buttons.
/// </summary>
public readonly record struct OrderKey(int ActionId, int FuncId = 0, string NameKey = "");

/// <summary>
/// Each order's text, read from the game once per table and language instead of on every queue update. An action the
/// game could not look up is kept as missing too, so it is not looked up again either.
/// </summary>
public sealed class ActionTexts
{
    private readonly Dictionary<OrderKey, ActionText?> _byOrder = new();
    private TableKey? _key;

    /// <summary>Drops every text when the tables or the language changed.</summary>
    /// <returns>Whether they changed, so the caller holds on to the new tables.</returns>
    public bool Use(TableKey key)
    {
        if (_key == key) return false;

        _byOrder.Clear();
        _key = key;

        return true;
    }

    /// <param name="text">Null for an action the game could not look up.</param>
    /// <returns>Whether the order was read before.</returns>
    public bool TryGet(OrderKey order, out ActionText? text) => _byOrder.TryGetValue(order, out text);

    public void Keep(OrderKey order, ActionText? text) => _byOrder[order] = text;
}

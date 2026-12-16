namespace FullQueue.Core;

/// <summary>
/// What one order shows in the queue bar, the way Reducer_Web_CoreUI1.RA_UpdateActionList picks it for the first five.
/// An order given from a furniture button shows that button's icon when it has one (ResolveActionIcon), otherwise the
/// action's. An order that carries a name key (a hydro pot order, for one) shows that name, otherwise the action's.
/// </summary>
public static class OrderText
{
    /// <param name="action">The action's icon and translated name.</param>
    /// <param name="buttonIcon">The furniture button's icon, null or empty when the order came from none or it has none.</param>
    /// <param name="keyedName">The order's name key, translated; null when the order has no name key.</param>
    public static ActionText Of(ActionText action, string? buttonIcon, string? keyedName) =>
        new(string.IsNullOrEmpty(buttonIcon) ? action.Icon : buttonIcon, keyedName ?? action.Name);
}

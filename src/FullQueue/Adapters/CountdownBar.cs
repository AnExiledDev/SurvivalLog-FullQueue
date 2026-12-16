using System;
using System.Collections.Generic;
using ExiledToolkit.Game;
using ExiledToolkit.Web;
using FullQueue.Core;
using GameCore.HotUpdate;
using GameCore.HotUpdate.Battle.Logic;
using GameCore.HotUpdate.ReduxUI;
using Il2CppInterop.Runtime;
using ActionTable = Il2CppSystem.Collections.Generic.Dictionary<int, GameCore.HotUpdate.Config_Action>;

namespace FullQueue.Adapters;

/// <summary>
/// The queue bar on the countdown screen before the disaster, where the game draws none. ActionManager.SyncActionList
/// rebuilds the player's queue lists on every change and every frame, but passes them on to the bar only once
/// ActionManager.IsUIRefresh is set, which Director_StartGame does when the disaster starts; so in the countdown the
/// queue works but nothing shows it. The hook runs after SyncActionList, and while IsUIRefresh is off and the HUD page
/// (CoreUI1) is shut it writes the player's waiting orders the way the game writes its bar's text and leaves the list
/// for page.js, which draws its own bar on CoreUI0. Once IsUIRefresh is on, the game's bar has the queue and page.js
/// drops its own. A click on an order there comes back as a page message and cancels the order the way the HUD bar's
/// click does (Reducer_Web_CoreUI1.RA_OnCancel). A new game in the countdown (Ac_CoreUI0_Open, sent only by
/// LogicAdapter.OnSendInitialState) empties the bar. The big box carries the HUD's ring and count, worked out as the HUD's
/// reducer does: the task's progress (BTEffectManager.GetProgress) for a long action, or the store count the game sends
/// its HUD (Ac_CoreUI1_QuickStoreProgress) for an order that stores items. Static because Harmony hooks are; the game calls them on its main
/// thread, and the page messages arrive on the web view's thread.
/// </summary>
internal static class CountdownBar
{
    private const string Doing = "showing the queue on the countdown screen, the countdown shows no queue, same as without the mod";

    /// <summary>The ActionSourceType the game marks as automatic in its bar.</summary>
    private const int AutoSource = 1;

    internal static readonly string[] Methods = { nameof(SyncQueue), nameof(TakePending), nameof(CancelClicked), nameof(KeepStoreCount) };

    private static readonly Type[] SyncParameters = { typeof(AgentActionSource) };
    private static readonly Type[] OpenParameters = { typeof(GameMode) };
    private static readonly Type[] StoreCountParameters = { typeof(long), typeof(int), typeof(int) };
    private static readonly StoreCounts Counts = new();
    private static readonly QueueSlot Blank = new QueueSlot.Blank();
    private static readonly CountdownQueue Shown = new();
    private static readonly List<int> ActionIds = new();
    private static readonly List<long> ParentIds = new();
    private static readonly List<int> Sources = new();
    private static readonly List<QueueSlot> Slots = new();
    private static readonly List<int> FuncIds = new();
    private static readonly List<string> NameKeys = new();
    private static PageMailbox? _clicks;
    private static PatchKit? _hooks;

    // The hook runs for every character on every frame, so the few fields it checks first are read straight from memory.
    private static int _uiRefreshAt;
    private static int _agentIdAt;
    private static int _currentParentAt;
    private static int _currentActionAt;
    private static int _currentTaskAt;
    private static int _parentListAt;
    private static int _listSizeAt;
    private static int _listVersionAt;

    private static Il2CppSystem.Type? _hudPage;
    private static long _playerId;
    private static string? _pending;

    /// <summary>The last list sent, sent again with page.js when the web view lost the script.</summary>
    internal static string? LastCall { get; private set; }

    public static bool Apply(PatchKit hooks, Action<string> log)
    {
        _hooks = hooks;

        try
        {
            FindFields();
        }
        catch (Exception ex)
        {
            log("could not find the queue's fields, the countdown screen shows no queue, same as without the mod: " + ex.Message);

            return false;
        }

        if (!hooks.Patch(typeof(CountdownBar), typeof(ActionManager), nameof(ActionManager.SyncActionList), SyncParameters,
                postfix: nameof(SyncQueue),
                done: "hooked ActionManager.SyncActionList: the countdown screen shows the queue",
                consequence: "the countdown screen shows no queue, same as without the mod"))
            return false;

        hooks.Patch(typeof(CountdownBar), typeof(Ac_CoreUI0_Open), nameof(Ac_CoreUI0_Open.SendAction), OpenParameters,
            postfix: nameof(NewCountdown),
            done: "hooked Ac_CoreUI0_Open.SendAction: a new game starts with an empty countdown queue",
            consequence: "a new game can show the last game's countdown queue until its first order");

        hooks.Patch(typeof(CountdownBar), typeof(Ac_CoreUI1_QuickStoreProgress), nameof(Ac_CoreUI1_QuickStoreProgress.SendAction),
            StoreCountParameters, postfix: nameof(KeepStoreCount),
            done: "hooked Ac_CoreUI1_QuickStoreProgress.SendAction: the countdown's big box shows the store count",
            consequence: "the countdown's big box shows no store count");

        // The Toolkit holds the one hook on the page messages and logs whether it went in.
        _clicks = PageInbox.Listen(CountdownPage.CancelPrefix);

        return true;
    }

    /// <summary>The list for page.js that changed since the last frame, if any.</summary>
    internal static bool TakePending(out string call)
    {
        call = _pending ?? "";
        _pending = null;

        return call.Length > 0;
    }

    /// <summary>Cancels every order clicked on the countdown bar since the last frame. Runs on the main thread.</summary>
    internal static void CancelClicked()
    {
        while (_clicks != null && _clicks.TryTake(out var message))
        {
            if (CountdownPage.TryReadCancel(message, out var parentId))
                EventDispatcherTools.NotifyGlobal<long>(EnumNotify_Action.RemoveLeadingRoleAction, parentId);
        }
    }

    /// <summary>Each field is looked up on the class that declares it; a field the game no longer has keeps the hook out.</summary>
    private static void FindFields()
    {
        _uiRefreshAt = OffsetOf(Il2CppClassPointerStore<ActionManager>.NativeClassPtr, "<IsUIRefresh>k__BackingField");
        _agentIdAt = OffsetOf(Il2CppClassPointerStore<AgentActionSource>.NativeClassPtr, "<AgentId>k__BackingField");
        _currentParentAt = OffsetOf(Il2CppClassPointerStore<AgentActionSource>.NativeClassPtr, "<CurrentParent>k__BackingField");
        _currentActionAt = OffsetOf(Il2CppClassPointerStore<AgentActionSource>.NativeClassPtr, "<CurrentAction>k__BackingField");
        _currentTaskAt = OffsetOf(Il2CppClassPointerStore<AgentActionSource>.NativeClassPtr, "<CurrentTaskBt>k__BackingField");
        _parentListAt = OffsetOf(Il2CppClassPointerStore<AgentActionSource>.NativeClassPtr, "<ParentList>k__BackingField");
        _listSizeAt = OffsetOf(Il2CppClassPointerStore<Il2CppSystem.Collections.Generic.List<long>>.NativeClassPtr, "_size");
        _listVersionAt = OffsetOf(Il2CppClassPointerStore<Il2CppSystem.Collections.Generic.List<long>>.NativeClassPtr, "_version");
    }

    private static int OffsetOf(IntPtr declaringClass, string name)
    {
        var field = declaringClass == IntPtr.Zero ? IntPtr.Zero : IL2CPP.GetIl2CppField(declaringClass, name);
        var offset = field == IntPtr.Zero ? 0 : (int)IL2CPP.il2cpp_field_get_offset(field);

        return offset > 0 ? offset : throw new MissingFieldException("queue", name);
    }

    private static unsafe void SyncQueue(ActionManager __instance, AgentActionSource agentActionSource)
    {
        try
        {
            if (__instance == null || agentActionSource == null) return;

            // The disaster has started: the game's bar has the queue.
            if (*((byte*)__instance.Pointer + _uiRefreshAt) != 0)
            {
                if (LastCall != null) Drop();

                return;
            }

            var source = (byte*)agentActionSource.Pointer;

            if (_playerId <= 0) _playerId = GameSingleton.Existing<BattleLogicWorld>()?._AgentManager?.LeadingRoleId ?? 0;
            if (_playerId <= 0 || *(long*)(source + _agentIdAt) != _playerId) return;

            var list = *(byte**)(source + _parentListAt);
            var current = (long)*(IntPtr*)(source + _currentParentAt);
            var action = (long)*(IntPtr*)(source + _currentActionAt);
            var task = *(long*)(source + _currentTaskAt);
            var stamp = list == null
                ? new QueueStamp(0, 0, 0, current, action, task, Counts.Version)
                : new QueueStamp((long)list, *(int*)(list + _listVersionAt), *(int*)(list + _listSizeAt), current, action, task, Counts.Version);

            if (!Shown.HasMoved(stamp)) return;

            ShowQueue(__instance, agentActionSource);
        }
        catch (Exception ex)
        {
            Shown.Forget();
            _hooks?.Fail(Doing, ex);
        }
    }

    private static void ShowQueue(ActionManager manager, AgentActionSource source)
    {
        var ui = GameSingleton.Existing<ReduxUISystem>();

        if (ui == null || ui.IsUIActive(_hudPage ??= Il2CppType.Of<WebUI_CoreUI1>()))
        {
            if (LastCall != null) Drop();

            return;
        }

        Read(source.ActionIdList, source.ParentIdList, source.SourceTypeList);

        var config = GameSingleton.Existing<ConfigManager>();
        var actions = config?._Config_Action_Dict;

        // Not loaded yet: read the queue again at the next sync.
        if (config == null || actions == null)
        {
            Shown.Forget();

            return;
        }

        QueueBarPatch.UseTablesOf(config, actions);

        var adapter = ReadButtons(manager, source, ui);
        var current = CurrentOf(source, config, actions, adapter);

        if (!Shown.Take(ActionIds, ParentIds, Sources, current)) return;

        Slots.Clear();

        for (var i = 0; i < ActionIds.Count; i++)
        {
            var text = QueueBarPatch.TextOf(config, actions, ActionIds[i],
                funcId: i < FuncIds.Count ? FuncIds[i] : 0,
                nameKey: i < NameKeys.Count ? NameKeys[i] : null);

            Slots.Add(text == null
                ? Blank
                : new QueueSlot.Order(text.Icon, text.Name, IsAuto: i < Sources.Count && Sources[i] == AutoSource, ParentId: i < ParentIds.Count ? ParentIds[i] : 0));
        }

        Send(QueueBar.Extend(CountdownPage.EmptyQueue, Slots) ?? CountdownPage.EmptyQueue, QueueBar.CurrentText(current));
    }

    /// <summary>
    /// The furniture button and name key of each order, which pick its icon and name (OrderText). The game works them
    /// out only while its HUD shows the queue (SyncActionList calls NotifyQueueFuncIds only once IsUIRefresh is on), so
    /// the countdown asks for them the same way. The game hands them to LogicAdapter, which keeps them for the HUD's
    /// next update, and they are read from there.
    /// </summary>
    /// <returns>LogicAdapter, for the current order's; null when there is none, and every order then shows its action's text.</returns>
    private static LogicAdapter? ReadButtons(ActionManager manager, AgentActionSource source, ReduxUISystem ui)
    {
        FuncIds.Clear();
        NameKeys.Clear();
        manager.NotifyQueueFuncIds(source);

        var adapter = ui._logicAdapter;
        var funcIds = adapter?._actionFuncIdCache;
        var nameKeys = adapter?._actionNameKeyCache;
        var funcCount = funcIds?.Count ?? 0;
        var nameKeyCount = nameKeys?.Count ?? 0;

        for (var i = 0; i < funcCount; i++) FuncIds.Add(funcIds![i]);
        for (var i = 0; i < nameKeyCount; i++) NameKeys.Add(nameKeys![i] ?? "");

        return adapter;
    }

    /// <summary>
    /// The order being worked on as the HUD's big box shows it (Reducer_Web_CoreUI1.RA_UpdateActionList): its icon and
    /// name (OrderText), a cross only when the action IsStop, blue when automatic, and its ring and count. Null when
    /// there is none or the game cannot look it up, so the box shows empty.
    /// </summary>
    private static CurrentOrder? CurrentOf(AgentActionSource source, ConfigManager config, ActionTable actions, LogicAdapter? adapter)
    {
        var parent = source.CurrentParent;

        if (parent == null || parent.ActionId <= 0) return null;

        var text = QueueBarPatch.TextOf(config, actions, parent.ActionId,
            funcId: adapter?._actionCurrentFuncIdCache ?? 0,
            nameKey: adapter?._actionCurrentNameKeyCache);

        if (text == null) return null;

        var hasAction = actions.TryGetValue(parent.ActionId, out var action) && action != null;
        var isStop = hasAction && action!._IsStop_k__BackingField;
        var progress = ProgressOf(source, parent.ActionId, parent.ListId, hasAction ? action!._During_k__BackingField : 0f);

        return new CurrentOrder(text.Icon, text.Name, isStop, IsAuto: (int)parent.SourceType == AutoSource, parent.ListId, progress);
    }

    /// <summary>
    /// The ring and count as RA_UpdateActionList sets them: the order's store count first, otherwise a ring only for an
    /// action longer than the game's short ones while the action running is the order's own, draining from what the
    /// task has left.
    /// </summary>
    private static OrderProgress ProgressOf(AgentActionSource source, int actionId, long parentId, float during)
    {
        var count = Counts.Of(parentId);

        if (count == null && during <= OrderProgress.ShortestTimed) return OrderProgress.None;

        var running = source.CurrentAction;
        var isActionOfOrder = running != null && running.ActionId == actionId;
        var task = source.CurrentTaskBt;
        var left = 1f;

        if (count == null && isActionOfOrder && task > 0)
            left = GameSingleton.Existing<BattleLogicWorld>()?._BTEffectManager?.GetProgress(task) ?? 1f;

        var seconds = count == null && isActionOfOrder ? Toolset.GetGameTime_Float(during) : 0f;

        return OrderProgress.Of(count, during, isActionOfOrder, left, seconds);
    }

    /// <summary>page.js takes its bar away; the next countdown starts from whatever the game sends then.</summary>
    private static void Drop()
    {
        Shown.Forget();
        Counts.Stop();
        _playerId = 0;
        _pending = CountdownPage.ShowCall(CountdownPage.NoQueue);
        LastCall = null;
    }

    private static void Read(
        Il2CppSystem.Collections.Generic.List<int>? actionIds,
        Il2CppSystem.Collections.Generic.List<long>? parentIds,
        Il2CppSystem.Collections.Generic.List<ActionSourceType>? sources)
    {
        ActionIds.Clear();
        ParentIds.Clear();
        Sources.Clear();

        var count = actionIds?.Count ?? 0;
        var parentCount = parentIds?.Count ?? 0;
        var sourceCount = sources?.Count ?? 0;

        for (var i = 0; i < count; i++) ActionIds.Add(actionIds![i]);
        for (var i = 0; i < parentCount; i++) ParentIds.Add(parentIds![i]);
        for (var i = 0; i < sourceCount; i++) Sources.Add((int)sources![i]);
    }

    private static void NewCountdown()
    {
        try
        {
            Shown.Forget();
            Counts.Clear();
            _playerId = 0;
            Send(CountdownPage.EmptyQueue);
        }
        catch (Exception ex)
        {
            _hooks?.Fail(Doing, ex);
        }
    }

    /// <summary>
    /// Keeps the store count the game sends its HUD, which is shut in the countdown: the order's parent id, the items
    /// put away and all of them (SendAction's ParentId, Placed and Total, taken by position).
    /// </summary>
    private static void KeepStoreCount(long __0, int __1, int __2)
    {
        try
        {
            Counts.Set(__0, __1, __2);
        }
        catch (Exception ex)
        {
            _hooks?.Fail(Doing, ex);
        }
    }

    private static void Send(string queueText, string currentText = "null")
    {
        _pending = LastCall = CountdownPage.ShowCall(queueText, currentText);
    }
}

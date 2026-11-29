using System.Diagnostics;
using System.Reflection;
using ECommons.DalamudServices;
using PromeRotation.Data;
using PromeRotation.Helpers;
using PromeRotation.Managers;
using PromeRotation.Updaters;
using GameActionManager = FFXIVClientStructs.FFXIV.Client.Game.ActionManager;
using GameActionType = FFXIVClientStructs.FFXIV.Client.Game.ActionType;

namespace MilkVio.Common;

internal static class PositionalActionPreview
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type? Router = typeof(ActionUpdater).Assembly.GetType("PromeRotation.Updaters.ActionUpdaterRouter");
    private static readonly PropertyInfo? Mode = Router?.GetProperty("Mode", BindingFlags.Static | BindingFlags.Public);
    private static readonly object? PveMode = Mode?.PropertyType.IsEnum == true
        && Enum.TryParse(Mode.PropertyType, "Pve", out var value) ? value : null;
    private static readonly FieldInfo? Active = Field<IActionCommand>(typeof(ActionUpdater), "_activeCommand", Static);
    private static readonly FieldInfo? Attempt = Field<PAction>(typeof(ActionUpdater), "_lastActionAttempted", Static);
    private static readonly FieldInfo? Verified = Field<uint?>(typeof(ActionUpdater), "_lastVerifiedActionId", Static);
    private static readonly FieldInfo? Timer = Field<Stopwatch>(typeof(ActionUpdater), "_stuckTimer", Static);
    private static readonly FieldInfo? LockTick = Field<long>(typeof(ActionUpdater), "_lastGcdLockTick", Static);
    private static readonly FieldInfo? CastInFlight = Field<bool>(typeof(ActionUpdater), "_gcdCastInFlight", Static);
    private static readonly FieldInfo? Single = Field<PAction>(typeof(SingleActionCommand), "pAction", Instance);
    private static readonly FieldInfo? Executed = Field<bool>(typeof(SingleActionCommand), "_isExecuted", Instance);
    private static readonly FieldInfo? Group = Field<Queue<PAction>>(typeof(ActionGroupCommand), "_actionGroup", Instance);
    private static readonly FieldInfo? Forced = typeof(ActionUpdater).GetField("_forcedCommands", Static);
    private static readonly FieldInfo? ForcedActive = Field<bool>(Forced?.FieldType, "<IsForcedActive>k__BackingField", Instance);
    private static readonly FieldInfo? Suspended = Field<IActionCommand>(Forced?.FieldType, "_suspendedCommand", Instance);
    private static readonly FieldInfo? ForcedQueue = QueueField("_forcedQueue");
    private static readonly FieldInfo?[] OtherQueues =
    [
        QueueField("_highPriorityAlwaysQueue"), QueueField("_normalPriorityAlwaysQueue"),
        QueueField("_highPriorityGcdQueue"), QueueField("_normalPriorityGcdQueue"),
        QueueField("_highPriorityOffGcdQueue"), QueueField("_normalPriorityOffGcdQueue"),
    ];
    private static readonly bool LayoutKnown = Active != null && Attempt != null && Verified != null
        && Timer != null && LockTick != null && CastInFlight != null && Single != null && Executed != null
        && Group != null && ForcedActive != null && Suspended != null && ForcedQueue != null
        && Array.TrueForAll(OtherQueues, field => field != null);

    private static FieldInfo? Field<T>(Type? owner, string name, BindingFlags binding)
    {
        var field = owner?.GetField(name, binding);
        return field?.FieldType == typeof(T) ? field : null;
    }

    private static FieldInfo? QueueField(string name)
        => Field<Queue<IActionCommand>>(typeof(ActionQueueManager), name, Static);

    // 有待执行的命令但无法确定下一次 GCD 时，隐藏提示。
    public static bool TryRead(out PAction? action)
        => TryRead(out action, out _);

    public static bool TryRead(out PAction? action, out bool ambiguous)
    {
        action = null;
        ambiguous = true;
        try
        {
            if (Svc.ClientState.IsPvP || (Router != null && PveMode?.Equals(Mode?.GetValue(null)) != true)) return true;
            if (TryClientQueue(out action))
            {
                ambiguous = action == null;
                return true;
            }
            bool locked = ActionUpdater.HasLockedGcdAction();
            if (!locked && !ActionUpdater.HasActiveCommand() && !ActionQueueManager.HasActionsInQueue())
            {
                ambiguous = false;
                return false;
            }
            if (!LayoutKnown) return true;

            var active = (IActionCommand?)Active!.GetValue(null);
            var attempted = (PAction?)Attempt!.GetValue(null);
            var coordinator = Forced!.GetValue(null);
            bool forcedActive = (bool)ForcedActive!.GetValue(coordinator)!;
            var head = Head(active);
            if (locked && head?.Type != ActionType.Gcd)
            {
                ambiguous = TryCommand(active, false, out _)
                    || (forcedActive && TryCommand((IActionCommand?)Suspended!.GetValue(coordinator), false, out _))
                    || (ActionQueueManager.HasActionsInQueue() && (TryQueue(ForcedQueue!, out _)
                        || Array.Exists(OtherQueues, static queue => TryQueue(queue!, out _))));
                return true;
            }
            bool submitted = AlreadySubmitted(head, attempted, locked);
            bool protectedActive = (locked || attempted != null) && !submitted;
            if (((protectedActive || forcedActive) && TryCommand(active, submitted, out action))
                || TryQueue(ForcedQueue!, out action)
                || (!protectedActive && !forcedActive && TryCommand(active, submitted, out action))
                || (forcedActive && TryCommand((IActionCommand?)Suspended!.GetValue(coordinator), false, out action)))
            {
                ambiguous = action == null;
                return true;
            }

            // 多条队列同时含有 GCD 时，实际执行顺序取决于当前穿插窗口。
            foreach (var queue in OtherQueues)
            {
                if (!TryQueue(queue!, out var queued)) continue;
                if (queued == null || action != null) { action = null; return true; }
                action = queued;
            }
            ambiguous = false;
            return action != null || (locked && !submitted);
        }
        catch (Exception)
        {
            action = null;
            ambiguous = true;
            return true;
        }
    }

    private static unsafe bool TryClientQueue(out PAction? action)
    {
        action = null;
        var manager = GameActionManager.Instance();
        if (manager == null || !manager->ActionQueued || manager->QueuedActionType != GameActionType.Action) return false;
        uint id = manager->QueuedActionId;
        var row = Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Action>().GetRowOrDefault(id);
        if (row == null) return true;
        const byte globalCooldownGroup = 58;
        if (row.Value.CooldownGroup != globalCooldownGroup && row.Value.AdditionalCooldownGroup != globalCooldownGroup) return false;
        uint target = manager->QueuedTargetId.ObjectId;
        if (target != 0 && target != 0xE0000000)
            action = new PAction(id, ActionType.Gcd, ActionTargetType.Target) { NetworkTid = target };
        return true;
    }

    private static PAction? Head(IActionCommand? command)
    {
        if (command?.GetType() == typeof(SingleActionCommand))
            return (bool)Executed!.GetValue(command)! ? null : (PAction?)Single!.GetValue(command);
        if (command?.GetType() == typeof(ActionGroupCommand))
        {
            var group = (Queue<PAction>)Group!.GetValue(command)!;
            return group.TryPeek(out var head) ? head : null;
        }
        return null;
    }

    private static bool AlreadySubmitted(PAction? head, PAction? attempted, bool locked)
    {
        if (head?.Type != ActionType.Gcd || (bool)CastInFlight!.GetValue(null)!) return false;
        double age;
        if (ReferenceEquals(head, attempted))
        {
            var verified = (uint?)Verified!.GetValue(null);
            if (verified == head.ActionId || verified == ActionHelper.GetAdjustedActionId(head.ActionId)) return true;
            var timer = (Stopwatch)Timer!.GetValue(null)!;
            if (!timer.IsRunning) return false;
            age = timer.Elapsed.TotalSeconds;
        }
        else
        {
            if (!locked) return false;
            age = (Environment.TickCount64 - (long)LockTick!.GetValue(null)!) / 1000d;
        }
        float elapsed = ActionHelper.GetGcdElapsed();
        float remaining = ActionHelper.GetGcdTotal() - elapsed;
        return age >= 0 && elapsed >= 0 && elapsed <= age + 0.02
            && remaining > PromeSettings.Instance.Hacks.GcdQueueWindowSeconds;
    }

    private static bool TryCommand(IActionCommand? command, bool skipHead, out PAction? action)
    {
        action = null;
        if (command == null) return false;
        if (command.GetType() == typeof(SingleActionCommand))
        {
            var single = Head(command);
            if (!skipHead && single?.Type == ActionType.Gcd) action = single;
            return action != null;
        }
        if (command.GetType() != typeof(ActionGroupCommand)) return true;
        foreach (var next in (Queue<PAction>)Group!.GetValue(command)!)
        {
            if (skipHead) { skipHead = false; continue; }
            if (next.Type == ActionType.Gcd) { action = next; return true; }
        }
        return false;
    }

    private static bool TryQueue(FieldInfo field, out PAction? action)
    {
        foreach (var command in (Queue<IActionCommand>)field.GetValue(null)!)
            if (TryCommand(command, false, out action)) return true;
        action = null;
        return false;
    }
}

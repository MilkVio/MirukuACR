using Dalamud.Game.ClientState.Objects.Types;
using ECommons.DalamudServices;
using ECommons.ExcelServices;
using ECommons.Logging;
using MilkVio.DPS.Dragoon.DRGData;
using MilkVio.DPS.Monk.MNKData;
using MilkVio.DPS.Ninja.NinjaData;
using MilkVio.DPS.Reaper.ReaperData;
using MilkVio.DPS.Samurai.SAMData;
using MilkVio.DPS.Viper.ViperData;
using PromeRotation.Data;
using PromeRotation.Extensions;
using PromeRotation.Helpers;
using PromeRotation.Resolvers;
using PromeRotation.TargetSelector;

namespace MilkVio.Common;

internal sealed class MeleePositionalIndicator
{
    public const string QtName = "身位绘制";
    private const uint TrueNorth = 1250;
    private const uint TrainingDummy = 541;
    private const uint ExecutionersGibbet = 36970;
    private const uint ExecutionersGallows = 36971;

    private static readonly Dictionary<uint, Positional> Positions = new()
    {
        [MNKSkill.崩拳] = Positional.Flank,
        [MNKSkill.豹袭崩拳] = Positional.Flank,
        [MNKSkill.破碎拳] = Positional.Rear,
        [DRGSkill.龙牙龙爪] = Positional.Flank,
        [DRGSkill.龙尾大回旋] = Positional.Rear,
        [DRGSkill.樱花怒放] = Positional.Rear,
        [DRGSkill.樱花缭乱] = Positional.Rear,
        [NinjaSkill.强甲破点突] = Positional.Flank,
        [NinjaSkill.旋风刃] = Positional.Rear,
        [SAMSkill.花车] = Positional.Flank,
        [SAMSkill.月光] = Positional.Rear,
        [ReaperSkill.绞决] = Positional.Flank,
        [ExecutionersGibbet] = Positional.Flank,
        [ReaperSkill.缢杀] = Positional.Rear,
        [ExecutionersGallows] = Positional.Rear,
        [ViperSkill.侧击獠齿左3绿] = Positional.Flank,
        [ViperSkill.侧裂獠齿右3绿] = Positional.Flank,
        [ViperSkill.侧击獠齿左3红] = Positional.Rear,
        [ViperSkill.侧裂獠齿右3红] = Positional.Rear,
        [ViperSkill.猛袭盘蛇] = Positional.Flank,
        [ViperSkill.急速盘蛇] = Positional.Rear,
    };

    private bool _started;
    private bool _reportedError;
    private PAction? _selection;
    private long _selectionTick;
    private uint _selectionTarget;
    private Func<PAction?>? _readPreview;
    private PAction? _preview;
    private uint _previewTarget;
    private long _nextPreviewTick;
    private float _previewElapsed;
    private float _lastGcdElapsed;
    private bool _castThisGcd;
    private float? _castHintStart;
    private uint _castAction;
    private uint _castTarget;
    private Positional? _confirmedCastHint;

    public void Start(Func<PAction?>? readPreview = null)
    {
        _readPreview = readPreview;
        if (_started) return;
        Svc.PluginInterface.UiBuilder.Draw += Draw;
        _started = true;
        _reportedError = false;
    }

    public void Stop()
    {
        if (_started) Svc.PluginInterface.UiBuilder.Draw -= Draw;
        _started = false;
        _selection = null;
        _readPreview = null;
        _preview = null;
        _nextPreviewTick = 0;
        ResetFillClock();
    }

    public PAction? Observe(PAction? action)
    {
        if (!_started) return action;
        try
        {
            _selectionTarget = action is { NetworkTid: 0, Target: ActionTargetType.Target } ? Core.Target?.EntityId ?? 0 : 0;
            _selectionTick = Environment.TickCount64;
            _selection = action;
        }
        catch (Exception) { _selection = null; }
        return action;
    }

    public void DrawSettings() => PositionalColors.Instance.DrawSettings();

    private void Draw()
    {
        try
        {
            var me = Core.Me;
            if (me == null || me.IsDead || Svc.ClientState.IsPvP || !PromeSettings.Instance.GetQt(QtName))
            {
                ClearPrediction();
                ResetFillClock();
                return;
            }

            if (GameData.IsInCombat() && PromeSettings.Instance.EnableAcr == AcrState.On)
            {
                float total = ActionHelper.GetGcdTotal();
                float elapsed = ActionHelper.GetGcdElapsed();
                if (!float.IsFinite(elapsed) || elapsed < 0 || elapsed + 0.03f < _lastGcdElapsed) ResetFillClock();
                _lastGcdElapsed = elapsed;
                _castThisGcd |= me.IsCasting;
                UpdateCast(me, Core.Target?.EntityId ?? 0);
                if (me.HasStatus(TrueNorth))
                {
                    ClearPrediction();
                    _confirmedCastHint = null;
                }
                else if (TryFindHint(me, total, elapsed, out var target, out var required)
                    && target is not null && IsHostile(me, target)
                    && (target.NameId == TrainingDummy || TargetHelper.HasPositionalRequirement(target)))
                {
                    if (_castAction != 0 && target.EntityId == _castTarget)
                        _confirmedCastHint = required;
                    var current = PositionalDrawing.GetPosition(me.Position - target.Position, target.Rotation);
                    bool free = required == Positional.None;
                    if (!free || current == Positional.Front)
                    {
                        var colors = PositionalColors.Instance.Get(free || current == required);
                        PositionalDrawing.Draw(target, me.Position, required, FillFraction(total, elapsed), colors.Fill, colors.Edge);
                        return;
                    }
                }
                else
                    _confirmedCastHint = null;
            }
            else
            {
                ClearPrediction();
                ResetFillClock();
            }

            if (Core.Target is { } selected && IsHostile(me, selected))
                PositionalDrawing.Draw(selected, me.Position);
        }
        catch (Exception ex)
        {
            _selection = null;
            if (_reportedError) return;
            _reportedError = true;
            PluginLog.Warning($"身位绘制失败：{ex.Message}");
        }
    }

    private void ClearPrediction()
    {
        _selection = null;
        _nextPreviewTick = 0;
    }

    private void ResetFillClock()
    {
        _lastGcdElapsed = 0;
        _castThisGcd = false;
        _castHintStart = null;
        _castAction = 0;
        _castTarget = 0;
        _confirmedCastHint = null;
    }

    private void UpdateCast(IBattleChara me, uint selectedTarget)
    {
        uint cast = me.IsCasting ? me.CastActionId : 0;
        uint target = cast == 0 ? 0 : selectedTarget;
        if (cast == _castAction && target == _castTarget) return;
        ClearPrediction();
        _confirmedCastHint = null;
        _castAction = cast;
        _castTarget = target;
    }

    private float FillFraction(float total, float elapsed)
    {
        if (!_castThisGcd || !float.IsFinite(total) || !float.IsFinite(elapsed) || elapsed < 0 || elapsed >= total)
            return PositionalDrawing.RemainingFraction(total, elapsed);
        _castHintStart ??= elapsed;
        float start = _castHintStart.Value;
        return PositionalDrawing.RemainingFraction(total - start, elapsed - start);
    }

    private static bool IsHostile(IBattleChara me, IBattleChara target) =>
        !target.IsDead && target.IsTargetable && target.EntityId != me.EntityId
        && !target.IsPlayer() && TargetSelectorHelper.IsValidHostileTarget(target);

    private bool TryFindHint(IBattleChara me, float total, float elapsed, out IBattleChara? target, out Positional required)
    {
        target = Core.Target;
        required = default;
        bool queued = PositionalActionPreview.TryRead(out var action, out bool ambiguous);
        if (queued)
            ClearPrediction();
        else if (!me.IsCasting)
            action = ObservedAction(total, elapsed) ?? EarlyPreview(elapsed);

        if (ambiguous) return false;
        uint adjusted = action is { Type: ActionType.Gcd } ? ActionHelper.GetAdjustedActionId(action.ActionId) : 0;
        if (me.IsCasting && (action == null || (_castAction != 0 && (action.ActionId == _castAction || adjusted == _castAction))))
        {
            if (target == null || _confirmedCastHint is not { } held) return false;
            required = held;
            return true;
        }
        if (action == null)
            return !queued && target != null && me.ClassJob.RowId == (uint)Job.RPR && TryReadReaperPlan(me, target, out required);
        if (action.Type != ActionType.Gcd) return false;
        if (!Positions.TryGetValue(adjusted != 0 ? adjusted : action.ActionId, out required)) return false;
        _confirmedCastHint = null;
        target = (action.NetworkTid != 0 ? Svc.Objects.SearchByEntityId(action.NetworkTid)
            : TargetResolver.Resolve(action.Target)) as IBattleChara;
        return target != null;
    }

    private PAction? EarlyPreview(float elapsed)
    {
        if (_readPreview == null || Core.Me is not { IsCasting: false } || Core.Target is not { IsDead: false, IsTargetable: true } target)
            return null;
        long now = Environment.TickCount64;
        if (now >= _nextPreviewTick || _previewTarget != target.EntityId || elapsed < _previewElapsed)
        {
            _preview = _readPreview();
            _previewTarget = target.EntityId;
            _nextPreviewTick = now + 50;
        }
        _previewElapsed = elapsed;
        return _preview;
    }

    private static bool TryReadReaperPlan(IBattleChara me, IBattleChara target, out Positional required)
    {
        required = Positional.None;
        var data = ReaperBattleData.Instance;
        var planner = data.ActivePlanner;
        var state = planner.Current;
        if (data.DmuOpener.Active || planner.RulesDisabled || planner.GcdAction != ReaperSkill.缢杀
            || state.TargetId != target.GameObjectId || state.PlayerId != me.GameObjectId
            || !state.Melee || state.Reavers <= 0 || Environment.TickCount64 - state.Now > 250) return false;
        bool gibbet = me.HasStatus(ReaperBuff.绞决效果提高Buff);
        bool gallows = me.HasStatus(ReaperBuff.缢杀效果提高Buff);
        if (gibbet != gallows) required = gibbet ? Positional.Flank : Positional.Rear;
        else if (!TargetHelper.HasPositionalRequirement(target)) required = Positional.Rear;
        return true;
    }

    private PAction? ObservedAction(float total, float elapsed)
    {
        if (_selection == null) return null;
        double age = (Environment.TickCount64 - _selectionTick) / 1000.0;
        if (!float.IsFinite(total) || total <= 0 || !float.IsFinite(elapsed) || elapsed < 0
            || age > total || (elapsed > 0 && age > elapsed + 0.025)
            || (_selection.NetworkTid == 0 && _selection.Target == ActionTargetType.Target
                && _selectionTarget != Core.Target?.EntityId))
            _selection = null;
        return _selection;
    }
}

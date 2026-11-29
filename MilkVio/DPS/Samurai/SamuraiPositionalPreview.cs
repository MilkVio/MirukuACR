using MilkVio.DPS.Samurai.Level100;
using MilkVio.DPS.Samurai.SAMData;
using MilkVio.DPS.Samurai.Timeline;
using PromeRotation.Data;
using PromeRotation.Extensions;
using PromeRotation.Helpers;
using PromeRotation.Managers;

namespace MilkVio.DPS.Samurai;

internal static class SamuraiPositionalPreview
{
    internal static PAction? Read()
    {
        var player = Core.Me;
        var target = Core.Target;
        if (player == null || player.ClassJob.RowId != 34 || player.IsDead || player.IsCasting
            || SamuraiMeditation.Blocking || target == null || target.IsDead || !target.IsTargetable
            || target.EntityId == player.EntityId || target.DistanceToMe() > GameData.GetCurrentMeleeRange()
            || SamuraiHelper.回返斩浪可用()) return null;

        uint action = Samurai100Helper.Enabled ? ReadPlan(player.EntityId, target.EntityId) : ReadBasicCombo();
        return action is SAMSkill.月光 or SAMSkill.花车 && ActionHelper.IsUnlocked(action)
            ? new PAction(action, ActionType.Gcd, ActionTargetType.Target) { NetworkTid = target.EntityId }
            : null;
    }

    private static uint ReadPlan(uint player, uint target)
    {
        if (!Samurai100Planning.TryReadCurrentGcd(out var state, out var planned)
            || planned is not (SAMSkill.月光 or SAMSkill.花车) || state.Player != player
            || state.Target != target || state.TargetUnavailable || state.Casting
            || state.OgiReturn || state.Moving != MoveManager.IsLocalPlayerMoving
            || state.Combo != Samurai100Helper.GetComboId()
            || state.Position != TargetHelper.GetTargetPositional()) return 0;

        bool mirror = Samurai100Helper.MeikyoStacks > 0;
        if (!mirror && state.Combo != (planned == SAMSkill.月光 ? SAMSkill.阵风 : SAMSkill.士风)) return 0;
        if (SamuraiHelper.Has燕回返())
        {
            bool useReturn = Samurai100Rules.TryTsubameControl(state, out var controlled, out _)
                ? controlled : PromeSettings.Instance.GetQt(SAMQt.立即回返);
            if (useReturn) return 0;
        }
        if (state.GcdLeft < Samurai100Projection.AbilityLock && !ActionQueueManager.HasHighPriorityAction()
            && Samurai100Weave.Emergency(Samurai100Projection.AtNextGcd(state), planned,
                Samurai100Planning.PotionPending, state.GcdLeft > 0) != 0) return 0;
        return planned;
    }

    private static uint ReadBasicCombo()
    {
        var player = Core.Me!;
        var settings = PromeSettings.Instance;
        bool moving = MoveManager.IsLocalPlayerMoving;
        int sen = JobGaugeHelper.SAM.GetSenCount();
        if (SamuraiHelper.Has燕回返() || (!moving && SamuraiHelper.AllowOgi && player.HasStatus(SAMBuff.奥义浪斩预备)))
            return 0;

        bool aoe = settings.GetQt(SAMQt.AOE);
        if (!moving && (sen == 3 || (sen == 2 && aoe && TargetHelper.EnemyInRange(8) >= 3)
            || (sen == 1 && settings.GetQt(SAMQt.彼岸花) && !settings.GetQt(SAMQt.倾泻资源)
                && SamuraiHelper.GetOwnHiganbanaLeftTime() < 3))) return 0;

        if (player.HasStatus(SAMBuff.明镜止水))
            return SamuraiHelper.GetBestMingJingType() switch
            {
                Combo类型.月 => SAMSkill.月光,
                Combo类型.花 => SAMSkill.花车,
                _ => 0
            };
        if (sen == 3 || (aoe && TargetHelper.EnemyIn5m() >= 3)
            || ActionHelper.GetComboLeftTime() <= Samurai100Helper.GcdRemain) return 0;
        uint combo = ActionHelper.GetLastComboID();
        if (combo == SAMSkill.阵风) return SAMSkill.月光;
        return combo == SAMSkill.士风 ? SAMSkill.花车 : 0;
    }
}

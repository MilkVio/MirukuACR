using PromeRotation.Data;
using PromeRotation.Resolvers;
using Dragoon = MilkVio.DPS.Dragoon.Action.Gcd;
using Monk = MilkVio.DPS.Monk.Action.Gcd;
using Ninja = MilkVio.DPS.Ninja.Action.Gcd;
using Viper = MilkVio.DPS.Viper.Action.Gcd;

namespace MilkVio.Common;

internal static class PositionalResolverPreview
{
    private static readonly HashSet<Type> ReadableActions =
    [
        typeof(Dragoon.直刺连Gcd),
        typeof(Monk.基础Gcd), typeof(Monk.震脚Gcd),
        typeof(Ninja.强甲破点突Gcd), typeof(Ninja.旋风刃Gcd),
        typeof(Viper.强碎灵蛇派生Gcd), typeof(Viper.基础连击Gcd),
    ];

    // 这些分支只检查优先级；部分忍术的 GetAction 会将结印加入队列。
    private static readonly HashSet<Type> ReadableChecks =
    [
        typeof(Dragoon.AOEGcd), typeof(Dragoon.连击2Gcd),
        typeof(Monk.斗气弹Gcd), typeof(Monk.必杀技Gcd), typeof(Monk.绝空拳Gcd),
        typeof(Monk.震脚AOEGcd), typeof(Monk.基础AOEGcd),
        typeof(Ninja.天地人Gcd), typeof(Ninja.释放忍术Gcd), typeof(Ninja.残影镰鼬_防溢出Gcd),
        typeof(Ninja.水遁Gcd), typeof(Ninja.劫火遁Gcd), typeof(Ninja.冰晶Gcd), typeof(Ninja.火遁Gcd),
        typeof(Ninja.雷遁Gcd), typeof(Ninja.月影雷兽Gcd), typeof(Ninja.残影镰鼬Gcd), typeof(Ninja.AOEGcd),
        typeof(Viper.祖灵降临派生Gcd), typeof(Viper.祖灵降临Gcd), typeof(Viper.飞蛇之尾Gcd),
        typeof(Viper.强碎灵蛇Gcd),
    ];

    public static PAction? Read(List<IDecisionResolver> resolvers)
    {
        foreach (var resolver in resolvers)
        {
            var type = resolver.GetType();
            bool canReadAction = ReadableActions.Contains(type);
            if (!canReadAction && !ReadableChecks.Contains(type)) return null;
            if (resolver.Check().Success)
                return canReadAction ? resolver.GetAction() : null;
        }
        return null;
    }
}

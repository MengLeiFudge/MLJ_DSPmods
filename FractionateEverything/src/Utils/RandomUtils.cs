using System;
using System.Threading;

namespace FE.Utils;

/// <summary>
/// DSP 风格随机数与随机选择辅助方法。
/// </summary>
public static partial class Utils {
    /// <summary>
    /// 戴森球的随机数发生器。
    /// </summary>
    /// <param name="seed">输入输出随机种子（会在方法内推进）</param>
    /// <returns>[0,1) 区间随机数</returns>
    public static double GetRandDouble(ref uint seed) {
        seed = (uint)((seed % 2147483646U + 1U) * 48271UL % int.MaxValue) - 1U;
        return seed / 2147483646.0;
    }

    public static uint randSeed = (uint)new Random().Next(1, 2147483646);
    private static int threadSeedCounter = Environment.TickCount;
    [ThreadStatic] private static uint threadRandSeed;
    [ThreadStatic] private static bool threadRandSeedInitialized;

    private static double NextThreadRandDouble() {
        if (!threadRandSeedInitialized) {
            uint mixed = unchecked((uint)Interlocked.Add(ref threadSeedCounter, unchecked((int)0x9E3779B9U)) ^ randSeed);
            threadRandSeed = mixed % 2147483645U + 1U;
            threadRandSeedInitialized = true;
        }
        return GetRandDouble(ref threadRandSeed);
    }

    /// <summary>
    /// 获取 [min, max) 区间的随机整数（线程安全）。
    /// </summary>
    /// <param name="min">下界（包含）</param>
    /// <param name="max">上界（不包含）</param>
    public static int GetRandInt(int min, int max) {
        if (min >= max) {
            return min;
        }
        double randomValue = NextThreadRandDouble();
        return (int)(randomValue * (max - min)) + min;
    }

    /// <summary>
    /// 使用线程本地随机种子获取 [0,1) 区间随机数（线程安全）。
    /// </summary>
    public static double GetRandDouble() {
        return NextThreadRandDouble();
    }
}

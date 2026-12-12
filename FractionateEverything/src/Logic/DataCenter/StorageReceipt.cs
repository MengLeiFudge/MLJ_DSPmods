using System;

namespace FE.Logic.DataCenter;

/// <summary>实体入库来源决定容量策略；玩家操作保留实体，自动超额才能折算扩容。</summary>
internal enum StorageSource {
    Manual,
    BasicTower,
    LimitedStation,
    UnlimitedStation,
}

/// <summary>同一批实体及增产点的守恒分配；上游仅扣除入库和折算两部分。</summary>
internal readonly struct StorageReceipt {
    public long Stored { get; }
    public long Converted { get; }
    public long Rejected { get; }
    public long StoredInc { get; }
    public long ConvertedInc { get; }
    public long RejectedInc { get; }
    public long Accepted => Stored + Converted;
    public long AcceptedInc => StoredInc + ConvertedInc;

    public StorageReceipt(long offered, long inc, long stored, long converted) {
        offered = Math.Max(0L, offered);
        inc = Math.Max(0L, inc);
        Stored = stored;
        Converted = converted;
        Rejected = offered - stored - converted;
        if (offered <= 0L || inc <= 0L) {
            StoredInc = 0L;
            ConvertedInc = 0L;
            RejectedInc = 0L;
        } else if (stored == offered) {
            StoredInc = inc;
            ConvertedInc = 0L;
            RejectedInc = 0L;
        } else if (stored == 0L && converted == offered) {
            StoredInc = 0L;
            ConvertedInc = inc;
            RejectedInc = 0L;
        } else if (stored == 0L && converted == 0L) {
            StoredInc = 0L;
            ConvertedInc = 0L;
            RejectedInc = inc;
        } else {
            long accepted = stored + converted;
            StoredInc = ScaleIncFloor(inc, stored, offered);
            long acceptedInc = ScaleIncFloor(inc, accepted, offered);
            ConvertedInc = acceptedInc - StoredInc;
            RejectedInc = inc - acceptedInc;
        }
    }

    private static long ScaleIncFloor(long inc, long part, long total) {
        if (part <= 0L || inc <= 0L || total <= 0L) {
            return 0L;
        }
        if (part >= total) {
            return inc;
        }
        long quotient = inc / total;
        long remainder = inc % total;
        if (total <= int.MaxValue) {
            return quotient * part + (remainder * part) / total;
        }
        if (remainder <= 1_000_000_000_000L && part <= 1_000_000_000_000L) {
            return quotient * part + (long)((decimal)remainder * part / total);
        }
        long scaled = quotient * part + (long)((decimal)remainder / total * part);
        return Math.Min(inc, scaled);
    }
}

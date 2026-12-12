using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FE.Utils;

/// <summary>
/// 标签化存档块读写辅助方法。
/// </summary>
/// <remarks>
/// 每个独立保存的变量、数组、集合或字典使用具名块；标签是持久化身份，不必随代码变量改名。
/// 本工具只负责名称匹配、别名和字节边界，不自动识别载荷类型或推断转换。
/// Import/Export 显式读写实际类型与布局；所属业务负责默认值、校验、迁移及恢复后的状态一致性。
/// </remarks>
public static partial class Utils {
    private const int MaximumSaveBlockCount = 4096;

    /// <summary>一个读取字段及其历史名称；别名只表示同一载荷的改名。</summary>
    public readonly struct SaveField {
        internal readonly string Tag;
        internal readonly Action<BinaryReader> Action;
        internal readonly string[] Aliases;

        internal SaveField(string tag, Action<BinaryReader> action, string[] aliases) {
            Tag = tag;
            Action = action;
            Aliases = aliases;
        }
    }

    /// <summary>声明读取字段；当前名称优先，别名按声明顺序优先，每个字段只执行一次。</summary>
    /// <param name="tag">当前稳定的持久化名称，不要求与代码变量名同步变化。</param>
    /// <param name="action">读取该字段的处理器。</param>
    /// <param name="aliases">含义与载荷相同的历史名称；类型或布局改变时使用新标签，由业务决定转换或跳过旧数据。</param>
    /// <returns>供 ReadBlocks 按名称选择读取器的字段声明。</returns>
    public static SaveField Field(string tag, Action<BinaryReader> action, params string[] aliases) => new(tag, action, aliases);

    /// <summary>
    /// 将一个数据块包装成带 Tag 和长度的格式写入。
    /// </summary>
    /// <param name="w">目标 BinaryWriter</param>
    /// <param name="tag">块标识符</param>
    /// <param name="writeAction">实际写入逻辑</param>
    private static void WriteBlock(this BinaryWriter w, string tag, Action<BinaryWriter> writeAction) =>
        w.WriteBlock(tag, writeAction, static (writer, action) => action(writer));

    /// <summary>
    /// 带状态的块写入；集合逐元素写入时复用同一回调，不产生逐元素闭包。
    /// </summary>
    private static void WriteBlock<TState>(this BinaryWriter w, string tag, TState state,
        Action<BinaryWriter, TState> writeAction) {
        if (w.BaseStream is { CanSeek: true, CanWrite: true } stream) {
            w.Write(tag);
            long lengthPos = stream.Position;
            w.Write(0);
            long startPos = stream.Position;
            writeAction(w, state);
            long endPos = stream.Position;
            long length = endPos - startPos;
            if (length < 0 || length > int.MaxValue) {
                throw new InvalidDataException($"存档块 [{tag}] 写入长度越界：{length}。");
            }
            stream.Position = lengthPos;
            w.Write((int)length);
            stream.Position = endPos;
            return;
        }

        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, Encoding.UTF8, true)) {
            writeAction(bw, state);
        }
        w.Write(tag);
        int payloadLength = (int)ms.Length;
        w.Write(payloadLength);
        // GetBuffer() 暴露内部数组且不复制：此处立即写出，不保留引用，也不返回给调用方。
        w.Write(ms.GetBuffer(), 0, payloadLength);
    }

    /// <summary>
    /// 将多个数据块包装成带 Tag 和长度的格式并依次写入。
    /// </summary>
    /// <remarks>
    /// 每个独立状态各用一个稳定标签；数组或集合整体也需具名，再在其回调内调用 WriteList。
    /// 同级具名块可换序；回调内的原始 Write 序列仍有顺序，可独立增删的字段须继续拆成子块。
    /// </remarks>
    /// <param name="w">目标 BinaryWriter</param>
    /// <param name="writeActions">包含多个块的数组，每个块由块标识符和写入逻辑组成</param>
    public static void WriteBlocks(this BinaryWriter w,
        params (string tag, Action<BinaryWriter> action)[] writeActions) {
        w.Write(writeActions.Length);// 自动写入块的数量
        foreach (var (tag, action) in writeActions) {
            w.WriteBlock(tag, action);
        }
    }

    /// <summary>块头：标签与已校验的载荷长度。</summary>
    private readonly struct SaveBlockHeader {
        internal readonly string Tag;
        internal readonly int Length;

        internal SaveBlockHeader(string tag, int length) {
            Tag = tag;
            Length = length;
        }
    }

    /// <summary>读取块头；可寻址流先按剩余字节校验长度，不按损坏长度分配或越界读取。</summary>
    private static SaveBlockHeader ReadBlockHeader(BinaryReader r) {
        string tag = r.ReadString();
        int length = r.ReadInt32();
        if (length < 0) {
            throw new InvalidDataException($"存档块 [{tag}] 的长度不能为负数：{length}。");
        }
        if (r.BaseStream.CanSeek) {
            long remaining = r.BaseStream.Length - r.BaseStream.Position;
            if (length > remaining) {
                throw new InvalidDataException($"存档块 [{tag}] 声明长度 {length} 超过剩余数据 {remaining}。");
            }
        }
        return new SaveBlockHeader(tag, length);
    }

    /// <summary>跳过不需要的载荷：可寻址流只移动位置，其余流读取等长字节丢弃后继续定位。</summary>
    private static void SkipBlockPayload(BinaryReader r, SaveBlockHeader header) {
        int remaining = header.Length;
        if (remaining == 0) {
            return;
        }
        if (r.BaseStream.CanSeek) {
            r.BaseStream.Seek(remaining, SeekOrigin.Current);
            return;
        }
        byte[] scratch = new byte[Math.Min(remaining, MaximumSkipChunk)];
        while (remaining > 0) {
            int read = r.BaseStream.Read(scratch, 0, Math.Min(scratch.Length, remaining));
            if (read <= 0) {
                throw new EndOfStreamException($"存档块 [{header.Tag}] 跳过时数据不足。");
            }
            remaining -= read;
        }
    }

    /// <summary>打开块载荷：底层缓冲可分段时给出只读分段视图，不做载荷拷贝。</summary>
    private static Stream OpenBlockPayload(BinaryReader r, SaveBlockHeader header) {
        if (r.BaseStream.CanSeek && TryGetPayloadSegment(r.BaseStream, header.Length, out ArraySegment<byte> segment)) {
            // 先越过载荷，内容处理失败也不会移动或重读外层流位置。
            r.BaseStream.Seek(header.Length, SeekOrigin.Current);
            // 只读分段视图：不复制载荷，且保留 TryGetBuffer 供嵌套块继续分段。
            return new MemoryStream(segment.Array, segment.Offset, header.Length, false, true);
        }
        byte[] data = r.ReadBytes(header.Length);
        if (data.Length != header.Length) {
            throw new EndOfStreamException(
                $"存档块 [{header.Tag}] 需要 {header.Length} 字节，实际只读取到 {data.Length} 字节。");
        }
        return new MemoryStream(data, 0, data.Length, false, true);
    }

    /// <summary>取当前流位置起的等长分段；只支持能直接暴露缓冲的流，越界时返回 false。</summary>
    private static bool TryGetPayloadSegment(Stream stream, int length, out ArraySegment<byte> segment) {
        if (stream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> raw)) {
            // MemoryStream.Position 相对创建时的 origin，分段 Offset 已包含 origin。
            long position = ms.Position;
            if (position >= 0 && position + length <= raw.Count) {
                segment = new ArraySegment<byte>(raw.Array, raw.Offset + (int)position, length);
                return true;
            }
        }
        segment = default;
        return false;
    }

    /// <summary>在只读分段载荷内处理一个已选中的块，保留可恢复错误与代码错误的日志区别。</summary>
    /// <remarks>
    /// 载荷自带独立位置（内存缓冲视图或等长副本），内容处理失败不会移动或重读外层流。
    /// 读取器显式使用 UTF8，与非可寻址写入分支的 BinaryWriter 编码一致。
    /// </remarks>
    private static void ReadBlockContent(string tag, Stream payload, Action<BinaryReader> action) {
        try {
            using var br = new BinaryReader(payload, Encoding.UTF8, true);
            action(br);
        } catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException
            or DecoderFallbackException or NotSupportedException) {
            LogWarning($"[Save] 存档块 [{tag}] 未能完整恢复，已跳过剩余内容并继续读取其他块：{ex.Message}");
        } catch (Exception ex) {
            LogError($"Failed to handle block [{tag}]: {ex.Message}\n{ex.StackTrace}");
        }
    }

    /// <summary>读取无别名的字段声明；未知块跳过，处理顺序由当前声明确定。</summary>
    public static void ReadBlocks(this BinaryReader r, params (string tag, Action<BinaryReader> action)[] readActions) {
        SaveField[] fields = new SaveField[readActions.Length];
        for (int i = 0; i < readActions.Length; i++) {
            fields[i] = new SaveField(readActions[i].tag, readActions[i].action, null);
        }
        ReadFields(r, fields);
    }

    /// <summary>读取带历史别名的字段声明；与已有二元组入口共用同一选择规则。</summary>
    public static void ReadBlocks(this BinaryReader r, SaveField first, params SaveField[] remaining) {
        if (remaining == null || remaining.Length == 0) {
            ReadFields(r, new[] { first });
            return;
        }
        SaveField[] fields = new SaveField[remaining.Length + 1];
        fields[0] = first;
        Array.Copy(remaining, 0, fields, 1, remaining.Length);
        ReadFields(r, fields);
    }

    /// <summary>收集同名字段的最佳匹配后再处理，确保文件顺序不会改变新旧名称的优先级。</summary>
    private static void ReadFields(BinaryReader r, SaveField[] fields) {
        // 少量无别名字段（绝大多数业务块）走线性扫描，不分配名称字典与 ranks 数组。
        if (fields.Length <= LinearScanFieldLimit && !HasAliases(fields)) {
            ReadFieldsLinear(r, fields);
            return;
        }
        ReadFieldsByNames(r, fields);
    }

    /// <summary>是否声明了历史名称别名。</summary>
    private static bool HasAliases(SaveField[] fields) {
        for (int i = 0; i < fields.Length; i++) {
            if (fields[i].Aliases != null && fields[i].Aliases.Length > 0) { return true; }
        }
        return false;
    }

    /// <summary>无别名的小字段集：线性查找标签，同一字段只取首次出现的块。</summary>
    private static void ReadFieldsLinear(BinaryReader r, SaveField[] fields) {
        for (int i = 0; i < fields.Length; i++) {
            if (fields[i].Action == null) { throw new ArgumentException("存档字段读取器不能为空。"); }
            if (string.IsNullOrEmpty(fields[i].Tag)) { throw new ArgumentException("存档字段名称不能为空。"); }
            for (int j = i + 1; j < fields.Length; j++) {
                if (string.Equals(fields[i].Tag, fields[j].Tag, StringComparison.Ordinal)) {
                    throw new ArgumentException($"存档字段名称或别名重复：{fields[j].Tag}。");
                }
            }
        }
        Stream[] payloads = new Stream[fields.Length];
        try {
            int count = r.ReadInt32();
            if (count < 0 || count > MaximumSaveBlockCount) {
                throw new InvalidDataException($"存档块数量无效：{count}。");
            }
            for (int i = 0; i < count; i++) {
                SaveBlockHeader header = ReadBlockHeader(r);
                int index = IndexOfField(fields, header.Tag);
                if (index < 0) {
                    LogWarning($"[Save] 跳过未知存档块 [{header.Tag}]。");
                    SkipBlockPayload(r, header);
                    continue;
                }
                if (payloads[index] != null) {
                    // 同一字段只取值一次，重复块按标签跳过。
                    SkipBlockPayload(r, header);
                    continue;
                }
                payloads[index] = OpenBlockPayload(r, header);
            }
        } catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException
            or DecoderFallbackException) {
            LogWarning($"[Save] 当前存档块列表未能完整读取，保留已恢复的数据：{ex.Message}");
        }
        for (int i = 0; i < fields.Length; i++) {
            Stream payload = payloads[i];
            if (payload == null) {
                continue;
            }
            using (payload) {
                ReadBlockContent(fields[i].Tag, payload, fields[i].Action);
            }
        }
    }

    /// <summary>线性按标签找字段下标；没有匹配时返回 -1。</summary>
    private static int IndexOfField(SaveField[] fields, string tag) {
        for (int i = 0; i < fields.Length; i++) {
            if (string.Equals(fields[i].Tag, tag, StringComparison.Ordinal)) { return i; }
        }
        return -1;
    }

    /// <summary>收集同名字段的最佳匹配后再处理，确保文件顺序不会改变新旧名称的优先级。</summary>
    private static void ReadFieldsByNames(BinaryReader r, SaveField[] fields) {
        var names = new Dictionary<string, (int Index, int Rank)>(StringComparer.Ordinal);
        for (int i = 0; i < fields.Length; i++) {
            if (fields[i].Action == null) { throw new ArgumentException("存档字段读取器不能为空。"); }
            string[] aliases = fields[i].Aliases;
            int aliasCount = aliases?.Length ?? 0;
            for (int rank = 0; rank <= aliasCount; rank++) {
                string tag = rank == 0 ? fields[i].Tag : aliases[rank - 1];
                if (string.IsNullOrEmpty(tag)) { throw new ArgumentException("存档字段名称不能为空。"); }
                if (names.TryGetValue(tag, out var previous)) {
                    if (previous.Index != i) { throw new ArgumentException($"存档字段名称或别名重复：{tag}。"); }
                    continue;
                }
                names.Add(tag, (i, rank));
            }
        }
        Stream[] payloads = new Stream[fields.Length];
        int[] ranks = new int[fields.Length];
        for (int i = 0; i < ranks.Length; i++) {
            ranks[i] = int.MaxValue;
        }
        try {
            int count = r.ReadInt32();
            if (count < 0 || count > MaximumSaveBlockCount) {
                throw new InvalidDataException($"存档块数量无效：{count}。");
            }
            for (int i = 0; i < count; i++) {
                SaveBlockHeader header = ReadBlockHeader(r);
                if (!names.TryGetValue(header.Tag, out var field)) {
                    LogWarning($"[Save] 跳过未知存档块 [{header.Tag}]。");
                    SkipBlockPayload(r, header);
                    continue;
                }
                if (field.Rank >= ranks[field.Index]) {
                    // 已有当前名或更靠前的别名：同一字段只取值一次，其余同名字段按标签跳过。
                    SkipBlockPayload(r, header);
                    continue;
                }
                payloads[field.Index]?.Dispose();
                payloads[field.Index] = OpenBlockPayload(r, header);
                ranks[field.Index] = field.Rank;
            }
        } catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException
            or DecoderFallbackException) {
            LogWarning($"[Save] 当前存档块列表未能完整读取，保留已恢复的数据：{ex.Message}");
        }
        for (int i = 0; i < fields.Length; i++) {
            Stream payload = payloads[i];
            if (payload == null) {
                continue;
            }
            using (payload) {
                ReadBlockContent(fields[i].Tag, payload, fields[i].Action);
            }
        }
    }

    /// <summary>
    /// 写入集合数量及各元素的独立长度边界；复杂元素内部仍用命名子块保存字段。
    /// </summary>
    /// <remarks>
    /// 调用方在具名业务块内保存集合，本方法的 Item 标签仅表示元素边界，不是业务身份或类型标记。
    /// 字典键或数组的稳定身份由元素回调读写，无须给每个元素另造字符串名称。
    /// </remarks>
    /// <typeparam name="T">集合元素类型，由调用方的回调决定其存储结构。</typeparam>
    /// <param name="writer">接收集合数据的写入器。</param>
    /// <param name="items">待写入的集合，不能为 null；空集合只写入数量 0，支持列表和数组。</param>
    /// <param name="writeItem">写入一项完整数据的回调，可继续嵌套命名块或集合。</param>
    public static void WriteList<T>(this BinaryWriter writer, IReadOnlyCollection<T> items,
        Action<BinaryWriter, T> writeItem) {
        if (writer == null) {
            throw new ArgumentNullException(nameof(writer));
        }
        if (items == null) {
            throw new ArgumentNullException(nameof(items));
        }
        if (writeItem == null) {
            throw new ArgumentNullException(nameof(writeItem));
        }

        writer.Write(items.Count);
        foreach (T item in items) {
            writer.WriteBlock("Item", item, writeItem);
        }
    }

    /// <summary>
    /// 根据存储的元素数量逐项读取并返回新列表，不按存档数量预分配容量。
    /// </summary>
    /// <typeparam name="T">回调创建的集合元素类型。</typeparam>
    /// <param name="reader">位于集合数量之前的读取器。</param>
    /// <param name="readItem">完整读取一项并返回其值的回调，可继续读取嵌套块或集合。</param>
    /// <param name="maximumCount">所属业务允许的最大元素数。</param>
    /// <returns>按存档顺序恢复的有效元素；无法读取的元素跳过。</returns>
    public static List<T> ReadList<T>(this BinaryReader reader, Func<BinaryReader, T> readItem, int maximumCount = 1000000) {
        if (readItem == null) {
            throw new ArgumentNullException(nameof(readItem));
        }

        List<T> items = [];
        reader.ReadList(r => {
            items.Add(readItem(r));
        }, maximumCount);
        return items;
    }

    /// <summary>
    /// 按存档数量读取有长度边界的元素；单项失败不改变下一项的读取位置。
    /// </summary>
    /// <param name="reader">位于集合数量之前的读取器。</param>
    /// <param name="readItem">处理独立元素流；目标已移除时可直接返回，其余字节由元素边界跳过。</param>
    /// <param name="maximumCount">所属业务允许的最大元素数。</param>
    /// <exception cref="InvalidDataException">集合元素数量越界。</exception>
    public static void ReadList(this BinaryReader reader, Action<BinaryReader> readItem, int maximumCount = 1000000) {
        if (reader == null) {
            throw new ArgumentNullException(nameof(reader));
        }
        if (readItem == null) {
            throw new ArgumentNullException(nameof(readItem));
        }

        int count = reader.ReadInt32();
        if (count < 0 || count > maximumCount) {
            throw new InvalidDataException($"集合元素数量越界：{count}，上限为 {maximumCount}。");
        }
        for (int i = 0; i < count; i++) {
            SaveBlockHeader header = ReadBlockHeader(reader);
            if (header.Tag != "Item") {
                SkipBlockPayload(reader, header);
                continue;
            }
            using Stream payload = OpenBlockPayload(reader, header);
            ReadBlockContent("Item", payload, readItem);
        }
    }

    private const int MaximumSkipChunk = 4096;

    private const int LinearScanFieldLimit = 16;
}

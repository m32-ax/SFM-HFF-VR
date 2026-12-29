#nullable enable

using System.Buffers.Binary;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Zero-allocation binary <c>PPtr&lt;*&gt;</c> scanner and raw-asset I/O helper driven directly
///     by Unity <see cref="AssetTypeTemplateField" /> metadata. Avoids building multi-hundred-megabyte
///     <see cref="AssetTypeValueField" /> DOM trees for large assets such as <c>Shader</c> (37 MB -> ~875 MB DOM)
///     and <c>Font</c> (22 MB -> ~2.5 GB DOM).
/// </summary>
internal static class BinaryAssetScanner
{
    internal readonly record struct PPtrHit(int Offset, int FileId, long PathId);

    /// <summary>
    ///     Single source of truth for matching a Unity <c>PPtr&lt;*&gt;</c> template
    ///     (<c>m_FileID: Int32</c> + <c>m_PathID: Int64</c>).
    /// </summary>
    public static bool IsPPtrTemplate(AssetTypeTemplateField field)
    {
        return field.Type.StartsWith("PPtr<", StringComparison.Ordinal) &&
               field.Children.Count == 2 &&
               field.Children[0].Name == "m_FileID" &&
               field.Children[1].Name == "m_PathID" &&
               field.Children[0].ValueType == AssetValueType.Int32 &&
               field.Children[1].ValueType == AssetValueType.Int64;
    }

    public static void VisitPPtrs(AssetTypeValueField field, Action<AssetTypeValueField> onPPtr)
    {
        if (field.TemplateField != null && IsPPtrTemplate(field.TemplateField))
        {
            onPPtr(field);
            return;
        }

        foreach (var child in field.Children)
            VisitPPtrs(child, onPPtr);
    }

    public static void ReadRawAssetInto(AssetsFileInstance srcInst, AssetFileInfo srcInfo, Span<byte> dest)
    {
        var reader = srcInst.file.Reader;
        reader.Position = srcInfo.GetAbsoluteByteOffset(srcInst.file);
        reader.BaseStream.ReadExactly(dest);
    }

    public static byte[] ReadRawAssetBytes(AssetsFileInstance srcInst, AssetFileInfo srcInfo)
    {
        var size = checked((int)srcInfo.ByteSize);
        var buffer = new byte[size];
        ReadRawAssetInto(srcInst, srcInfo, buffer);
        return buffer;
    }

    public static void WritePPtr(Span<byte> data, int offset, int newFileId, long newPathId)
    {
        BinaryPrimitives.WriteInt32LittleEndian(data.Slice(offset, 4), newFileId);
        BinaryPrimitives.WriteInt64LittleEndian(data.Slice(offset + 4, 8), newPathId);
    }

    internal sealed class CompiledTemplate
    {
        public AssetTypeTemplateField Root { get; }
        public bool HasPPtr { get; }
        public bool HasStreaming { get; }
        public bool SupportsBinaryScan { get; }
        private readonly CompiledNode _rootNode;

        private CompiledTemplate(
            AssetTypeTemplateField root,
            CompiledNode rootNode,
            bool hasPPtr,
            bool hasStreaming,
            bool supportsBinaryScan)
        {
            Root = root;
            _rootNode = rootNode;
            HasPPtr = hasPPtr;
            HasStreaming = hasStreaming;
            SupportsBinaryScan = supportsBinaryScan;
        }

        public static CompiledTemplate Compile(AssetTypeTemplateField root)
        {
            var hasPPtr = false;
            var supported = true;
            var hasStreaming = StreamPacker.HasStreamingFields(root);
            var node = CompileNode(root, ref hasPPtr, ref supported);
            // If binary layout is unsupported (e.g. ManagedReferencesRegistry), force DOM PPtr handling.
            if (!supported)
                hasPPtr = true;
            return new CompiledTemplate(root, node, hasPPtr, hasStreaming, supported);
        }

        /// <summary>
        ///     Collects all non-null <c>PPtr&lt;*&gt;</c> slots in <paramref name="data" /> into
        ///     <paramref name="hits" /> without mutating external state. Returns <c>false</c> (with
        ///     <paramref name="hits" /> cleared) if the binary layout does not match the template
        ///     so callers can fall back to DOM side-effect-free.
        /// </summary>
        public bool TryCollectPPtrs(ReadOnlySpan<byte> data, List<PPtrHit> hits)
        {
            hits.Clear();
            if (!SupportsBinaryScan)
                return false;

            var pos = 0;
            if (!WalkNode(_rootNode, data, ref pos, hits))
            {
                hits.Clear();
                return false;
            }

            if (pos == data.Length || (TryAlign4(ref pos, data.Length) && pos == data.Length))
                return true;

            hits.Clear();
            return false;
        }
    }

    private enum NodeKind : byte
    {
        FixedPrimitive,
        String,
        ByteArray,
        PPtr,
        Array,
        Struct,
    }

    private sealed class CompiledNode
    {
        public NodeKind Kind { get; init; }
        public int FixedSize { get; init; }
        public bool IsAligned { get; init; }
        public bool ContainsPPtr { get; init; }
        public int ElementFixedSkipSize { get; init; }
        public CompiledNode? ElementNode { get; init; }
        public CompiledNode[]? Children { get; init; }
    }

    private static CompiledNode CompileNode(
        AssetTypeTemplateField field,
        ref bool hasPPtr,
        ref bool supported)
    {
        if (field.ValueType == AssetValueType.ManagedReferencesRegistry)
        {
            supported = false;
            return new CompiledNode { Kind = NodeKind.Struct, Children = Array.Empty<CompiledNode>() };
        }

        // Match AssetTypeTemplateField.ReadType: dispatch IsArray first before scalar/struct ValueType.
        if (field.IsArray)
        {
            if (field.Children.Count != 2 ||
                field.Children[0].ValueType is not (AssetValueType.Int32 or AssetValueType.UInt32))
            {
                supported = false;
                return new CompiledNode { Kind = NodeKind.Struct, Children = Array.Empty<CompiledNode>() };
            }

            if (field.ValueType == AssetValueType.ByteArray)
                return new CompiledNode { Kind = NodeKind.ByteArray, IsAligned = field.IsAligned };

            var elemHasPPtr = false;
            var elemNode = CompileNode(field.Children[1], ref elemHasPPtr, ref supported);
            if (elemHasPPtr)
                hasPPtr = true;

            var skipSize = !elemNode.ContainsPPtr && elemNode.FixedSize > 0 && !elemNode.IsAligned
                ? elemNode.FixedSize
                : 0;

            return new CompiledNode
            {
                Kind = NodeKind.Array,
                IsAligned = field.IsAligned,
                ContainsPPtr = elemNode.ContainsPPtr,
                ElementFixedSkipSize = skipSize,
                ElementNode = elemNode
            };
        }

        if (field.ValueType is AssetValueType.ByteArray or AssetValueType.Array)
        {
            supported = false;
            return new CompiledNode { Kind = NodeKind.Struct, Children = Array.Empty<CompiledNode>() };
        }

        if (field.Type.StartsWith("PPtr<", StringComparison.Ordinal))
        {
            hasPPtr = true;
            if (IsPPtrTemplate(field) && !field.Children[0].IsAligned)
            {
                return new CompiledNode
                {
                    Kind = NodeKind.PPtr,
                    FixedSize = 12,
                    IsAligned = field.IsAligned || field.Children[1].IsAligned,
                    ContainsPPtr = true
                };
            }

            supported = false;
            return new CompiledNode { Kind = NodeKind.Struct, Children = Array.Empty<CompiledNode>() };
        }

        switch (field.ValueType)
        {
            case AssetValueType.Bool:
            case AssetValueType.Int8:
            case AssetValueType.UInt8:
                return new CompiledNode { Kind = NodeKind.FixedPrimitive, FixedSize = 1, IsAligned = field.IsAligned };
            case AssetValueType.Int16:
            case AssetValueType.UInt16:
                return new CompiledNode { Kind = NodeKind.FixedPrimitive, FixedSize = 2, IsAligned = field.IsAligned };
            case AssetValueType.Int32:
            case AssetValueType.UInt32:
            case AssetValueType.Float:
                return new CompiledNode { Kind = NodeKind.FixedPrimitive, FixedSize = 4, IsAligned = field.IsAligned };
            case AssetValueType.Int64:
            case AssetValueType.UInt64:
            case AssetValueType.Double:
                return new CompiledNode { Kind = NodeKind.FixedPrimitive, FixedSize = 8, IsAligned = field.IsAligned };
            case AssetValueType.String:
                return new CompiledNode { Kind = NodeKind.String, IsAligned = true };
            default:
            {
                var children = new CompiledNode[field.Children.Count];
                var structContainsPPtr = false;
                var allUnalignedFixed = !field.IsAligned;
                var totalFixed = 0;

                for (var i = 0; i < field.Children.Count; i++)
                {
                    var childHasPPtr = false;
                    var childNode = CompileNode(field.Children[i], ref childHasPPtr, ref supported);
                    children[i] = childNode;
                    if (childHasPPtr)
                        structContainsPPtr = true;

                    if (allUnalignedFixed)
                    {
                        if (childNode.FixedSize > 0 && !childNode.IsAligned)
                            totalFixed += childNode.FixedSize;
                        else
                            allUnalignedFixed = false;
                    }
                }

                if (structContainsPPtr)
                    hasPPtr = true;

                return new CompiledNode
                {
                    Kind = NodeKind.Struct,
                    FixedSize = allUnalignedFixed ? totalFixed : 0,
                    IsAligned = field.IsAligned,
                    ContainsPPtr = structContainsPPtr,
                    Children = children
                };
            }
        }
    }

    private static bool WalkNode(
        CompiledNode node,
        ReadOnlySpan<byte> data,
        ref int pos,
        List<PPtrHit> hits)
    {
        switch (node.Kind)
        {
            case NodeKind.FixedPrimitive:
                if (pos > data.Length - node.FixedSize)
                    return false;
                pos += node.FixedSize;
                return !node.IsAligned || TryAlign4(ref pos, data.Length);

            case NodeKind.String:
            case NodeKind.ByteArray:
                if (pos > data.Length - 4)
                    return false;
                var byteLen = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
                pos += 4;
                if (byteLen < 0 || pos > data.Length - byteLen)
                    return false;
                pos += byteLen;
                return !node.IsAligned || TryAlign4(ref pos, data.Length);

            case NodeKind.PPtr:
                if (pos > data.Length - 12)
                    return false;
                var fileId = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
                var pathId = BinaryPrimitives.ReadInt64LittleEndian(data.Slice(pos + 4, 8));
                if (pathId != 0)
                    hits.Add(new PPtrHit(pos, fileId, pathId));
                pos += 12;
                return !node.IsAligned || TryAlign4(ref pos, data.Length);

            case NodeKind.Array:
                if (pos > data.Length - 4)
                    return false;
                var count = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(pos, 4));
                pos += 4;
                if (count < 0)
                    return false;

                if (node.ElementFixedSkipSize > 0)
                {
                    var totalSkip = (long)count * node.ElementFixedSkipSize;
                    if (totalSkip > data.Length - pos)
                        return false;
                    pos += (int)totalSkip;
                }
                else
                {
                    var elem = node.ElementNode!;
                    for (var i = 0; i < count; i++)
                    {
                        var before = pos;
                        if (!WalkNode(elem, data, ref pos, hits))
                            return false;
                        // Avoid spinning on corrupt/empty-struct array counts; let DOM handle safely.
                        if (i == 0 && count > 1 && pos == before)
                            return false;
                    }
                }

                return !node.IsAligned || TryAlign4(ref pos, data.Length);

            case NodeKind.Struct:
                if (!node.ContainsPPtr && node.FixedSize > 0 && !node.IsAligned)
                {
                    if (pos > data.Length - node.FixedSize)
                        return false;
                    pos += node.FixedSize;
                    return true;
                }

                var children = node.Children!;
                for (var i = 0; i < children.Length; i++)
                {
                    if (!WalkNode(children[i], data, ref pos, hits))
                        return false;
                }
                return !node.IsAligned || TryAlign4(ref pos, data.Length);

            default:
                return false;
        }
    }

    private static bool TryAlign4(ref int pos, int length)
    {
        var rem = pos & 3;
        if (rem == 0)
            return true;
        var pad = 4 - rem;
        if (pad > length - pos)
            return false;
        pos += pad;
        return true;
    }
}

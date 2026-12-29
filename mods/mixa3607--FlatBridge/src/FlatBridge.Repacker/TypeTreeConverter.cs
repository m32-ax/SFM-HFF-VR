#nullable enable

using System.Text;
using AssetsTools.NET;
using AssetsTools.NET.Extra;

namespace Sfm.FlatBridge.Repacker;

/// <summary>
///     Converts <see cref="AssetTypeTemplateField" /> trees (built from <c>classdata.tpk</c> and
///     <c>MonoCecilTempGenerator</c>) into canonical Unity 2017.4 <see cref="TypeTreeType" /> entries
///     so cross-version Unity 2022.3 builds can deserialize standalone Unity 2017.4 assets cleanly.
/// </summary>
internal static class TypeTreeConverter
{
    public static TypeTreeType BuildTypeTreeType(
        int typeId,
        ushort scriptTypeIndex,
        Hash128 scriptIdHash,
        Hash128 typeHash,
        AssetTypeTemplateField rootTemplate)
    {
        var nodes = new List<TypeTreeNode>();
        var stringOffsets = new Dictionary<string, uint>(StringComparer.Ordinal);
        using var strBuf = new MemoryStream();

        uint InternString(string s)
        {
            if (stringOffsets.TryGetValue(s, out var existing))
                return existing;

            var offset = (uint)strBuf.Position;
            var bytes = Encoding.UTF8.GetBytes(s);
            strBuf.Write(bytes, 0, bytes.Length);
            strBuf.WriteByte(0);
            stringOffsets[s] = offset;
            return offset;
        }

        var isMonoBehaviour = typeId == (int)AssetClassID.MonoBehaviour;

        void Emit(AssetTypeTemplateField field, byte level)
        {
            var isArray = field.IsArray || string.Equals(field.Type, "Array", StringComparison.Ordinal);
            var canonicalType = CanonicalizeTypeName(field, isMonoBehaviour);
            var byteSize = GetByteSize(field, canonicalType);
            var metaFlags = field.IsAligned ? 0x4000u : 0u;
            var version = field.Version == 0 ? (ushort)1 : field.Version;

            nodes.Add(new TypeTreeNode
            {
                Version = version,
                Level = level,
                TypeFlags = isArray ? TypeTreeNodeFlags.Array : TypeTreeNodeFlags.None,
                TypeStrOffset = InternString(canonicalType),
                NameStrOffset = InternString(field.Name),
                ByteSize = byteSize,
                Index = (uint)nodes.Count,
                MetaFlags = metaFlags,
                RefTypeHash = 0
            });

            if (field.Children.Count > 0)
            {
                if (level == byte.MaxValue)
                    throw new InvalidDataException($"TypeTree depth exceeded maximum ({byte.MaxValue}) at field '{field.Name}'.");
                var nextLevel = (byte)(level + 1);
                foreach (var child in field.Children)
                    Emit(child, nextLevel);
            }
        }

        Emit(rootTemplate, 0);

        return new TypeTreeType
        {
            TypeId = typeId,
            IsStrippedType = false,
            ScriptTypeIndex = scriptTypeIndex,
            ScriptIdHash = scriptIdHash.data != null ? scriptIdHash : Hash128.NewBlankHash(),
            TypeHash = typeHash.data != null ? typeHash : Hash128.NewBlankHash(),
            TypeBlob = new TypeTreeBlob
            {
                Nodes = nodes,
                StringBufferBytes = strBuf.ToArray()
            },
            TypeDependencies = Array.Empty<int>()
        };
    }

    /// <summary>
    ///     Normalizes C# struct/collection type names emitted by <c>MonoCecilTempGenerator</c>
    ///     into Unity's native C++ TypeTree names expected by <c>SafeBinaryRead</c>.
    /// </summary>
    private static string CanonicalizeTypeName(AssetTypeTemplateField field, bool isMonoBehaviour)
    {
        // List<T> / T[] wrapper nodes: MonoCecilTempGenerator labels them with the element type
        // (e.g. "Vector3", "FloatVariable") instead of Unity's "vector".
        if (isMonoBehaviour &&
            !string.Equals(field.Type, "string", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "map", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "set", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "list", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "deque", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "staticvector", StringComparison.Ordinal) &&
            !string.Equals(field.Type, "TypelessData", StringComparison.Ordinal) &&
            field.Children.Count == 1 &&
            string.Equals(field.Children[0].Name, "Array", StringComparison.Ordinal) &&
            (field.Children[0].IsArray || string.Equals(field.Children[0].Type, "Array", StringComparison.Ordinal)))
        {
            return "vector";
        }

        return field.Type switch
        {
            "Vector2" => "Vector2f",
            "Vector3" => "Vector3f",
            "Vector4" => "Vector4f",
            "Vector2Int" => "int2_storage",
            "Vector3Int" => "int3_storage",
            "Quaternion" => "Quaternionf",
            "Color" => "ColorRGBA",
            "Color32" => "ColorRGBA",
            "Rect" => "Rectf",
            "Bounds" => "AABB",
            "Matrix4x4" => "Matrix4x4f",
            "LayerMask" => "BitField",
            _ => field.Type
        };
    }

    private static int GetByteSize(AssetTypeTemplateField field, string canonicalType)
    {
        if (canonicalType.StartsWith("PPtr<", StringComparison.Ordinal))
            return 12;

        if (canonicalType == "ColorRGBA")
        {
            // Color32 has 1 unsigned int (4 bytes); Color has 4 floats (16 bytes)
            return field.Children.Count == 1 ? 4 : 16;
        }

        return field.ValueType switch
        {
            AssetValueType.Bool => 1,
            AssetValueType.Int8 => 1,
            AssetValueType.UInt8 => 1,
            AssetValueType.Int16 => 2,
            AssetValueType.UInt16 => 2,
            AssetValueType.Int32 => 4,
            AssetValueType.UInt32 => 4,
            AssetValueType.Float => 4,
            AssetValueType.Int64 => 8,
            AssetValueType.UInt64 => 8,
            AssetValueType.Double => 8,
            _ => canonicalType switch
            {
                "bool" or "char" or "SInt8" or "UInt8" => 1,
                "SInt16" or "UInt16" or "short" or "unsigned short" => 2,
                "SInt32" or "UInt32" or "int" or "unsigned int" or "float" or "Type*" or "BitField" => 4,
                "SInt64" or "UInt64" or "double" => 8,
                "Vector2f" or "int2_storage" => 8,
                "Vector3f" or "int3_storage" => 12,
                "Vector4f" or "Quaternionf" or "Rectf" => 16,
                "AABB" => 24,
                "Matrix4x4f" => 64,
                "Hash128" or "GUID" => 16,
                _ => -1
            }
        };
    }
}

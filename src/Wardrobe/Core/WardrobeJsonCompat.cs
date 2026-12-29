using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Newtonsoft.Json.Linq;

namespace Newtonsoft.Json
{
    internal class JsonException : Exception
    {
        public JsonException() { }
        public JsonException(string message) : base(message) { }
        public JsonException(string message, Exception inner) : base(message, inner) { }
    }

    internal enum Formatting
    {
        None = 0,
        Indented = 1
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false)]
    internal sealed class JsonPropertyAttribute : Attribute
    {
        public string PropertyName { get; }
        public JsonPropertyAttribute() { }
        public JsonPropertyAttribute(string propertyName) { PropertyName = propertyName; }
    }

    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false)]
    internal sealed class JsonIgnoreAttribute : Attribute { }

    internal static class JsonConvert
    {
        private static readonly JsonSerializerOptions ReadOpts = BuildOptions(false, forWrite: false);
        private static readonly JsonSerializerOptions WriteNoneOpts = BuildOptions(false, forWrite: true);
        private static readonly JsonSerializerOptions WriteIndentedOpts = BuildOptions(true, forWrite: true);

        private static JsonSerializerOptions BuildOptions(bool indented, bool forWrite)
        {
            var resolver = new DefaultJsonTypeInfoResolver();
            resolver.Modifiers.Add(ti => ApplyJsonPropertyAttributes(ti, forWrite));
            var opts = new JsonSerializerOptions
            {
                IncludeFields = true,
                IgnoreReadOnlyProperties = true,
                PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.AllowNamedFloatingPointLiterals,
                WriteIndented = indented,
                TypeInfoResolver = resolver
            };
            opts.Converters.Add(new JTokenConverter());
            opts.Converters.Add(new JObjectConverter());
            opts.Converters.Add(new JArrayConverter());
            opts.Converters.Add(new FlexibleBoolConverter());
            opts.Converters.Add(new UnityColorConverter());
            opts.Converters.Add(new UnityVector2Converter());
            opts.Converters.Add(new UnityVector3Converter());
            opts.Converters.Add(new UnityVector4Converter());
            return opts;
        }

        private static void ApplyJsonPropertyAttributes(JsonTypeInfo ti, bool forWrite)
        {
            if (ti.Kind != JsonTypeInfoKind.Object) return;
            for (int i = ti.Properties.Count - 1; i >= 0; i--)
            {
                var prop = ti.Properties[i];
                var ign = prop.AttributeProvider?.GetCustomAttributes(typeof(JsonIgnoreAttribute), true);
                if (ign != null && ign.Length > 0)
                {
                    ti.Properties.RemoveAt(i);
                    continue;
                }
                var attrs = prop.AttributeProvider?.GetCustomAttributes(typeof(JsonPropertyAttribute), true);
                bool hasExplicitName = false;
                if (attrs != null && attrs.Length > 0 && attrs[0] is JsonPropertyAttribute jp && !string.IsNullOrEmpty(jp.PropertyName))
                {
                    prop.Name = jp.PropertyName;
                    hasExplicitName = true;
                }
                // Newtonsoft.Json ignores computed getter-only properties on deserialization (e.g. LoungeExitAnchor.ReturnDrydockLocalPos
                // alongside field returnDrydockLocalPos, WingRoomDef.BoundsMin alongside boundsMin) and never serializes Unity math helpers.
                if (prop.Set == null && !hasExplicitName)
                {
                    if (!forWrite || (prop.PropertyType.Namespace != null && prop.PropertyType.Namespace.StartsWith("UnityEngine", StringComparison.Ordinal)))
                    {
                        ti.Properties.RemoveAt(i);
                        continue;
                    }
                }
            }
            // Deduplicate any remaining case-insensitive collisions (keep writable field/property over read-only computed property).
            var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < ti.Properties.Count; )
            {
                var prop = ti.Properties[i];
                if (seen.TryGetValue(prop.Name, out int prevIdx))
                {
                    if (ti.Properties[prevIdx].Set == null && prop.Set != null)
                    {
                        ti.Properties.RemoveAt(prevIdx);
                        seen.Clear();
                        for (int k = 0; k < ti.Properties.Count; k++)
                            if (!seen.ContainsKey(ti.Properties[k].Name)) seen[ti.Properties[k].Name] = k;
                        continue;
                    }
                    ti.Properties.RemoveAt(i);
                    continue;
                }
                seen[prop.Name] = i;
                i++;
            }
        }

        // Native surface DTO only. Keep the shared converters, field mapping, numeric rules and parser.
        // A short read is not EOF. Metadata is an optional hint, never a reason to reread the source.
        internal static T ReadNativeManifest501<T>(string path)
        {
            using System.IO.Stream input = System.IO.File.OpenRead(path);
            return ReadNativeManifestStream501<T>(input);
        }

        internal static T ReadNativeManifestStream501<T>(System.IO.Stream input)
        {
            const int limit = 256 * 1024;
            long hint;
            try { hint = input.CanSeek ? input.Length : -1; }
            catch (Exception e) when (e is NotSupportedException || e is System.IO.IOException ||
                                      e is NotImplementedException || e is InvalidOperationException) { hint = -1; }
            if (hint <= 0 || hint > limit)
                return ReadNativeText501<T>(input);

            byte[] bytes = System.Buffers.ArrayPool<byte>.Shared.Rent(Math.Max(1024, Math.Min(limit, (int)hint + 1)));
            try
            {
                // Reproduce StreamReader's first read, including any split BOM boundaries.
                int count = input.Read(bytes, 0, 1024);
                if (count == 0) return default;
                if (bytes[0] != (byte)'{')
                {
                    using var prefixed = new Prefix501(bytes, count, input);
                    return ReadNativeText501<T>(prefixed);
                }
                while (true)
                {
                    if (count == bytes.Length)
                    {
                        // An exact power of two or a length underestimate. Keep the original
                        // prefix and stream the remainder through the same text decoder.
                        using var rest = new Prefix501(bytes, count, input);
                        return ReadNativeText501<T>(rest);
                    }
                    int n = input.Read(bytes, count, bytes.Length - count);
                    if (n == 0) break;
                    count += n;
                }
                ReadOnlySpan<byte> content = bytes.AsSpan(0, count);
                if (System.Text.Ascii.IsValid(content))
                    return JsonSerializer.Deserialize<T>(content, ReadOpts);
                // Honor BOM detection, replacement fallback and the old whitespace/null rule.
                using var buffered = new System.IO.MemoryStream(bytes, 0, count, false);
                return ReadNativeText501<T>(buffered);
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes, clearArray: true); }
        }

        private static T ReadNativeText501<T>(System.IO.Stream input)
        {
            using var r = new System.IO.StreamReader(input, System.Text.Encoding.UTF8, true, 1024, leaveOpen: true);
            return DeserializeObject<T>(r.ReadToEnd());
        }


        private sealed class Prefix501 : System.IO.Stream
        {
            readonly byte[] bytes;
            readonly int count;
            readonly System.IO.Stream tail;
            int cursor;
            internal Prefix501(byte[] bytes, int count, System.IO.Stream tail)
            {
                this.bytes=bytes; this.count=count; this.tail=tail;
            }
            public override int Read(byte[] dst, int offset, int length)
            {
                if (cursor >= count) return tail.Read(dst, offset, length);
                int n = Math.Min(count-cursor,length);
                Array.Copy(bytes,cursor,dst,offset,n);
                cursor += n;
                return n;
            }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long n, System.IO.SeekOrigin o) => throw new NotSupportedException();
            public override void SetLength(long n) => throw new NotSupportedException();
            public override void Write(byte[] b,int o,int n) => throw new NotSupportedException();
        }

        internal static T DeserializeObject<T>(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return default;
            return JsonSerializer.Deserialize<T>(json, ReadOpts);
        }

        internal static object DeserializeObject(string json, Type type)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            return JsonSerializer.Deserialize(json, type, ReadOpts);
        }

        internal static string SerializeObject(object value, Formatting formatting = Formatting.None)
        {
            var opts = formatting == Formatting.Indented ? WriteIndentedOpts : WriteNoneOpts;
            return value == null ? "null" : JsonSerializer.Serialize(value, value.GetType(), opts);
        }

        internal static void PopulateObject(string json, object target)
        {
            if (target == null || string.IsNullOrWhiteSpace(json)) return;
            var node = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true },
                new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!(node is JsonObject obj)) return;
            var t = target.GetType();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var fields = new Dictionary<string, FieldInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in t.GetFields(flags))
            {
                var jp = f.GetCustomAttribute<JsonPropertyAttribute>();
                string key = !string.IsNullOrEmpty(jp?.PropertyName) ? jp.PropertyName : f.Name;
                if (!fields.ContainsKey(key)) fields[key] = f;
            }
            var props = new Dictionary<string, PropertyInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in t.GetProperties(flags))
            {
                if (!p.CanWrite || p.GetIndexParameters().Length != 0) continue;
                var jp = p.GetCustomAttribute<JsonPropertyAttribute>();
                string key = !string.IsNullOrEmpty(jp?.PropertyName) ? jp.PropertyName : p.Name;
                if (!props.ContainsKey(key)) props[key] = p;
            }
            foreach (var kv in obj)
            {
                if (props.TryGetValue(kv.Key, out var pi))
                {
                    object val = kv.Value == null ? null : JsonSerializer.Deserialize(kv.Value, pi.PropertyType, ReadOpts);
                    pi.SetValue(target, val);
                }
                else if (fields.TryGetValue(kv.Key, out var fi))
                {
                    object val = kv.Value == null ? null : JsonSerializer.Deserialize(kv.Value, fi.FieldType, ReadOpts);
                    fi.SetValue(target, val);
                }
            }
        }

        internal static object DeserializeNode(JsonNode node, Type type) =>
            node == null ? null : JsonSerializer.Deserialize(node, type, ReadOpts);

        internal static JsonNode SerializeToNode(object value) =>
            value == null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), WriteNoneOpts);
    }

    internal sealed class JTokenConverter : JsonConverter<JToken>
    {
        public override JToken Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => JToken.Wrap(JsonNode.Parse(ref reader));
        public override void Write(Utf8JsonWriter writer, JToken value, JsonSerializerOptions options)
        {
            if (value == null || value.Node == null) writer.WriteNullValue();
            else value.Node.WriteTo(writer, options);
        }
    }

    internal sealed class JObjectConverter : JsonConverter<JObject>
    {
        public override JObject Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => JsonNode.Parse(ref reader) is JsonObject o ? new JObject(o) : null;
        public override void Write(Utf8JsonWriter writer, JObject value, JsonSerializerOptions options)
        {
            if (value == null || value.Node == null) writer.WriteNullValue();
            else value.Node.WriteTo(writer, options);
        }
    }

    internal sealed class JArrayConverter : JsonConverter<JArray>
    {
        public override JArray Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => JsonNode.Parse(ref reader) is JsonArray a ? new JArray(a) : null;
        public override void Write(Utf8JsonWriter writer, JArray value, JsonSerializerOptions options)
        {
            if (value == null || value.Node == null) writer.WriteNullValue();
            else value.Node.WriteTo(writer, options);
        }
    }

    internal sealed class FlexibleBoolConverter : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.True: return true;
                case JsonTokenType.False: return false;
                case JsonTokenType.Number:
                    if (reader.TryGetInt64(out long l)) return l != 0;
                    return reader.GetDouble() != 0d;
                case JsonTokenType.String:
                    string s = reader.GetString();
                    if (bool.TryParse(s, out bool b)) return b;
                    if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return d != 0d;
                    return false;
                default:
                    throw new System.Text.Json.JsonException($"Cannot convert token {reader.TokenType} to Boolean.");
            }
        }
        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options)
            => writer.WriteBooleanValue(value);
    }

    internal sealed class UnityColorConverter : JsonConverter<UnityEngine.Color>
    {
        public override UnityEngine.Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new System.Text.Json.JsonException("Expected StartObject for UnityEngine.Color.");
            float r = 0f, g = 0f, b = 0f, a = 1f;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string name = reader.GetString();
                reader.Read();
                if (reader.TokenType == JsonTokenType.Number)
                {
                    float v = reader.GetSingle();
                    if (string.Equals(name, "r", StringComparison.OrdinalIgnoreCase)) r = v;
                    else if (string.Equals(name, "g", StringComparison.OrdinalIgnoreCase)) g = v;
                    else if (string.Equals(name, "b", StringComparison.OrdinalIgnoreCase)) b = v;
                    else if (string.Equals(name, "a", StringComparison.OrdinalIgnoreCase)) a = v;
                }
                else reader.Skip();
            }
            return new UnityEngine.Color(r, g, b, a);
        }
        public override void Write(Utf8JsonWriter writer, UnityEngine.Color value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("r", value.r);
            writer.WriteNumber("g", value.g);
            writer.WriteNumber("b", value.b);
            writer.WriteNumber("a", value.a);
            writer.WriteEndObject();
        }
    }

    internal sealed class UnityVector2Converter : JsonConverter<UnityEngine.Vector2>
    {
        public override UnityEngine.Vector2 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new System.Text.Json.JsonException("Expected StartObject for UnityEngine.Vector2.");
            float x = 0f, y = 0f;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string name = reader.GetString();
                reader.Read();
                if (reader.TokenType == JsonTokenType.Number)
                {
                    float v = reader.GetSingle();
                    if (string.Equals(name, "x", StringComparison.OrdinalIgnoreCase)) x = v;
                    else if (string.Equals(name, "y", StringComparison.OrdinalIgnoreCase)) y = v;
                }
                else reader.Skip();
            }
            return new UnityEngine.Vector2(x, y);
        }
        public override void Write(Utf8JsonWriter writer, UnityEngine.Vector2 value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("x", value.x);
            writer.WriteNumber("y", value.y);
            writer.WriteEndObject();
        }
    }

    internal sealed class UnityVector3Converter : JsonConverter<UnityEngine.Vector3>
    {
        public override UnityEngine.Vector3 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new System.Text.Json.JsonException("Expected StartObject for UnityEngine.Vector3.");
            float x = 0f, y = 0f, z = 0f;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string name = reader.GetString();
                reader.Read();
                if (reader.TokenType == JsonTokenType.Number)
                {
                    float v = reader.GetSingle();
                    if (string.Equals(name, "x", StringComparison.OrdinalIgnoreCase)) x = v;
                    else if (string.Equals(name, "y", StringComparison.OrdinalIgnoreCase)) y = v;
                    else if (string.Equals(name, "z", StringComparison.OrdinalIgnoreCase)) z = v;
                }
                else reader.Skip();
            }
            return new UnityEngine.Vector3(x, y, z);
        }
        public override void Write(Utf8JsonWriter writer, UnityEngine.Vector3 value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("x", value.x);
            writer.WriteNumber("y", value.y);
            writer.WriteNumber("z", value.z);
            writer.WriteEndObject();
        }
    }

    internal sealed class UnityVector4Converter : JsonConverter<UnityEngine.Vector4>
    {
        public override UnityEngine.Vector4 Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                throw new System.Text.Json.JsonException("Expected StartObject for UnityEngine.Vector4.");
            float x = 0f, y = 0f, z = 0f, w = 0f;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                if (reader.TokenType != JsonTokenType.PropertyName) continue;
                string name = reader.GetString();
                reader.Read();
                if (reader.TokenType == JsonTokenType.Number)
                {
                    float v = reader.GetSingle();
                    if (string.Equals(name, "x", StringComparison.OrdinalIgnoreCase)) x = v;
                    else if (string.Equals(name, "y", StringComparison.OrdinalIgnoreCase)) y = v;
                    else if (string.Equals(name, "z", StringComparison.OrdinalIgnoreCase)) z = v;
                    else if (string.Equals(name, "w", StringComparison.OrdinalIgnoreCase)) w = v;
                }
                else reader.Skip();
            }
            return new UnityEngine.Vector4(x, y, z, w);
        }
        public override void Write(Utf8JsonWriter writer, UnityEngine.Vector4 value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("x", value.x);
            writer.WriteNumber("y", value.y);
            writer.WriteNumber("z", value.z);
            writer.WriteNumber("w", value.w);
            writer.WriteEndObject();
        }
    }
}

namespace Newtonsoft.Json.Linq
{
    internal enum JTokenType
    {
        None = 0,
        Object = 1,
        Array = 2,
        Integer = 6,
        Float = 7,
        String = 8,
        Boolean = 9,
        Null = 10
    }

    internal class JToken : IEnumerable<JToken>
    {
        internal static readonly JsonNodeOptions NodeOpts = new JsonNodeOptions { PropertyNameCaseInsensitive = false };
        internal static readonly JsonDocumentOptions DocOpts = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        internal JsonNode Node;

        internal JToken(JsonNode node) { Node = node; }

        public static JToken Wrap(JsonNode node)
        {
            if (node == null) return null;
            if (node is JsonObject o) return new JObject(o);
            if (node is JsonArray a) return new JArray(a);
            return new JToken(node);
        }

        public static JToken Parse(string json) => Wrap(JsonNode.Parse(json, NodeOpts, DocOpts));

        public JToken First
        {
            get
            {
                if (Node is JsonArray arr && arr.Count > 0) return Wrap(arr[0]);
                if (Node is JsonObject obj)
                {
                    foreach (var kv in obj) return new JProperty(kv.Key, Wrap(kv.Value));
                }
                return null;
            }
        }

        public JTokenType Type
        {
            get
            {
                if (Node == null) return JTokenType.Null;
                if (Node is JsonObject) return JTokenType.Object;
                if (Node is JsonArray) return JTokenType.Array;
                if (Node is JsonValue v)
                {
                    if (v.TryGetValue<JsonElement>(out var el))
                    {
                        switch (el.ValueKind)
                        {
                            case JsonValueKind.Object: return JTokenType.Object;
                            case JsonValueKind.Array: return JTokenType.Array;
                            case JsonValueKind.String: return JTokenType.String;
                            case JsonValueKind.True:
                            case JsonValueKind.False: return JTokenType.Boolean;
                            case JsonValueKind.Null:
                            case JsonValueKind.Undefined: return JTokenType.Null;
                            case JsonValueKind.Number:
                                return el.TryGetInt64(out _) ? JTokenType.Integer : JTokenType.Float;
                        }
                    }
                    if (v.TryGetValue<bool>(out _)) return JTokenType.Boolean;
                    if (v.TryGetValue<string>(out _)) return JTokenType.String;
                    if (v.TryGetValue<long>(out _) || v.TryGetValue<int>(out _)) return JTokenType.Integer;
                    if (v.TryGetValue<double>(out _) || v.TryGetValue<float>(out _) || v.TryGetValue<decimal>(out _)) return JTokenType.Float;
                }
                return JTokenType.None;
            }
        }

        public virtual JToken this[object key]
        {
            get
            {
                if (key is string s) return this[s];
                if (key is int i) return this[i];
                return null;
            }
            set
            {
                if (key is string s) this[s] = value;
                else if (key is int i) this[i] = value;
            }
        }

        public virtual JToken this[string key]
        {
            get
            {
                if (Node is JsonObject o && o.TryGetPropertyValue(key, out var child))
                    return Wrap(child);
                return null;
            }
            set
            {
                if (Node is JsonObject o)
                    o[key] = value?.Node?.DeepClone();
            }
        }

        public virtual JToken this[int index]
        {
            get
            {
                if (Node is JsonArray a && index >= 0 && index < a.Count)
                    return Wrap(a[index]);
                return null;
            }
            set
            {
                if (Node is JsonArray a && index >= 0 && index < a.Count)
                    a[index] = value?.Node?.DeepClone();
            }
        }

        public bool HasValues => Node is JsonObject o ? o.Count > 0 : Node is JsonArray a && a.Count > 0;

        public JToken DeepClone() => Wrap(Node?.DeepClone());

        public T Value<T>() => ToObject<T>();

        public T Value<T>(object key)
        {
            var tok = this[key];
            if (tok == null) return default;
            return tok.ToObject<T>();
        }

        public T ToObject<T>()
        {
            if (Node == null) return default;
            var target = typeof(T);
            if (target == typeof(JToken)) return (T)(object)this;
            if (target == typeof(JObject)) return (T)(object)(this as JObject);
            if (target == typeof(JArray)) return (T)(object)(this as JArray);
            var underlying = Nullable.GetUnderlyingType(target);
            var core = underlying ?? target;
            if (core == typeof(int))
            {
                if (TryAsLong(this, out var lv)) return (T)(object)(int)lv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(long))
            {
                if (TryAsLong(this, out var lv)) return (T)(object)lv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(short))
            {
                if (TryAsLong(this, out var lv)) return (T)(object)(short)lv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(byte))
            {
                if (TryAsLong(this, out var lv)) return (T)(object)(byte)lv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(float))
            {
                if (TryAsDouble(this, out var dv)) return (T)(object)(float)dv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(double))
            {
                if (TryAsDouble(this, out var dv)) return (T)(object)dv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(bool))
            {
                if (TryAsBool(this, out var bv)) return (T)(object)bv;
                if (underlying != null && Type == JTokenType.Null) return default;
            }
            else if (core == typeof(string))
            {
                return (T)(object)(Type == JTokenType.Null ? null : ToString());
            }
            return (T)JsonConvert.DeserializeNode(Node, typeof(T));
        }

        public string ToString(Formatting formatting)
        {
            if (Node == null) return "";
            return Node.ToJsonString(new JsonSerializerOptions { WriteIndented = formatting == Formatting.Indented });
        }

        public override string ToString()
        {
            if (Node == null) return "";
            if (Node is JsonValue v)
            {
                if (v.TryGetValue<string>(out var s)) return s;
                if (v.TryGetValue<JsonElement>(out var el))
                {
                    if (el.ValueKind == JsonValueKind.String) return el.GetString() ?? "";
                    if (el.ValueKind == JsonValueKind.Null) return "";
                    return el.GetRawText();
                }
                return v.ToString();
            }
            return Node.ToJsonString();
        }

        public IEnumerator<JToken> GetEnumerator()
        {
            if (Node is JsonArray a)
            {
                foreach (var item in a) yield return Wrap(item);
            }
            else if (Node is JsonObject o)
            {
                foreach (var kv in o) yield return new JProperty(kv.Key, Wrap(kv.Value));
            }
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        private static bool TryAsDouble(JToken t, out double d)
        {
            d = 0;
            if (t?.Node == null) return false;
            if (t.Node is JsonValue v)
            {
                if (v.TryGetValue<double>(out d)) return true;
                if (v.TryGetValue<float>(out var f)) { d = f; return true; }
                if (v.TryGetValue<long>(out var l)) { d = l; return true; }
                if (v.TryGetValue<int>(out var i)) { d = i; return true; }
                if (v.TryGetValue<decimal>(out var dec)) { d = (double)dec; return true; }
                if (v.TryGetValue<string>(out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
                if (v.TryGetValue<JsonElement>(out var el))
                {
                    if (el.ValueKind == JsonValueKind.Number && el.TryGetDouble(out d)) return true;
                    if (el.ValueKind == JsonValueKind.String && double.TryParse(el.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return true;
                    if (el.ValueKind == JsonValueKind.True) { d = 1; return true; }
                    if (el.ValueKind == JsonValueKind.False) { d = 0; return true; }
                }
            }
            return false;
        }

        private static bool TryAsLong(JToken t, out long l)
        {
            l = 0;
            if (t?.Node == null) return false;
            if (t.Node is JsonValue v)
            {
                if (v.TryGetValue<long>(out l)) return true;
                if (v.TryGetValue<int>(out var i)) { l = i; return true; }
                if (v.TryGetValue<JsonElement>(out var el))
                {
                    if (el.ValueKind == JsonValueKind.Number)
                    {
                        if (el.TryGetInt64(out l)) return true;
                        if (el.TryGetDouble(out var d)) { l = (long)d; return true; }
                    }
                    if (el.ValueKind == JsonValueKind.String && long.TryParse(el.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return true;
                    if (el.ValueKind == JsonValueKind.True) { l = 1; return true; }
                    if (el.ValueKind == JsonValueKind.False) { l = 0; return true; }
                }
                if (TryAsDouble(t, out var dd)) { l = (long)dd; return true; }
            }
            return false;
        }

        private static bool TryAsBool(JToken t, out bool b)
        {
            b = false;
            if (t?.Node == null) return false;
            if (t.Node is JsonValue v)
            {
                if (v.TryGetValue<bool>(out b)) return true;
                if (v.TryGetValue<JsonElement>(out var el))
                {
                    if (el.ValueKind == JsonValueKind.True) { b = true; return true; }
                    if (el.ValueKind == JsonValueKind.False) { b = false; return true; }
                    if (el.ValueKind == JsonValueKind.Number && el.TryGetInt64(out var l)) { b = l != 0; return true; }
                    if (el.ValueKind == JsonValueKind.String && bool.TryParse(el.GetString(), out b)) return true;
                }
                if (TryAsLong(t, out var lv)) { b = lv != 0; return true; }
            }
            return false;
        }

        public static explicit operator int(JToken t) => TryAsLong(t, out var l) ? (int)l : 0;
        public static explicit operator int?(JToken t) => t == null || t.Type == JTokenType.Null ? (int?)null : (TryAsLong(t, out var l) ? (int)l : (int?)null);
        public static explicit operator long(JToken t) => TryAsLong(t, out var l) ? l : 0L;
        public static explicit operator long?(JToken t) => t == null || t.Type == JTokenType.Null ? (long?)null : (TryAsLong(t, out var l) ? l : (long?)null);
        public static explicit operator float(JToken t) => TryAsDouble(t, out var d) ? (float)d : 0f;
        public static explicit operator float?(JToken t) => t == null || t.Type == JTokenType.Null ? (float?)null : (TryAsDouble(t, out var d) ? (float)d : (float?)null);
        public static explicit operator double(JToken t) => TryAsDouble(t, out var d) ? d : 0d;
        public static explicit operator double?(JToken t) => t == null || t.Type == JTokenType.Null ? (double?)null : (TryAsDouble(t, out var d) ? d : (double?)null);
        public static explicit operator bool(JToken t) => TryAsBool(t, out var b) && b;
        public static explicit operator bool?(JToken t) => t == null || t.Type == JTokenType.Null ? (bool?)null : (TryAsBool(t, out var b) ? b : (bool?)null);
        public static explicit operator string(JToken t) => t == null || t.Type == JTokenType.Null ? null : t.ToString();

        public static implicit operator JToken(int v) => new JToken(JsonValue.Create(v));
        public static implicit operator JToken(float v) => new JToken(JsonValue.Create(v));
        public static implicit operator JToken(double v) => new JToken(JsonValue.Create(v));
        public static implicit operator JToken(bool v) => new JToken(JsonValue.Create(v));
        public static implicit operator JToken(string v) => new JToken(v == null ? null : JsonValue.Create(v));
    }

    internal sealed class JProperty : JToken
    {
        public string Name { get; }
        public JToken Value { get; }
        public JProperty(string name, JToken value) : base(value?.Node) { Name = name; Value = value; }
    }

    internal sealed class JObject : JToken
    {
        private JsonObject Obj => (JsonObject)Node;
        public JObject() : base(new JsonObject()) { }
        internal JObject(JsonObject obj) : base(obj) { }

        public new static JObject Parse(string json)
        {
            var n = JsonNode.Parse(json, NodeOpts, DocOpts);
            return n is JsonObject o ? new JObject(o) : new JObject();
        }

        public int Count => Obj.Count;
        public bool ContainsKey(string propertyName) => Obj.ContainsKey(propertyName);
        public bool Remove(string propertyName) => Obj.Remove(propertyName);
        public bool TryGetValue(string propertyName, out JToken value)
        {
            if (Obj.TryGetPropertyValue(propertyName, out var n))
            {
                value = Wrap(n);
                return true;
            }
            value = null;
            return false;
        }
        public IEnumerable<JProperty> Properties()
        {
            foreach (var kv in Obj) yield return new JProperty(kv.Key, Wrap(kv.Value));
        }
    }

    internal sealed class JArray : JToken
    {
        private JsonArray Arr => (JsonArray)Node;
        public JArray() : base(new JsonArray()) { }
        internal JArray(JsonArray arr) : base(arr) { }

        public new static JArray Parse(string json)
        {
            var n = JsonNode.Parse(json, NodeOpts, DocOpts);
            return n is JsonArray a ? new JArray(a) : new JArray();
        }

        public int Count => Arr.Count;
        public void Add(JToken item) => Arr.Add(item?.Node?.DeepClone());
    }
}

namespace SPT.Common.Http
{
    internal static class RequestHandler
    {
        public static string GetJson(string path) => SPTushonka.Common.Http.RequestHandler.GetJson(path);
        public static System.Threading.Tasks.Task<string> GetJsonAsync(string path) => SPTushonka.Common.Http.RequestHandler.GetJsonAsync(path);
        public static string PostJson(string path, string json) => SPTushonka.Common.Http.RequestHandler.PostJson(path, json);
        public static System.Threading.Tasks.Task<string> PostJsonAsync(string path, string json) => SPTushonka.Common.Http.RequestHandler.PostJsonAsync(path, json);
        public static byte[] GetData(string path) => SPTushonka.Common.Http.RequestHandler.GetData(path);
        public static System.Threading.Tasks.Task<byte[]> GetDataAsync(string path) => SPTushonka.Common.Http.RequestHandler.GetDataAsync(path);
    }
}

namespace SPT.Common.Utils
{
    internal static class Json
    {
        private static System.Reflection.MethodInfo _eftToJsonGeneric;
        private static bool _probed;

        public static string Serialize<T>(T value)
        {
            if (value == null) return "null";
            if (value is Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)
            {
                EnsureProbed();
                if (_eftToJsonGeneric != null)
                {
                    var closed = _eftToJsonGeneric.MakeGenericMethod(typeof(T));
                    return (string)closed.Invoke(null, new object[] { value, null });
                }
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(value);
        }

        private static void EnsureProbed()
        {
            if (_probed) return;
            _probed = true;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                if (!string.Equals(asm.GetName().Name, "Assembly-CSharp", System.StringComparison.Ordinal)) continue;
                var ext = asm.GetType("JsonExtensions", false);
                if (ext == null) break;
                foreach (var m in ext.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static))
                {
                    if (m.Name != "ToJson" || !m.IsGenericMethodDefinition) continue;
                    var ps = m.GetParameters();
                    if (ps.Length == 2 && ps[1].ParameterType.Name.StartsWith("Il2CppReferenceArray", System.StringComparison.Ordinal))
                    {
                        _eftToJsonGeneric = m;
                        return;
                    }
                }
            }
        }
    }
}


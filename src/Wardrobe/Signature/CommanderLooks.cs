using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Look = Gfl2.Destroyer.SignatureBook.Look;

namespace Gfl2.Destroyer
{
    // Separate from the doll wardrobe. All IDs below are local appearance catalog IDs.
    internal sealed class CommanderLooks
    {
        internal sealed class Entry
        {
            public bool enabled;
            public int baseSkin;
            public Look look;

            internal Entry Copy() => new Entry { enabled = enabled, baseSkin = baseSkin, look = look.Copy() };
            internal bool Same(Entry other) => other != null && enabled == other.enabled &&
                baseSkin == other.baseSkin && look.Same(other.look);
        }

        internal sealed class Plan
        {
            public bool enabled;
            public int lastType;
            internal readonly Dictionary<int, Entry> entries = new Dictionary<int, Entry>();
            internal Entry For(int type) => entries.TryGetValue(type, out var entry) ? entry : null;

            internal Plan Copy()
            {
                var copy = new Plan { enabled = enabled, lastType = lastType };
                foreach (var pair in entries) copy.entries.Add(pair.Key, pair.Value.Copy());
                return copy;
            }

            // Navigating between categories does not make the cosmetic plan dirty.
            internal bool Same(Plan other) => other != null && enabled == other.enabled &&
                entries.Count == other.entries.Count && entries.All(p => p.Value.Same(other.For(p.Key)));
        }

        private readonly SignatureBook book;
        private readonly string path;
        private readonly int[] types;
        private readonly Action<string> warn;
        private readonly HashSet<string> warnedFallback = new HashSet<string>(StringComparer.Ordinal);
        private Plan saved;
        private bool preserveBackup;
        internal int[] Types => (int[])types.Clone();
        internal bool Enabled => saved.enabled;
        internal int Revision { get; private set; }

        private void WarnOnce(string key, string message)
        {
            if (warn != null && warnedFallback.Add(key)) warn(message);
        }

        internal CommanderLooks(SignatureBook book, string path, Action<string> warn)
        {
            this.book = book ?? throw new ArgumentNullException(nameof(book));
            this.path = Path.GetFullPath(path);
            this.warn = warn;
            types = book.Types;
            if (types.Length == 0) throw new InvalidDataException("没有可用的指挥官外观类别");
            JObject doc = null;
            if (File.Exists(this.path))
            {
                try { doc = Read(this.path); }
                catch (Exception err) when (err is JsonException || err is InvalidDataException)
                {
                    warn?.Invoke("Cannot decode commander appearances: " + err.Message);
                    if (File.Exists(this.path + ".bak"))
                    {
                        try { doc = Read(this.path + ".bak"); preserveBackup = true; }
                        catch (Exception backup) when (backup is JsonException || backup is InvalidDataException)
                        { warn?.Invoke("Cannot decode commander appearance backup: " + backup.Message); }
                    }
                }
            }

            saved = new Plan { enabled = Flag(doc?["enabled"]), lastType = Number(doc?["lastType"]) };
            if (!types.Contains(saved.lastType)) saved.lastType = types[0];
            var entries = doc?["entries"] as JObject;
            foreach (int type in types)
            {
                var row = entries?[Key(type)] as JObject;
                var data = row?["look"] as JObject;
                var parts = data?["parts"] as JObject;
                var choice = new Look { skin = Number(data?["skin"]) };
                foreach (var slot in book.Slots(type))
                {
                    var id = Number(parts?[Key(slot.slot)]);
                    if (id != 0) choice.Select(slot.slot, id);
                }
                saved.entries.Add(type, new Entry
                {
                    enabled = Flag(row?["enabled"]),
                    baseSkin = Number(row?["baseSkin"]),
                    look = choice
                });
            }
        }

        // Decode each category and decoration independently. Invalid numeric strings,
        // oversized integers and unknown keys cannot discard unrelated categories.
        private static string Key(int value) => value.ToString(CultureInfo.InvariantCulture);
        private static bool Flag(JToken value) => value?.Type == JTokenType.Boolean && (bool)value;
        private static int Number(JToken value) => value?.Type == JTokenType.Integer &&
            int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

        private static JObject Read(string file)
        {
            var doc = JObject.Parse(File.ReadAllText(file));
            if (Number(doc["version"]) != 1 || !(doc["entries"] is JObject))
                throw new InvalidDataException("Unknown commander appearance schema");
            return doc;
        }

        internal Look DefaultLook(int type)
        {
            // If a whole category is missing, keep its catalog label for the UI.
            // The category stays disabled and does not block saving other categories.
            var bases = book.Options(type, null).Where(s => s.weaponId > 0).OrderByDescending(s => s.rank == 4).ToArray();
            var basis = bases.FirstOrDefault(book.Installed) ?? bases.FirstOrDefault();
            if (basis == null) throw new InvalidDataException("未知的指挥官外观类别");
            return new Look { skin = basis.id };
        }

        private bool ValidBase(int type, int id)
        {
            var item = book.Skin(id);
            return item?.type == type && item.weaponId > 0 && book.Installed(item);
        }

        private bool ValidFinish(int type, int id)
        {
            var skin = book.Skin(id);
            return skin?.type == type && book.Installed(skin);
        }

        private Entry Normalize(int type, Entry stored)
        {
            var entry = stored.Copy();
            if (!ValidBase(type, entry.baseSkin))
            {
                if (stored.baseSkin != 0)
                    WarnOnce("cmdr-base:" + type + ":" + stored.baseSkin,
                        $"[SignatureFallback] key=commander:type:{type}:base:{stored.baseSkin} model={book.Skin(stored.baseSkin)?.model ?? "<unknown>"} unavailable; resetting category.");
                entry.baseSkin = DefaultLook(type).skin;
                entry.enabled = false;
            }
            if (!ValidFinish(type, entry.look.skin))
            {
                if (stored.look.skin != 0)
                    WarnOnce("cmdr-skin:" + type + ":" + stored.look.skin,
                        $"[SignatureFallback] key=commander:type:{type}:skin:{stored.look.skin} model={book.Skin(stored.look.skin)?.model ?? "<unknown>"} unavailable; disabling category fallback.");
                entry.look.skin = entry.baseSkin;
                entry.enabled = false;
            }
            foreach (var part in stored.look.parts)
                if (!book.AllowsPart(type, part.Key, part.Value))
                {
                    if (part.Value != 0)
                        WarnOnce("cmdr-part:" + type + ":" + part.Key + ":" + part.Value,
                            $"[SignatureFallback] key=commander:type:{type}:slot:{part.Key}:part:{part.Value} model={book.Part(part.Value)?.model ?? "<unknown>"} invalid or unavailable; dropping part.");
                    entry.look.parts.Remove(part.Key);
                }
            return entry;
        }

        internal Plan Load()
        {
            var result = new Plan { enabled = saved.enabled, lastType = saved.lastType };
            foreach (int type in types) result.entries.Add(type, Normalize(type, saved.For(type)));
            return result;
        }

        // Only committed, enabled looks resolve. Never return editable store state.
        internal bool TryGetActive(int type, out Look look)
        {
            look = null;
            if (!saved.enabled || saved.For(type)?.enabled != true) return false;
            var entry = Normalize(type, saved.For(type));
            if (!entry.enabled) return false;
            look = entry.look;
            return true;
        }

        internal void Save(Plan plan)
        {
            if (plan == null || !types.Contains(plan.lastType) || plan.entries.Count != types.Length)
                throw new InvalidDataException("无效的指挥官外观方案");
            foreach (int type in types)
            {
                var entry = plan.For(type);
                if (entry?.look?.parts == null) throw new InvalidDataException("缺少外观类别");
                if (!ValidBase(type, entry.baseSkin))
                {
                    // Do not let a completely uninstalled group block changes elsewhere.
                    // Only its exact read-only fallback may pass without an installed base.
                    if (entry.enabled || entry.baseSkin != DefaultLook(type).skin ||
                        !entry.Same(Normalize(type, saved.For(type))))
                        throw new InvalidDataException("原型不属于当前类别或资源未安装");
                    continue;
                }
                book.ValidateLook(type, entry.look);
            }
            var next = plan.Copy();
            SignatureBook.WritePreferences(path, new { version = 1, next.enabled, next.lastType, next.entries }, preserveBackup);
            saved = next;
            ++Revision;
            preserveBackup = false;
        }
    }
}

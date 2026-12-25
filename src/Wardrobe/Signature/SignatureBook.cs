using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace Gfl2.Destroyer
{
    // Only source cosmetic IDs are persisted. No inventory templates, slot assignments or combat state.
    internal sealed class SignatureBook
    {
        internal sealed class Doll
        {
            public string id, name;
            public int type, skinId;
        }
        internal sealed class Finish
        {
            public int id, type, rank, weaponId;
            public string name, model, icon;
        }
        internal sealed class Socket
        {
            public int type, slot;
            public string name;
            public int[] modTypes;
        }
        private sealed class Document
        {
            public int version;
            public Doll[] characters;
            public Finish[] skins, parts;
            public Socket[] slots;
        }
        internal sealed class Look
        {
            public int skin;
            // Absent = inherited from the original prefab. -1 explicitly suppresses a decoration.
            public Dictionary<int, int> parts = new Dictionary<int, int>();
            internal Look Copy() => new Look { skin = skin, parts = new Dictionary<int, int>(parts) };
            internal bool Same(Look other) => other != null && skin == other.skin && parts.Count == other.parts.Count &&
                parts.All(p => other.parts.TryGetValue(p.Key, out var value) && p.Value == value);
            internal int At(int slot) => slot == 0 ? skin : (parts.TryGetValue(slot, out var id) ? id : 0);
            internal void Select(int slot, int id)
            {
                if (slot == 0) skin = id;
                else if (id == 0) parts.Remove(slot);
                else parts[slot] = id;
            }
        }

        private readonly Dictionary<string, Doll> dolls;
        private readonly Dictionary<int, Finish> skins, parts;
        private readonly Socket[] sockets;
        private Dictionary<string, Look> saved = new Dictionary<string, Look>();
        private readonly string file;
        private readonly Func<string, bool> installed;
        private readonly Action<string> warn;
        private readonly HashSet<string> warnedFallback = new HashSet<string>(StringComparer.Ordinal);
        internal int Revision { get; private set; }

        private void WarnOnce(string key, string message)
        {
            if (warn != null && warnedFallback.Add(key)) warn(message);
        }

        internal SignatureBook(string catalog, string preferences, Func<string, bool> available, Action<string> warn)
        {
            var doc = JsonConvert.DeserializeObject<Document>(File.ReadAllText(catalog));
            if (doc?.version != 1 || doc.characters == null || doc.skins == null || doc.slots == null || doc.parts == null)
                throw new InvalidDataException("Invalid signature appearance catalog");
            this.warn = warn;
            installed = available;
            file = preferences;
            skins = doc.skins.ToDictionary(s => s.id);
            parts = doc.parts.ToDictionary(p => p.id);
            sockets = doc.slots;
            var failedChars = new List<string>();
            dolls = new Dictionary<string, Doll>(StringComparer.Ordinal);
            foreach (var d in doc.characters)
            {
                if (d == null || string.IsNullOrEmpty(d.id))
                {
                    failedChars.Add((d?.name ?? "<empty>") + "(empty-id)");
                    continue;
                }
                if (!skins.TryGetValue(d.skinId, out var skin) || skin.type != d.type)
                {
                    failedChars.Add(d.id + "(skin=" + d.skinId + ")");
                    continue;
                }
                dolls[d.id] = d;
            }
            if (Rendering.Plugin.Log != null)
            {
                string failedStr = failedChars.Count == 0 ? "none" : string.Join(", ", failedChars.Take(10));
                Rendering.Plugin.Log.LogInfo(
                    $"[GFL2-SignatureAudit] path={Path.GetFullPath(catalog)} version={doc.version} " +
                    $"dolls={dolls.Count}/{doc.characters.Length} skins={skins.Count} parts={parts.Count} slots={sockets.Length} " +
                    $"skippedChars={failedChars.Count} [{failedStr}]");
            }
            if (!File.Exists(file)) return;
            try
            {
                var data = JsonConvert.DeserializeObject<Dictionary<string, Look>>(File.ReadAllText(file));
                if (data != null) saved = data;
            }
            catch (Exception e) { warn("Cannot read signature preferences, using defaults: " + e.Message); }
        }

        internal Doll Find(string id) => id != null && dolls.TryGetValue(id, out var d) ? d : null;
        internal Finish Skin(int id) => skins.TryGetValue(id, out var s) ? s : null;
        internal Finish Part(int id) => parts.TryGetValue(id, out var p) ? p : null;
        internal int[] Types => skins.Values.Where(s => s.weaponId > 0).Select(s => s.type).Distinct().OrderBy(t => t).ToArray();
        internal bool Installed(Finish item) => item != null && installed(item.model);
        internal Socket[] Slots(Doll d) => Slots(d.type);
        internal Socket[] Slots(int type) => sockets.Where(s => s.type == type).OrderBy(s => s.slot).ToArray();
        internal IEnumerable<Finish> Options(int type, Socket slot)
        {
            if (slot == null) return skins.Values.Where(s => s.type == type).OrderByDescending(s => s.rank).ThenBy(s => s.id);
            if (slot.type != type || !sockets.Contains(slot)) return Enumerable.Empty<Finish>();
            return parts.Values.Where(p => slot.modTypes.Contains(p.type)).OrderByDescending(p => p.rank).ThenBy(p => p.id);
        }
        internal IEnumerable<Finish> Options(Doll d, Socket slot)
        {
            return slot == null
                ? skins.Values.Where(s => s.type == d.type).OrderByDescending(s => s.id == d.skinId).ThenByDescending(s => s.rank).ThenBy(s => s.id)
                : Options(d.type, slot);
        }

        internal bool AllowsPart(int type, int slot, int id)
        {
            var socket = sockets.FirstOrDefault(s => s.type == type && s.slot == slot);
            if (socket == null) return false;
            if (id == -1) return true;
            var part = Part(id);
            return part != null && socket.modTypes.Contains(part.type) && Installed(part);
        }

        internal Look Read(Doll d)
        {
            var result = new Look { skin = d.skinId };
            if (!saved.TryGetValue(d.id, out var choice) || choice == null) return result;
            var skin = Skin(choice.skin);
            if (skin?.type == d.type && installed(skin.model)) result.skin = skin.id;
            else if (choice.skin != 0)
                WarnOnce("doll-skin:" + d.id + ":" + choice.skin,
                    $"[SignatureFallback] key=doll:{d.id}:skin:{choice.skin} model={skin?.model ?? "<unknown>"} unavailable; falling back to default skin={d.skinId}.");
            if (choice.parts != null)
            {
                var validSlots = new HashSet<int>();
                foreach (var slot in Slots(d))
                {
                    validSlots.Add(slot.slot);
                    var v = choice.At(slot.slot);
                    if (v == 0) continue;
                    if (AllowsPart(d.type, slot.slot, v)) result.Select(slot.slot, v);
                    else WarnOnce("doll-part:" + d.id + ":" + slot.slot + ":" + v,
                        $"[SignatureFallback] key=doll:{d.id}:slot:{slot.slot}:part:{v} model={Part(v)?.model ?? "<unknown>"} invalid or unavailable; falling back to default.");
                }
                foreach (var rawPart in choice.parts)
                    if (rawPart.Value != 0 && !validSlots.Contains(rawPart.Key))
                        WarnOnce("doll-slot:" + d.id + ":" + rawPart.Key + ":" + rawPart.Value,
                            $"[SignatureFallback] key=doll:{d.id}:slot:{rawPart.Key}:part:{rawPart.Value} unknown slot for type={d.type}; ignored.");
            }
            return result;
        }

        internal Dictionary<string, string> Models(Look look) =>
            look.parts.ToDictionary(p => p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                p => p.Value == -1 ? "" : Part(p.Value).model);

        internal void Save(Doll d, Look next)
        {
            if (d == null || !Gfl2Ref.Same(Find(d.id), d) || next?.parts == null)
                throw new InvalidDataException("无效的人形或外观方案");
            ValidateLook(d.type, next);
            var updated = new Dictionary<string, Look>(saved) { [d.id] = next.Copy() };
            WritePreferences(file, updated);
            saved = updated;
            ++Revision;
        }

        internal void ValidateLook(int type, Look next)
        {
            if (next?.parts == null) throw new InvalidDataException("无效的外观方案");
            var skin = Skin(next.skin);
            if (skin?.type != type || !Installed(skin)) throw new InvalidDataException("外观资源不可用");
            foreach (var entry in next.parts)
                if (!AllowsPart(type, entry.Key, entry.Value))
                    throw new InvalidDataException("配件涂装与当前类别不匹配");
        }

        internal static void WritePreferences(string path, object data, bool preserveBackup = false)
        {
            string file = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonConvert.SerializeObject(data, Formatting.Indented));
                if (File.Exists(file)) File.Replace(temp, file, file + (preserveBackup ? ".invalid" : ".bak"));
                else File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}

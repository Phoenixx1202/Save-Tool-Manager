using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace SaveToolManager.Platform
{
    // Local metadata only. TRP parsing follows the original project's TrophyData;
    // UCP/T2PD layouts are validated against FTP samples from the target PS5.
    internal sealed class SaveToolTrophyArchive : IDisposable
    {
        sealed class Entry { public long offset; public int size; }
        readonly FileStream stream;
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        public readonly bool IsProspero;
        const int MaxEntry = 16 * 1024 * 1024;
        public SaveToolTrophyArchive(string path)
        {
            stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            try {
                var header = Exact(stream, 96);
                uint magic = U32(header, 0); IsProspero = magic == 0xb228c60a;
                if (!IsProspero) throw Invalid();
                long count = U32(header, 16), stride = U32(header, 20);
                if (count < 1 || count > 4096 || stride != 64 || stream.Length > 512L * 1024 * 1024 || U64(header, 8) != (ulong)stream.Length || 96 + count * stride > stream.Length) throw Invalid();
                for (int i = 0; i < count; i++) {
                    byte[] row = Exact(stream, 64); int end = Array.IndexOf(row, (byte)0, 0, 32);
                    if (end <= 0) throw Invalid();
                    string name = Encoding.ASCII.GetString(row, 0, end);
                    ulong offset = U64(row, 32), size = U64(row, 40);
                    if (offset < (ulong)(96 + count * stride) || offset > (ulong)stream.Length || size > (ulong)stream.Length - offset || size > MaxEntry || entries.ContainsKey(name)) throw Invalid();
                    entries.Add(name, new Entry { offset = (long)offset, size = (int)size });
                }
            } catch { stream.Dispose(); throw; }
        }
        public bool Has(string name) { return name != null && entries.ContainsKey(name); }
        public byte[] Read(string name)
        {
            Entry entry; if (!entries.TryGetValue(name, out entry)) throw new InvalidDataException("trophy_entry_missing");
            stream.Position = entry.offset; return Exact(stream, entry.size);
        }
        public string Pick(params string[] names) { return names.FirstOrDefault(Has); }
        static string Grade(string letter) { switch (letter) { case "P": return "platinum"; case "G": return "gold"; case "S": return "silver"; case "B": return "bronze"; default: throw Invalid(); } }
        static int Id(string value) { int id; if (!int.TryParse(value, out id) || id < 0 || id > 4095) throw Invalid(); return id; }
        static JObject Json(byte[] bytes)
        {
            if (bytes.Length > 2 * 1024 * 1024) throw Invalid();
            using (var text = new StringReader(Encoding.UTF8.GetString(bytes)))
            using (var reader = new Newtonsoft.Json.JsonTextReader(text) { MaxDepth = 32, DateParseHandling = Newtonsoft.Json.DateParseHandling.None }) return JObject.Load(reader);
        }
        public JObject Metadata(string set, string language)
        {
            if (!ValidSet(set)) throw Invalid();
            var result = new JObject { ["setId"] = set, ["groups"] = new JArray(), ["trophies"] = new JArray(), ["platform"] = IsProspero ? "PS5" : "PS4" };
            var trophies = (JArray)result["trophies"]; var groups = (JArray)result["groups"];
            if (IsProspero) {
                var conf = Json(Read("tropconf.json"));
                string fallback = (string)conf["defaultLanguage"] ?? "en-US";
                var metaName = Pick("tropmeta_" + language + ".json", "tropmeta_" + fallback + ".json", "tropmeta_en-US.json");
                if (metaName == null || (string)conf["trophyNpCommId"] != set) throw Invalid();
                var document = Json(Read(metaName));
                if ((string)document["trophyNpCommId"] != set) throw Invalid();
                var meta = document["metadata"] as JObject;
                if (meta == null) throw Invalid();
                result["title"] = (string)meta["titleMetadata"]?["name"] ?? set;
                result["archiveIcon"] = Pick("icon0_" + language + ".png", "icon0_" + fallback + ".png", "icon0_en-US.png", "icon0.png");
                var texts = Index(meta["trophyMetadata"] as JArray);
                var definitions = conf["trophies"] as JArray; if (definitions == null) throw Invalid();
                foreach (JObject trophy in definitions) {
                    int id = Id((string)trophy["id"]); JObject text;
                    if (!texts.TryGetValue(id, out text)) throw Invalid();
                    trophies.Add(new JObject { ["id"] = id, ["name"] = (string)text["name"] ?? "", ["detail"] = (string)text["detail"] ?? "",
                        ["grade"] = Grade((string)trophy["grade"]), ["hidden"] = (bool?)trophy["hidden"] ?? false,
                        ["group"] = trophy["groupId"] != null ? Id((string)trophy["groupId"]) : -1, ["archiveIcon"] = "trop" + id.ToString("0000") + ".png" });
                }
                if (meta["groupMetadata"] is JArray) foreach (JObject group in (JArray)meta["groupMetadata"]) {
                    int id = Id((string)group["id"]);
                    groups.Add(new JObject { ["id"] = id, ["name"] = (string)group["name"] ?? "", ["detail"] = (string)group["detail"] ?? "", ["archiveIcon"] = Pick("group" + id.ToString("000") + "_" + language + ".png", "group" + id.ToString("000") + "_" + fallback + ".png") });
                }
            } else throw Invalid();
            if (trophies.Count == 0 || trophies.Count > 4096 || groups.Count > 128 || trophies.Select(t => (int)t["id"]).Distinct().Count() != trophies.Count) throw Invalid();
            var groupIds = new HashSet<int>(groups.Select(g => (int)g["id"]));
            if (groupIds.Count != groups.Count || trophies.Any(t => (int)t["group"] != -1 && !groupIds.Contains((int)t["group"]))) throw Invalid();
            result["trophies"] = new JArray(trophies.OrderBy(t => (int)t["id"]));
            return result;
        }
        static Dictionary<int, JObject> Index(JArray rows)
        {
            if (rows == null || rows.Count > 4096) throw Invalid();
            var result = new Dictionary<int, JObject>(); foreach (JObject row in rows) result.Add(Id((string)row["id"]), row); return result;
        }
        // T2PD stores 1024-byte pages followed by their SHA-256. T2TD descriptors
        // and offsets refer to the unpaged data, not the outer file offsets.
        public static Dictionary<int, long> Progress(byte[] raw, string set, int user, out HashSet<int> ids)
        {
            if (raw.Length < 48 || raw.Length > 4 * 1024 * 1024) throw Invalid();
            bool ps5 = U32(raw, 0) == 0x54325044; if (!ps5) throw Invalid(); byte[] data = raw;
            if (ps5) {
                if (raw.Length < 64 || U32(raw, 4) != 0x00010000 || U32(raw, 12) != 1056 || (raw.Length - 64) % 1056 != 0 || U32(raw, 36) != (raw.Length - 64) / 1056) throw Invalid();
                data = new byte[(raw.Length - 64) / 1056 * 1024];
                using (var hash = SHA256.Create()) for (int page = 0; page < data.Length / 1024; page++) {
                    int offset = 64 + page * 1056; byte[] digest = hash.ComputeHash(raw, offset, 1024);
                    bool emptyPage = true; for (int n = 0; n < 1056; n++) if (raw[offset+n] != 0) { emptyPage = false; break; }
                    if (!emptyPage) for (int n = 0; n < 32; n++) if (digest[n] != raw[offset + 1024 + n]) throw Invalid();
                    Buffer.BlockCopy(raw, offset, data, page * 1024, 1024);
                }
            }
            if (data.Length < 48 || U32(data, 0) != (ps5 ? 0x54325444u : 0x8d1f8d08u)) throw Invalid();
            int tables = checked((int)U32(data, 8)); if (tables < 1 || tables > 64 || 48 + tables * 32 > data.Length) throw Invalid();
            var unlocked = new Dictionary<int, long>(); ids = new HashSet<int>(); bool found = false, ownUser = !ps5, ownSet = !ps5;
            for (int table = 0; table < tables; table++) {
                int descriptor = 48 + table * 32;
                uint kind = U32(data, descriptor); long size = U32(data, descriptor + 4), count = U32(data, descriptor + 12);
                ulong position = U64(data, descriptor + 16); long stride = size + 16;
                if (count > 4096 || size > 65536 || position < (ulong)(48 + tables * 32) || position > (ulong)data.Length || (ulong)(stride * count) > (ulong)data.Length - position) throw Invalid();
                int offset = (int)position;
                if (ps5 && kind == 2 && count == 1 && size >= 48) ownUser = U32(data, offset + 16 + 40) == (uint)user;
                if (ps5 && kind == 0x300 && count == 1 && size >= 16) ownSet = Encoding.ASCII.GetString(data, offset + 16, 12) == set;
                if (kind != 0x800) continue;
                if (found || size < 32) throw Invalid(); found = true;
                for (int n = 0; n < count; n++) {
                    int entry = checked(offset + (int)(n * stride)), body = entry + 16;
                    if (U32(data, entry) != kind || U32(data, entry + 4) != size) throw Invalid();
                    int id = checked((int)U32(data, body)); if (id < 0 || id > 4095 || !ids.Add(id)) throw Invalid();
                    // Bit 0 is earned; e.g. 0x10 records progress without an unlock.
                    uint flags = U32(data, body + 4); if ((flags & 1) == 0) continue;
                    ulong tick = U64(data, body + 16); if (tick == 0) tick = U64(data, body + 24);
                    long stamp = tick == 0 ? 0 : checked((long)(tick / 1000000)) - 62135596800L;
                    if (stamp < 0 || stamp > 253402300799L) throw Invalid(); unlocked.Add(id, stamp);
                }
            }
            if (!found || !ownUser || !ownSet) throw Invalid(); return unlocked;
        }
        public static bool ValidSet(string set)
        {
            if (set == null || set.Length != 12 || !set.StartsWith("NPWR", StringComparison.Ordinal) || set[9] != '_') return false;
            for (int n = 4; n < 12; n++) if (n != 9 && (set[n] < '0' || set[n] > '9')) return false; return true;
        }
        internal static byte[] Exact(Stream input, int size)
        {
            var bytes = new byte[size]; int offset = 0; while (offset < size) { int n = input.Read(bytes, offset, size - offset); if (n == 0) throw new EndOfStreamException(); offset += n; } return bytes;
        }
        static uint U32(byte[] b, int p) { return (uint)b[p] << 24 | (uint)b[p+1] << 16 | (uint)b[p+2] << 8 | b[p+3]; }
        static ulong U64(byte[] b, int p) { return (ulong)U32(b,p) << 32 | U32(b,p+4); }
        static InvalidDataException Invalid() { return new InvalidDataException("trophy_format"); }
        public void Dispose() { stream.Dispose(); }
    }
}

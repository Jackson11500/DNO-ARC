using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using DnoCoop.Core;

namespace DnoCoop.Il2Cpp
{
    // Chosen locally before connecting. Never choose the decoder from
    // the incoming filename, extension, manifest or a type in the payload.
    internal interface INativeWorldReader
    {
        NativeSaveFacts ReadVerifiedWorld(Stream readOnly, SessionManifest expected, int[] frozenExplored,
            Action<int,float,float,float,float> unit);
    }

    // Owned values only. Native storage, entity handles and the save mapping
    // expire before the pair is staged. IDs here are save references.
    internal sealed class MapReplica
    {
        internal struct Visual
        {
            internal int Id, ObjectId;
            internal float X, Y, Z, Health, AttackTimer;
            internal bool Disabled;
            internal float? BarFill;
        }

        internal Visual[] Objects;
        internal int[] Explored, Visible;
        internal SpellCheckpoint Spells;
        internal CommandCheckpoint Commands;

        internal void Write(Stream output, LobbySelection selection, ulong tick, string hash, int cells, string content)
        {
            if (Objects == null || Objects.Length > 100000 || Explored == null || Visible == null ||
                Explored.Length != cells || Visible.Length != cells || Commands == null || Spells == null)
                throw new InvalidDataException("Incomplete frozen baseline");
            using (var writer = new Utf8JsonWriter(output))
            {
                writer.WriteStartObject();
                writer.WriteNumber("Format",6);
                writer.WriteNumber("Epoch",selection.Epoch);
                writer.WriteNumber("Revision",selection.Revision);
                writer.WriteNumber("FrozenTick",tick);
                writer.WriteString("BootstrapHash",hash);
                writer.WriteStartArray("Objects");
                foreach (var item in Objects)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("Id",item.Id);
                    writer.WriteNumber("ObjectId",item.ObjectId);
                    writer.WriteNumber("X",item.X);
                    writer.WriteNumber("Y",item.Y);
                    writer.WriteNumber("Z",item.Z);
                    writer.WriteNumber("Health",item.Health);
                    writer.WriteNumber("AttackTimer",item.AttackTimer);
                    writer.WriteBoolean("Disabled",item.Disabled);
                    if (item.BarFill.HasValue) writer.WriteNumber("BarFill",item.BarFill.Value);
                    else writer.WriteNull("BarFill");
                    writer.WriteEndObject();
                    FlushIfNeeded(writer);
                }
                writer.WriteEndArray();
                WriteGrid(writer,"Explored",Explored);
                WriteGrid(writer,"Visible",Visible);
                writer.WriteBase64String("Spells",Spells.Encode());
                writer.WriteBase64String("Commands",Commands.Encode());
                // No campaign profile data travels with a new endless map.
                writer.WriteBase64String("Campaign",new CampaignProgress { CatalogHash=content }.Encode());
                writer.WriteEndObject();
                writer.Flush();
                FlushIfNeeded(writer);
            }
        }

        static void WriteGrid(Utf8JsonWriter writer, string key, int[] grid)
        {
            writer.WriteStartArray(key);
            foreach (int cell in grid)
            {
                writer.WriteNumberValue(cell);
                FlushIfNeeded(writer);
            }
            writer.WriteEndArray();
        }

        static void FlushIfNeeded(Utf8JsonWriter writer)
        {
            if (writer.BytesCommitted + writer.BytesPending > BootstrapWire.MaxFileBytes)
                throw new InvalidDataException("Replica exceeds transfer budget");
            if (writer.BytesPending >= 65536) writer.Flush();
        }
    }

    // One new map transfer. BootstrapExchange still owns its partial files
    // and receipt. Nothing here publishes checkpoints or opens native saves.
    public sealed class WorldFiles : IDisposable
    {
        const string Suffix = ".replica.json";
        const int MaxFog = 4194304;
        static readonly string Zero = new string('0', 64);
        readonly string directory, dataDirectory;
        readonly LobbySelection selection;
        readonly SessionManifest expected;
        readonly int saveVersion, fogCells;
        readonly Action<string, SessionManifest> validatePayload;
        readonly INativeWorldReader native;
        SessionManifest verified,offer;
        string offerPath;
        bool consuming;

        // These guards run synchronously while the two original handles
        // remain read-locked. The directory and baseline belong to this
        // transfer, even if a different room has byte-identical files.
        internal NativeSaveFacts OfferedDirectory(string path,SessionManifest manifest,bool authority,ulong tick)
        {
            if(disposed || native==null || authority!=host || offer==null || verified!=null ||
                offerPath!=path || manifest==null || !offer.Matches(manifest) || frozenTick!=tick ||
                DirectoryFacts==null || Baseline==null)
                throw new InvalidOperationException("Unbound native world offer");
            return DirectoryFacts;
        }

        internal void CheckGuestLoad(ulong tick,MapReplica baseline,NativeSaveFacts facts)
        {
            if(disposed || native==null || host || !consuming || verified==null || offer!=null ||
                frozenTick!=tick || facts==null || facts!=DirectoryFacts || baseline==null || baseline!=Baseline ||
                !HasReceipt())throw new InvalidOperationException("Unbound native world consumption");
        }
        internal string PairTag { get { return verified==null ? null : verified.ReplicaHash.Substring(0,12); } }
        NativeSaveFacts captured;
        internal NativeSaveFacts DirectoryFacts { get; private set; }
        internal MapReplica Baseline { get; private set; }
        internal void ReleaseBaseline()
        {
            DirectoryFacts = null;
            Baseline = null;
        }
        ulong? frozenTick;
        internal ulong FrozenTick
        {
            get
            {
                if (disposed || verified == null || !frozenTick.HasValue)
                    throw new InvalidOperationException("No verified native frame");
                return frozenTick.Value;
            }
        }
        bool host, copiedWorld, copiedReplica, disposed;

        public string WorldPath { get; private set; }

        // The caller must supply an independent local, allow-listed payload
        // validator for the installed game schema. The p103 checks below are
        // prerequisites only. Never invoke a native loader from this callback.
        public WorldFiles(string dataRoot, LobbySelection selection, SessionManifest identity,
            int saveVersion, int fogCells, Action<string, SessionManifest> validatePayload)
            : this(dataRoot,selection,identity,saveVersion,fogCells,validatePayload,null) { }

        internal WorldFiles(string dataRoot, LobbySelection selection, SessionManifest identity,
            int saveVersion, int fogCells, Action<string, SessionManifest> validatePayload, INativeWorldReader native)
        {
            this.native=native;
            if (validatePayload == null) throw new ArgumentNullException("validatePayload");
            if (selection == null) throw new ArgumentNullException("selection");
            if (identity == null) throw new ArgumentNullException("identity");
            selection.Validate();
            if (selection.Kind != LobbyEntryKind.Map || selection.Rejoin || selection.Options.Sandbox != null ||
                selection.MapContentHash == Zero || saveVersion < 0 || fogCells <= 0 || fogCells > MaxFog)
                throw new InvalidDataException("Unsupported new-world contract");
            foreach (string hash in new[] { identity.GameHash, identity.AdapterHash, identity.SchemaHash, identity.ContentHash })
            {
                LobbyWire.CheckHash(hash);
                if (hash == Zero) throw new InvalidDataException("Missing local transfer fingerprint");
            }
            this.selection = selection.Freeze();
            this.validatePayload = validatePayload;
            this.saveVersion = saveVersion;
            this.fogCells = fogCells;
            expected = Copy(identity);
            expected.Epoch = selection.Epoch;
            expected.Map = selection.Map;
            expected.Difficulty = selection.Difficulty;

            if (string.IsNullOrWhiteSpace(dataRoot) || !Path.IsPathFullyQualified(dataRoot))
                throw new InvalidDataException("An absolute data directory is required");
            string dir = Path.GetFullPath(dataRoot);
            if (dir == Path.GetPathRoot(dir)) throw new InvalidDataException("Invalid data directory");
            dataDirectory = Path.TrimEndingDirectorySeparator(dir);
            foreach (string part in new[] { "artifacts", "il2cpp", "worlds" })
            {
                dir = Path.Combine(dir, part);
                Directory.CreateDirectory(dir);
                RejectLink(dir);
            }
            // Never reuse a deterministic name, even for the same epoch.
            directory = Path.Combine(dir, Guid.NewGuid().ToString("N"));
            if (Directory.Exists(directory)) throw new IOException("Transfer directory collision");
            Directory.CreateDirectory(directory);
            RejectLink(directory);
            WorldPath = Path.Combine(directory, "world.json");
        }

        static SessionManifest Copy(SessionManifest m)
        {
            return new SessionManifest {
                GameHash = m.GameHash, AdapterHash = m.AdapterHash, SchemaHash = m.SchemaHash,
                ContentHash = m.ContentHash, Epoch = m.Epoch, Map = m.Map, Difficulty = m.Difficulty,
                BootstrapHash = m.BootstrapHash, ReplicaHash = m.ReplicaHash
            };
        }

        static void RejectLink(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("Unexpected link in world transfer");
        }

        void CheckOpen()
        {
            if (disposed) throw new ObjectDisposedException("WorldFiles");
            CheckDirectory();
        }

        void CheckDirectory()
        {
            for (string path = directory; path != dataDirectory; path = Path.GetDirectoryName(path))
                RejectLink(path);
        }

        static FileStream Read(string path)
        {
            RejectLink(path);
            var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            try
            {
                if (stream.Length <= 0 || stream.Length > BootstrapWire.MaxFileBytes)
                    throw new InvalidDataException("Bootstrap byte limit");
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }

        static string Stage(FileStream source, string destination, ref bool created)
        {
            using (var output = File.Open(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                source.CopyTo(output);
            }
            return BootstrapWire.Hash(source);
        }

        // Only create files in this transfer's fresh, private directory. The
        // same independent reader checks local and remote streams before use.
        internal void StageFrozen(byte[] bytes, NativeSaveFacts facts, MapReplica baseline, ulong tick)
        {
            CheckOpen();
            if (host || verified != null || native == null) throw new InvalidOperationException("Unexpected capture");
            if (bytes == null || bytes.Length == 0 || bytes.Length > BootstrapWire.MaxFileBytes ||
                facts == null || baseline == null || tick == ulong.MaxValue)
                throw new InvalidDataException("Missing or oversized frozen capture");
            host = true;
            captured = facts;
            try
            {
                var manifest = Copy(expected);
                using (var file = File.Open(WorldPath,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                {
                    copiedWorld = true;
                    file.Write(bytes,0,bytes.Length);
                    manifest.BootstrapHash = BootstrapWire.Hash(file);
                }
                using (var file = File.Open(WorldPath+Suffix,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None))
                {
                    copiedReplica = true;
                    baseline.Write(file,selection,tick,manifest.BootstrapHash,fogCells,expected.ContentHash);
                    manifest.ReplicaHash = BootstrapWire.Hash(file);
                }
                Validate(WorldPath,manifest,baseline.Explored);
            }
            catch { Dispose(); throw; }
            finally { captured = null; }
        }

        // Only read the original pair. Validate before the host signals that
        // its world is ready, then pin both hashes for LaunchSession.
        public void StageHost(string sourcePath)
        {
            CheckOpen();
            if (host || verified != null) throw new InvalidOperationException("World generation already used");
            host = true;
            try
            {
                var manifest = Copy(expected);
                using (var world = Read(sourcePath))
                using (var replica = Read(sourcePath + Suffix))
                {
                    manifest.BootstrapHash = Stage(world, WorldPath, ref copiedWorld);
                    manifest.ReplicaHash = Stage(replica, WorldPath + Suffix, ref copiedReplica);
                }
                Validate(WorldPath, manifest);
            }
            catch { Dispose(); throw; }
        }

        // Directly compatible with BootstrapExchange via LaunchSession.
        public void Validate(string path, SessionManifest manifest)
        {
            Validate(path,manifest,null);
        }

        void Validate(string path, SessionManifest manifest,int[] frozenExplored)
        {
            CheckOpen();
            Guid ticket;
            string prefix = WorldPath + ".partial-";
            if (string.IsNullOrEmpty(path) || (host ? path != WorldPath :
                !path.StartsWith(prefix, StringComparison.Ordinal) ||
                path.Length != prefix.Length + 32 || !Guid.TryParseExact(path.Substring(prefix.Length), "N", out ticket)))
                throw new InvalidDataException("Unexpected transfer path");
            if (!host && verified != null) throw new InvalidOperationException("Repeated world offer");
            CheckPair(path, manifest,frozenExplored);
        }

        public void VerifyForLoad(SessionManifest manifest)
        {
            CheckOpen();
            if (verified == null) throw new InvalidOperationException("No validated world");
            if (!host && !HasReceipt()) throw new InvalidDataException("Missing or stale world receipt");
            CheckPair(WorldPath, manifest);
        }

        // Keep both files read-locked from the last hash check through
        // synchronous consumption. The loader may retain owned data only.
        internal void WithVerifiedPair(SessionManifest manifest, Action<string,ulong> consume)
        {
            CheckOpen();
            using (Read(WorldPath))
            using (Read(WorldPath + Suffix))
            {
                if(consuming || offer!=null)throw new InvalidOperationException("Nested world consumption");
                VerifyForLoad(manifest);
                consuming=true;
                try {consume(WorldPath,FrozenTick);}
                finally {consuming=false;}
            }
        }

        void CheckPair(string path, SessionManifest manifest,int[] frozenExplored=null)
        {
            if(offer!=null)throw new InvalidOperationException("Nested world offer");
            if (manifest == null || !BootstrapWire.SameBuild(expected, manifest) || manifest.Map != selection.Map ||
                manifest.Difficulty != selection.Difficulty || (verified != null && !verified.Matches(manifest)))
                throw new InvalidDataException("World differs from verified lobby");
            var snapshot = Copy(manifest);
            using (var world = Read(path))
            using (var replica = Read(path + Suffix))
            {
                if (BootstrapWire.Hash(world) != snapshot.BootstrapHash || BootstrapWire.Hash(replica) != snapshot.ReplicaHash)
                    throw new InvalidDataException("World generation changed");
                if (verified != null) return;
                // Parse only data. Do not materialize network-selected types.
                // Release the large world DOM before parsing the fog replica.
                try
                {
                    int pickables;
                    Dictionary<int, Record> ids;
                    Dictionary<int,MapReplica.Visual> poses=null;
                    if (native != null)
                    {
                        poses=new Dictionary<int,MapReplica.Visual>();
                        var data = native.ReadVerifiedWorld(world, Copy(snapshot),frozenExplored,(id,x,y,z,hp)=>{
                            if(id<=0 || poses.Count>=100000 || poses.ContainsKey(id))
                                throw new InvalidDataException("Invalid frozen unit roster");
                            poses.Add(id,new MapReplica.Visual{Id=id,X=x,Y=y,Z=z,Health=hp});
                        });
                        if (world.Position != world.Length)
                            throw new InvalidDataException("Trailing bytes in binary world");
                        ids = VerifyNative(data, out pickables);
                        if (captured != null && !captured.Same(data))
                            throw new InvalidDataException("Decoded world differs from frozen capture");
                        DirectoryFacts = data;
                    }
                    else
                    {
                        using (var doc = Parse(world, false)) ids = VerifyWorld(doc.RootElement, out pickables);
                    }
                    using (var doc = Parse(replica, true))
                    {
                        VerifyReplica(doc.RootElement, snapshot.BootstrapHash, ids, pickables);
                    }
                    if(poses!=null)
                    {
                        // The two individually valid files must also describe
                        // the same actors at the same completed simulation step.
                        foreach(var v in Baseline.Objects)
                        {
                            if(ids[v.Id].Kind!="units")continue;
                            MapReplica.Visual saved;
                            if(!poses.TryGetValue(v.Id,out saved) || saved.X!=v.X || saved.Y!=v.Y ||
                                saved.Z!=v.Z || saved.Health!=v.Health)
                                throw new InvalidDataException("Frozen unit differs from world");
                            poses.Remove(v.Id);
                        }
                        if(poses.Count!=0)throw new InvalidDataException("Invalid frozen unit roster");
                    }
                }
                catch (JsonException e) { throw new InvalidDataException("Invalid bootstrap JSON", e); }
                catch (InvalidOperationException e) { throw new InvalidDataException("Invalid bootstrap field", e); }
                catch (EndOfStreamException e) { throw new InvalidDataException("Incomplete checkpoint", e); }
                offer=snapshot;
                offerPath=path;
                try {validatePayload(path,Copy(snapshot));}
                finally {offer=null;offerPath=null;}
                verified = snapshot;
            }
        }

        bool HasReceipt()
        {
            string receipt = WorldPath + ".received";
            if (!File.Exists(receipt)) return false;
            string expectedText = verified.Epoch.ToString(CultureInfo.InvariantCulture) + "\n" +
                verified.BootstrapHash + "\n" + verified.ReplicaHash;
            using (var file = Read(receipt))
            {
                if (file.Length != expectedText.Length) return false;
                foreach (char c in expectedText) if (file.ReadByte() != (int)c) return false;
                return true;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ReleaseBaseline();
            try
            {
                CheckDirectory();
                if (host)
                {
                    if (verified != null) CheckPair(WorldPath, verified);
                    if (copiedWorld) File.Delete(WorldPath);
                    if (copiedReplica) File.Delete(WorldPath + Suffix);
                }
                else if (verified != null && HasReceipt())
                {
                    // The validated temporary files were renamed by Core.
                    // Leave any externally replaced pair or receipt alone.
                    CheckPair(WorldPath, verified);
                    File.Delete(WorldPath + ".received");
                    File.Delete(WorldPath);
                    File.Delete(WorldPath + Suffix);
                }
                Directory.Delete(directory, false);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
        }

        // Bound token amplification before JsonDocument allocates its index.
        // Each subsequent element needs a comma, a colon or an opening bracket.
        static JsonDocument Parse(FileStream stream, bool replica)
        {
            var buffer = new byte[32768];
            // Only the replica contains the three bounded checkpoint strings.
            int limit = replica ? 4 * ((CommandCheckpoint.MaxBytes + 2) / 3) : 8192 * 6;
            int read, stringBytes = 0, remaining = replica ? 11000000 : 8000000;
            bool quoted = false, escape = false;
            while ((read = stream.Read(buffer, 0, buffer.Length)) != 0)
                for (int i = 0; i < read; ++i)
                {
                    byte b = buffer[i];
                    if (quoted && ++stringBytes > limit + 1) throw new InvalidDataException("JSON string budget exceeded");
                    if (escape) { escape = false; continue; }
                    if (b == '"') { quoted = !quoted; stringBytes = 0; continue; }
                    if (quoted) { escape = b == '\\'; continue; }
                    if ((b == ',' || b == ':' || b == '[' || b == '{') && --remaining < 0)
                        throw new InvalidDataException("JSON structure budget exceeded");
                }
            stream.Position = 0;
            return JsonDocument.Parse(stream, new JsonDocumentOptions { MaxDepth = replica ? 8 : 32 });
        }

        static int Fields(JsonElement obj)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in obj.EnumerateObject())
            {
                string name = item.Name;
                if (name.Length > 8192 || name.StartsWith("$", StringComparison.Ordinal) || !names.Add(name) ||
                    names.Count > 100000) throw new InvalidDataException("Duplicate, reserved or oversized field");
            }
            return names.Count;
        }

        static JsonElement Get(JsonElement obj, string name)
        {
            JsonElement value;
            if (!obj.TryGetProperty(name, out value)) throw new InvalidDataException("Missing field " + name);
            return value;
        }

        static int Number(JsonElement value)
        {
            int n;
            if (!value.TryGetInt32(out n)) throw new InvalidDataException("Expected 32-bit integer");
            return n;
        }

        static int Int(JsonElement obj, string name) { return Number(Get(obj, name)); }

        static double Single(JsonElement value)
        {
            double n;
            if (!value.TryGetDouble(out n) || !double.IsFinite(n) || Math.Abs(n) > float.MaxValue)
                throw new InvalidDataException("Expected finite single");
            return n;
        }

        static int[] Grid(JsonElement value, int count, bool retain = false)
        {
            if (value.GetArrayLength() != count) throw new InvalidDataException("Visibility grid size mismatch");
            int[] values = retain ? new int[count] : null;
            int index = 0;
            foreach (var cell in value.EnumerateArray())
            {
                int n = Number(cell);
                if (retain) values[index++] = n;
            }
            return values;
        }

        // The game-specific validator additionally enforces the complete
        // field allowlist and ranges. Check nested keys even in extensions.
        static void Shape(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                    Fields(value);
                    foreach (var p in value.EnumerateObject()) Shape(p.Value);
                    break;
                case JsonValueKind.Array:
                    if (value.GetArrayLength() > 1000000) throw new InvalidDataException("Bootstrap array limit");
                    foreach (var item in value.EnumerateArray()) Shape(item);
                    break;
                case JsonValueKind.Number:
                    double n;
                    if (!value.TryGetDouble(out n) || !double.IsFinite(n))
                        throw new InvalidDataException("Nonfinite saved number");
                    break;
                case JsonValueKind.String:
                    if (value.GetString().Length > 8192) throw new InvalidDataException("Bootstrap string limit");
                    break;
            }
        }

        static readonly string[] Identities = {
            "treeSaveData", "berryBushSaveData", "resourcesSourcesSaveData", "buildings",
            "enemyCitizenInterestPointsSaveData", "enemyCitizensSaveData", "caravansSaveDataSaveData",
            "waveHolderSaveData", "decorationsSaveData", "corpsesSaveData", "units", "citizens"
        };

        struct Record
        {
            public string Kind;
            public int? ObjectId;
        }

        static JsonElement Payload(JsonElement root, SessionManifest contract)
        {
            // worldEpoch is the p103 file format sentinel, not the transient
            // lobby epoch. The latter is bound by the transfer manifest.
            if (Fields(root) != 5 || Int(root, "format") != 1 || Int(root, "worldEpoch") != 1 ||
                Get(root, "schemaHash").GetString() != contract.SchemaHash)
                throw new InvalidDataException("Bootstrap envelope mismatch");
            LobbyWire.CheckHash(Get(root, "gameHash").GetString());
            var payload = Get(root, "payload");
            Fields(payload);
            if (Int(payload, "missionIndex") != contract.Map || Int(payload, "difficultyIndex") != contract.Difficulty ||
                !string.IsNullOrEmpty(Get(payload, "serializedMissionConfig").GetString()))
                throw new InvalidDataException("Wrong world or unaudited mission configuration");
            foreach (string name in NativeSaveFacts.RequiredArrays)
                if (Get(payload, name).ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Missing loader array " + name);
            return payload;
        }

        static int CheckGridAndTerrain(JsonElement payload, int fogCells)
        {
            int terrain = Get(payload, "biomMapFriendly").GetArrayLength();
            JsonElement optional;
            if (terrain == 0 || terrain != Get(payload, "biomMapEnemy").GetArrayLength() ||
                (payload.TryGetProperty("shorelineSDF", out optional) && optional.ValueKind != JsonValueKind.Null &&
                optional.GetArrayLength() != terrain))
                throw new InvalidDataException("Invalid terrain dimensions");
            if (fogCells < 1 || fogCells > MaxFog) throw new InvalidDataException("Invalid visibility size");
            Grid(Get(payload, "fogMapStatic"), fogCells);
            foreach (var prop in payload.EnumerateObject()) if (prop.Name != "fogMapStatic") Shape(prop.Value);
            return payload.TryGetProperty("pickableResourcesSaveData", out optional) &&
                optional.ValueKind == JsonValueKind.Array ? optional.GetArrayLength() : -1;
        }

        Dictionary<int, Record> VerifyNative(NativeSaveFacts facts,out int pickables)
        {
            if(facts==null || facts.SaveVersion!=saveVersion || facts.Map!=expected.Map ||
                facts.Difficulty!=expected.Difficulty || facts.FogCells!=fogCells ||
                facts.PickableCount>100000 || facts.References.Count==0 || facts.References.Count>500000 ||
                facts.Perks.Count>GameStartOptions.MaxPerks)
                throw new InvalidDataException("Binary world differs from launch contract");
            selection.Options.ValidateObserved(facts.Seed,new List<int>(facts.Perks).ToArray(),facts.Growth);
            pickables=facts.PickableCount;
            var ids=new Dictionary<int,Record>(facts.References.Count);
            foreach(var pair in facts.References)
            {
                var item=pair.Value;
                if(pair.Key<=0 || item.ReferenceId!=pair.Key || (item.Kind!="farms" && Array.IndexOf(Identities,item.Kind)<0) ||
                    item.ObjectId.HasValue==(item.Kind=="waveHolderSaveData") ||
                    (item.Kind=="units" && (!item.IsEnemy.HasValue || !item.SquadMask.HasValue || item.ObjectId<=0)))
                    throw new InvalidDataException("Invalid native entity identity");
                ids.Add(pair.Key,new Record {Kind=item.Kind,ObjectId=item.ObjectId});
            }
            foreach(var item in facts.References.Values)
                if(item.Kind=="farms")Require(ids,item.Field.Parent,"buildings");
                else if(item.Kind=="citizens" && item.IsGhostCitizen==true && item.RootUnitId>0)
                    Require(ids,item.RootUnitId.Value,"units","buildings");
            return ids;
        }

        Dictionary<int, Record> VerifyWorld(JsonElement root, out int pickables)
        {
            var payload = Payload(root, expected);
            if (Get(root, "gameHash").GetString() != expected.GameHash || Int(payload, "saveVersion") != saveVersion ||
                Get(payload, "sandboxOverrideSaveData").ValueKind != JsonValueKind.Null)
                throw new InvalidDataException("Unsupported game, settings or save schema");
            pickables = CheckGridAndTerrain(payload, fogCells);

            var perks = new List<int>();
            var active = Get(payload, "activePerks");
            if (active.ValueKind != JsonValueKind.Null)
            {
                if (active.GetArrayLength() > GameStartOptions.MaxPerks)
                    throw new InvalidDataException("Too many starting perks");
                foreach (var id in active.EnumerateArray()) perks.Add(Number(id));
            }
            var endless = Get(payload, "endlessOverrideSaveData");
            bool? growth = endless.ValueKind == JsonValueKind.Null ? (bool?)null :
                Get(endless, "waveUnitsHealthIncrease").GetBoolean();
            selection.Options.ValidateObserved(Int(payload, "mapSeed"), perks.ToArray(), growth);
            return CheckReferences(payload);
        }

        // Read-only compatibility audit. No WorldFiles instance, staging
        // directory, current-binary check, load capability or object decoder.
        internal static int InspectCheckpointPair(FileStream world, FileStream replica, SessionManifest saved,
            Action<JsonElement, int, int> inspectSections)
        {
            Dictionary<int, Record> ids;
            int version, cells, pickables;
            using (var doc = Parse(world, false))
            {
                var payload = Payload(doc.RootElement, saved);
                version = Int(payload, "saveVersion");
                var sandbox = Get(payload, "sandboxOverrideSaveData");
                if (version < 0 || (sandbox.ValueKind != JsonValueKind.Null && Int(sandbox, "faction") != 0))
                    throw new InvalidDataException("Unsupported saved world or faction");
                cells = Get(payload, "fogMapStatic").GetArrayLength();
                pickables = CheckGridAndTerrain(payload, cells);
                ids = CheckReferences(payload);
            }
            using (var doc = Parse(replica, true))
            {
                int format = ReplicaFields(doc.RootElement, saved.BootstrapHash, ids, cells);
                inspectSections(doc.RootElement, format, pickables);
            }
            return version;
        }

        static Dictionary<int, Record> CheckReferences(JsonElement payload)
        {
            var references = new Dictionary<int, Record>();
            foreach (string name in Identities)
                foreach (var item in Items(payload, name))
                {
                    int id = Int(item, "referenceId");
                    if (name == "decorationsSaveData" && id <= 0) continue;
                    if (id <= 0 || references.Count >= 500000 || references.ContainsKey(id))
                        throw new InvalidDataException("Invalid or duplicate save identity");
                    var entity = new Record { Kind = name };
                    if (name != "corpsesSaveData" && name != "waveHolderSaveData")
                        entity.ObjectId = Int(item, "objectId");
                    references.Add(id, entity);
                }
            ValidateReferences(payload, references);
            return references;
        }

        static IEnumerable<JsonElement> Items(JsonElement obj, string name)
        {
            JsonElement array;
            if (obj.TryGetProperty(name, out array) && array.ValueKind != JsonValueKind.Null)
                foreach (var item in array.EnumerateArray()) yield return item;
        }

        static string Require(Dictionary<int, Record> ids, int id, string kind, string other = null)
        {
            Record r;
            if (!ids.TryGetValue(id, out r) || (r.Kind != kind && r.Kind != other))
                throw new InvalidDataException("Missing or wrong type of save reference");
            return r.Kind;
        }

        // Mirror BootstrapReferenceValidator and the crew consistency guard.
        static void ValidateReferences(JsonElement payload, Dictionary<int, Record> ids)
        {
            foreach (var id in Items(payload, "buildingQueue")) Require(ids, Number(id), "buildings");
            foreach (var f in Items(payload, "farms")) Require(ids, Int(f, "parentReferenceId"), "buildings");
            foreach (var u in Items(payload, "units"))
            {
                int parent = Int(u, "parentReferenceId"), place = Int(u, "placeReferenceId"), wave = Int(u, "waveReferenceId");
                if (parent > 0) Require(ids, parent, "buildings");
                if (place > 0) Require(ids, place, "buildings");
                if (wave > 0) Require(ids, wave, "waveHolderSaveData");
            }
            var ghostOwners = new Dictionary<int, int>();
            foreach (var c in Items(payload, "citizens"))
            {
                int parent = Int(c, "parentReferenceId"), work = Int(c, "workerPlaceReference");
                if (parent > 0) Require(ids, parent, "buildings");
                if (work > 0) Require(ids, work, "buildings");
                if (!Get(c, "isGhostCitizen").GetBoolean()) continue;
                int owner = Int(c, "rootUnitReferecneId");
                if (owner > 0) Require(ids, owner, "units");
                ghostOwners.Add(Int(c, "referenceId"), owner);
            }
            foreach (var t in Items(payload, "armyTrainingSaveData"))
            {
                Require(ids, Int(t, "ReferenceId"), "buildings");
                int id = Int(t, "CitizenEntityReferenceId");
                if (id != -1) Require(ids, id, "units", "citizens");
            }
            var counts = new Dictionary<int, int>();
            var crew = new HashSet<int>();
            foreach (var g in Items(payload, "ghostCitizenReferences"))
            {
                int holder = Int(g, "HolderReferenceId"), id = Int(g, "CitizenReferenceId");
                string kind = Require(ids, id, "units", "citizens");
                if (Require(ids, holder, "units", "buildings") != "units") continue;
                int count, owner;
                counts.TryGetValue(holder, out count);
                if (!crew.Add(id) || count >= 7 || (kind == "citizens" &&
                    (!ghostOwners.TryGetValue(id, out owner) || (owner > 0 && owner != holder))))
                    throw new InvalidDataException("Inconsistent saved crew ownership");
                counts[holder] = count + 1;
            }
            foreach (var w in Items(payload, "wallMergeSaveData"))
            {
                Require(ids, Int(w, "buildingReferenceId"), "buildings");
                Require(ids, Int(w, "wallReferenceId"), "buildings");
            }
            var overrides = new HashSet<int>();
            foreach (var item in Items(payload, "localOverrides"))
            {
                int id = Int(item, "referenceId");
                Require(ids, id, "units", "buildings");
                if (!overrides.Add(id)) throw new InvalidDataException("Duplicate local prefab override");
            }
            var queues = new HashSet<int>();
            foreach (var item in Items(payload, "unitQueueCommands"))
            {
                int id = Int(item, "referenceId");
                Require(ids, id, "units");
                if (!queues.Add(id) || Get(item, "commands").GetArrayLength() > CommandCheckpoint.MaxOrdersPerUnit)
                    throw new InvalidDataException("Invalid saved unit queue");
            }
        }

        static int ReplicaFields(JsonElement root, string bootstrapHash, Dictionary<int, Record> ids, int fogCells,
            MapReplica baseline = null)
        {
            bool newMap = baseline != null;
            int format = Int(root, "Format");
            if ((newMap ? format != 6 : format < 1 || format > 5) ||
                Fields(root) != (newMap ? 11 : 5 + Math.Max(0, format - 2)) ||
                Get(root, "BootstrapHash").GetString() != bootstrapHash)
                throw new InvalidDataException("Replica envelope mismatch");
            var explored = Grid(Get(root, "Explored"), fogCells,newMap);
            var visible = Grid(Get(root, "Visible"), fogCells,newMap);
            var objects = Get(root, "Objects");
            if (objects.GetArrayLength() > 100000) throw new InvalidDataException("Replica object limit");
            int index = 0;
            if (newMap)
            {
                baseline.Explored = explored;
                baseline.Visible = visible;
                baseline.Objects = new MapReplica.Visual[objects.GetArrayLength()];
            }
            var seen = new HashSet<int>();
            foreach (var item in objects.EnumerateArray())
            {
                int id = Int(item, "Id");
                JsonElement fill;
                bool hasFill = item.TryGetProperty("BarFill", out fill);
                Record r;
                if (Fields(item) != (hasFill ? 9 : 8) || (!hasFill && format > 1) ||
                    !seen.Add(id) || !ids.TryGetValue(id, out r) || r.ObjectId != Int(item, "ObjectId"))
                    throw new InvalidDataException("Invalid replica object identity");
                var visual = new MapReplica.Visual {
                    Id=id, ObjectId=r.ObjectId.Value, X=(float)Single(Get(item,"X")),
                    Y=(float)Single(Get(item,"Y")), Z=(float)Single(Get(item,"Z")),
                    Health=(float)Single(Get(item,"Health")), AttackTimer=(float)Single(Get(item,"AttackTimer")),
                    Disabled=Get(item,"Disabled").GetBoolean()
                };
                if (hasFill && fill.ValueKind != JsonValueKind.Null)
                {
                    double f = Single(fill);
                    if (f < 0 || f > 1) throw new InvalidDataException("Invalid replica health bar");
                    visual.BarFill = (float)f;
                }
                if (newMap)
                {
                    if (r.Kind=="corpsesSaveData") throw new InvalidDataException("Corpse in live replica");
                    if (visual.Health<0 || Math.Abs(visual.X)>10000 || Math.Abs(visual.Y)>10000 ||
                        Math.Abs(visual.Z)>10000)
                        throw new InvalidDataException("Baseline outside p103 state limits");
                    baseline.Objects[index++] = visual;
                }
            }
            if (newMap)
                foreach (var entry in ids)
                    if (entry.Value.Kind=="units" && !seen.Contains(entry.Key))
                        throw new InvalidDataException("Missing unit baseline");
            return format;
        }

        void VerifyReplica(JsonElement root, string bootstrapHash, Dictionary<int, Record> ids, int pickables)
        {
            var baseline = native != null ? new MapReplica() : null;
            int format = ReplicaFields(root, bootstrapHash, ids, fogCells, baseline);
            if (native != null)
            {
                // The replica hash covered by Hello binds this completed logic
                // tick to the exact world bytes. Local ECS generations differ.
                ulong tick;
                uint epoch, revision;
                if (!Get(root,"FrozenTick").TryGetUInt64(out tick) || tick == ulong.MaxValue ||
                    !Get(root,"Epoch").TryGetUInt32(out epoch) || epoch != selection.Epoch ||
                    !Get(root,"Revision").TryGetUInt32(out revision) || revision != selection.Revision)
                    throw new InvalidDataException("Invalid frozen map frame");
                frozenTick = tick;
            }
            if (format >= 3)
            {
                var spells = SpellCheckpoint.FromBase64(Get(root, "Spells").GetString());
                if (baseline != null) baseline.Spells = spells;
            }
            if (format >= 4)
            {
                var commands = CommandCheckpoint.FromBase64(Get(root, "Commands").GetString());
                if (baseline != null) baseline.Commands = commands;
                if (commands.PickableCount != pickables)
                    throw new InvalidDataException("Pickup directory differs from the native save array");
                foreach (var unit in commands.Units)
                {
                    Require(ids, unit.UnitReference, "units");
                    foreach (var order in unit.Orders)
                        if (order.TargetKind == SavedOrderTarget.NativeReference && !ids.ContainsKey(order.Target))
                            throw new InvalidDataException("Unknown saved command target");
                }
            }
            if (format >= 5)
            {
                var campaign = CampaignProgress.FromBase64(Get(root, "Campaign").GetString());
                if (baseline != null && (campaign.CatalogHash!=expected.ContentHash || campaign.Route.Length!=0 ||
                    campaign.Unlocked.Length!=0 || campaign.Completed.Length!=0))
                    throw new InvalidDataException("Unexpected campaign in endless world");
            }
            Baseline = baseline;
        }
    }
}

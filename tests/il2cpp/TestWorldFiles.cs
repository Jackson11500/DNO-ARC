using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using DnoCoop.Core;
using DnoCoop.Il2Cpp;

// Only the bounded wire subset is represented. This is not a native save.
static class WorldFixture
{
    public static MapReplica Baseline()
    {
        return new MapReplica { Explored=new[]{1,0,1,0}, Visible=new[]{0,0,1,0},
            Spells=new SpellCheckpoint(),Commands=new CommandCheckpoint(),
            Objects=new[]{new MapReplica.Visual{Id=42,ObjectId=17,X=3,Y=1,Z=4,Health=100,BarFill=1}} };
    }

    public static string Hash(string path)
    {
        using (FileStream input = File.OpenRead(path)) return BootstrapWire.Hash(input);
    }

    // Deliberately opaque bytes spanning many datagrams. They are not a
    // Unity save. The test driver accepts exactly this local test pattern.
    public static byte[] Binary()
    {
        byte[] payload = new byte[27311];
        for (int i=0;i<payload.Length;i++) payload[i]=(byte)(i*157+11);
        return payload;
    }
    public static void AsBinary(string path, LobbySelection selection)
    {
        string before=Hash(path);
        File.WriteAllBytes(path,Binary());
        string file=path+".replica.json";
        File.WriteAllText(file,File.ReadAllText(file).Replace(before,Hash(path))
            .Replace("\"Format\":5","\"Format\":6,\"FrozenTick\":730,\"Epoch\":"+selection.Epoch+",\"Revision\":"+selection.Revision)
            .Replace("\"Objects\":[]","\"Objects\":[{\"Id\":42,\"ObjectId\":17,\"Health\":100,\"X\":3,\"Y\":1,\"Z\":4,\"AttackTimer\":0,\"BarFill\":1,\"Disabled\":false}]"));
    }
    public static NativeSaveFacts Read(Stream source, int[] perks,int fault)
    {
        byte[] bytes=Binary();
        for(int i=0;i<bytes.Length-(fault==1?1:0);i++)
            if(source.ReadByte()!=bytes[i])throw new InvalidDataException("Unexpected binary fixture");
        return new NativeSaveFacts(fault==2?15:14, fault==3?-121:-119, fault==4?4:5, fault==5?311:381,
            fault==6?7:4, fault==7, fault==8 ? new int[0] : perks, fault==9?new[]{9}:new int[0],
            new[]{new NativeSaveFacts.Entity(fault==10?43:42,"units",fault==11?18:17,false,1)});
    }

    public static void Write(string sourcePath, LobbySelection selection, SessionManifest identity,
        int saveVersion, int fogCells)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(sourcePath)));
        var fog = new int[fogCells];
        var empty = new int[0];
        var growth = selection.Options.EndlessHealth;
        var envelope = new {
            format = 1, gameHash = identity.GameHash, schemaHash = identity.SchemaHash, worldEpoch = 1,
            payload = new {
                missionIndex = selection.Map, difficultyIndex = selection.Difficulty,
                saveVersion = saveVersion, mapSeed = selection.Options.Seed,
                serializedMissionConfig = (string)null, sandboxOverrideSaveData = (string)null,
                activePerks = selection.Options.Perks,
                endlessOverrideSaveData = growth == EndlessHealthRule.NotApplicable ? null :
                    new { waveUnitsHealthIncrease = growth == EndlessHealthRule.Growing },
                fogMapStatic = fog, biomMapFriendly = new int[2], biomMapEnemy = new int[2],
                buildings = empty, treeSaveData = empty, berryBushSaveData = empty,
                resourcesSourcesSaveData = empty, citizens = empty, units = empty, farms = empty,
                corpsesSaveData = empty, armyTrainingSaveData = empty, unitQueueCommands = empty,
                workersPrioritySaveData = empty, navigations = empty, waveHolderSaveData = empty,
                diseases = empty, buildingQueue = empty, ghostCitizenReferences = empty, pickableResourcesSaveData = empty
            }
        };
        File.WriteAllText(sourcePath, JsonSerializer.Serialize(envelope, (JsonSerializerOptions)null));
        var replica = new {
            Format = 5, BootstrapHash = Hash(sourcePath), Explored = fog, Visible = fog, Objects = empty,
            Spells = Convert.ToBase64String(new SpellCheckpoint().Encode()),
            Commands = Convert.ToBase64String(new CommandCheckpoint().Encode()),
            Campaign = Convert.ToBase64String(new CampaignProgress { CatalogHash = identity.ContentHash }.Encode())
        };
        File.WriteAllText(sourcePath + ".replica.json", JsonSerializer.Serialize(replica, (JsonSerializerOptions)null));
    }
}

static class TestWorldFiles
{
    static readonly string Root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Guid.NewGuid().ToString("N"));
    const int Save = 14, Fog = 4;
    const string Suffix = ".replica.json";
    const string Unit = "{\"referenceId\":73,\"objectId\":11,\"parentReferenceId\":0,\"placeReferenceId\":0,\"waveReferenceId\":0}";
    const string State = "{\"Id\":73,\"ObjectId\":11,\"Health\":7,\"X\":-1,\"Y\":0,\"Z\":3,\"AttackTimer\":1.5,\"BarFill\":0.5,\"Disabled\":false}";
    static int checks, accepted;

    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        ++checks;
        Console.WriteLine("PASS " + description);
    }

    static void Reject<T>(Action action, string description) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, description); return; }
        throw new Exception("Accepted " + description);
    }

    static LobbySelection Selection()
    {
        return new LobbySelection {
            Revision = 19, Epoch = 42, Map = -119, Difficulty = 5, Kind = LobbyEntryKind.Map,
            MapContentHash = new string('E', 64),
            Options = new GameStartOptions { Seed = 381, Perks = new[] { 2, 8 }, EndlessHealth = EndlessHealthRule.Fixed }
        };
    }

    static SessionManifest Identity()
    {
        return new SessionManifest {
            Epoch = 42, Map = -119, Difficulty = 5,
            GameHash = new string('A', 64), SchemaHash = new string('B', 64),
            AdapterHash = new string('C', 64), ContentHash = new string('D', 64),
            BootstrapHash = new string('0', 64), ReplicaHash = new string('0', 64)
        };
    }

    static SessionManifest Manifest(string path)
    {
        var m = Identity();
        m.BootstrapHash = WorldFixture.Hash(path);
        m.ReplicaHash = WorldFixture.Hash(path + Suffix);
        return m;
    }

    static string Pair()
    {
        string file = Path.Combine(Root, "source", Guid.NewGuid().ToString("N"), "world.json");
        WorldFixture.Write(file, Selection(), Identity(), Save, Fog);
        return file;
    }

    static void Edit(string path, string oldText, string newText)
    {
        string s = File.ReadAllText(path);
        if (!s.Contains(oldText)) throw new Exception("Missing fixture text " + oldText);
        File.WriteAllText(path, s.Replace(oldText, newText));
    }

    static void ChangeWorld(string path, string oldText, string newText)
    {
        // Rebind the replica to the tampered world. File-level hashes alone
        // cannot reject malformed data from an authenticated peer.
        string before = WorldFixture.Hash(path);
        Edit(path, oldText, newText);
        Edit(path + Suffix, before, WorldFixture.Hash(path));
    }

    static void Adapter(string path, SessionManifest identity)
    {
        if (!identity.Matches(Manifest(path))) throw new Exception("Validator received the wrong manifest");
        ++accepted;
        identity.Map = 0; // the adapter cannot alter the actual session manifest
    }

    static WorldFiles Open()
    {
        return new WorldFiles(Root, Selection(), Identity(), Save, Fog, Adapter);
    }

    static void InvalidPair(Action<string> change, string label)
    {
        string path = Pair();
        change(path);
        var before = Manifest(path);
        int count = accepted;
        using (var batch = Open())
        {
            Reject<InvalidDataException>(() => batch.StageHost(path), label);
            if (!before.Matches(Manifest(path)) || accepted != count || File.Exists(batch.WorldPath) ||
                File.Exists(batch.WorldPath + Suffix))
                throw new Exception("Failed pair was exposed to adapter, left behind or mutated");
        }
    }

    static void InvalidWorld(string from, string to, string label)
    {
        InvalidPair(f => ChangeWorld(f, from, to), label);
    }

    static void ObjectPair(string path)
    {
        ChangeWorld(path, "\"units\":[]", "\"units\":[" + Unit + "]");
        Edit(path + Suffix, "\"Objects\":[]", "\"Objects\":[" + State + "]");
    }

    static void CrewPair(string path)
    {
        ObjectPair(path);
        ChangeWorld(path, "\"citizens\":[]", "\"citizens\":[{\"referenceId\":53,\"objectId\":33,\"isGhostCitizen\":true," +
            "\"parentReferenceId\":0,\"workerPlaceReference\":0,\"rootUnitReferecneId\":73}]");
        ChangeWorld(path, "\"ghostCitizenReferences\":[]",
            "\"ghostCitizenReferences\":[{\"HolderReferenceId\":73,\"CitizenReferenceId\":53}]");
    }

    static void Validation()
    {
        Reject<ArgumentNullException>(() => new WorldFiles(Root, Selection(), Identity(), Save, Fog, null),
            "mandatory local schema validator");
        Reject<InvalidDataException>(() => new WorldFiles("relative", Selection(), Identity(), Save, Fog, Adapter),
            "relative staging root");
        Reject<InvalidDataException>(() => new WorldFiles(Root, Selection(), Identity(), Save, 0, Adapter),
            "no local visibility size");
        var blank = Identity();
        blank.ContentHash = new string('0', 64);
        Reject<InvalidDataException>(() => new WorldFiles(Root, Selection(), blank, Save, Fog, Adapter),
            "missing local content fingerprint");
        InvalidWorld("\"format\":1", "\"format\":2", "wrong wire version");
        InvalidWorld("\"worldEpoch\":1", "\"worldEpoch\":42", "wire epoch is separate from session epoch");
        InvalidWorld(new string('A', 64), new string('F', 64), "different game");
        InvalidWorld(new string('B', 64), new string('F', 64), "wrong field contract");
        InvalidWorld("\"missionIndex\":-119", "\"missionIndex\":115", "map mismatch");
        InvalidWorld("\"difficultyIndex\":5", "\"difficultyIndex\":0", "difficulty mismatch");
        InvalidWorld("\"saveVersion\":14", "\"saveVersion\":13", "save schema mismatch");
        InvalidWorld("\"mapSeed\":381", "\"mapSeed\":382", "seed mismatch");
        InvalidWorld("\"activePerks\":[2,8]", "\"activePerks\":[2,2]", "perk mismatch");
        InvalidWorld("\"waveUnitsHealthIncrease\":false", "\"waveUnitsHealthIncrease\":true", "endless rule mismatch");
        InvalidWorld("\"serializedMissionConfig\":null", "\"serializedMissionConfig\":\"custom\"", "no network mission override");
        InvalidWorld("\"sandboxOverrideSaveData\":null", "\"sandboxOverrideSaveData\":{}", "no unauthorized sandbox override");
        InvalidWorld("\"fogMapStatic\":[0,0,0,0]", "\"fogMapStatic\":[1,0]", "local grid size mismatch");
        InvalidWorld("\"biomMapEnemy\":[0,0]", "\"biomMapEnemy\":[1]", "terrain dimensions differ");
        InvalidWorld("\"units\":[]", "\"units\":null", "missing loader array");
        InvalidWorld("\"units\":[]", "\"units\":[],\"\\u0075nits\":[]", "duplicate escaped field");
        InvalidWorld("\"units\":[]", "\"units\":[],\"extension\":{\"$type\":\"Loader\"}", "nested type injection");
        InvalidWorld("\"units\":[]", "\"units\":[],\"extension\":1e900", "nonfinite float");
        InvalidWorld("\"units\":[]", "\"units\":[],\"extension\":" + new string('[', 35) + new string(']', 35),
            "nested data limit");
        InvalidWorld("\"units\":[]", "\"units\":[" + Unit + "," + Unit + "]", "duplicate saved identity");
        InvalidWorld("\"buildingQueue\":[]", "\"buildingQueue\":[11]", "bad queue target");
        InvalidWorld("\"unitQueueCommands\":[]", "\"unitQueueCommands\":[{\"referenceId\":73,\"commands\":[]}]",
            "missing command owner");
        InvalidWorld("\"pickableResourcesSaveData\":[]", "\"pickableResourcesSaveData\":[{}]", "wrong pickup count");
        InvalidWorld("\"units\":[]", "\"units\":[],\"blob\":\"" + new string('X', 50001) + "\"",
            "oversized literal rejected before JSON parsing");
        InvalidPair(f => { CrewPair(f); ChangeWorld(f, "\"isGhostCitizen\":true", "\"isGhostCitizen\":false"); },
            "released citizen still in crew");
        InvalidPair(f => { CrewPair(f); ChangeWorld(f, "\"HolderReferenceId\":73", "\"HolderReferenceId\":55"); },
            "unknown crew holder");
        InvalidPair(f => Edit(f + Suffix, WorldFixture.Hash(f), new string('F', 64)), "substituted replica");
        InvalidPair(f => Edit(f + Suffix, "\"Visible\":[0,0,0,0]", "\"Visible\":[1]"), "replica grid length");
        InvalidPair(f => Edit(f + Suffix, "\"Visible\":[0,0,0,0]", "\"Visible\":[0,0,0,0.1]"), "noninteger fog");
        InvalidPair(f => Edit(f + Suffix, "\"Objects\":[]", "\"Objects\":[" + State + "]"), "object absent from world");
        InvalidPair(f => { ObjectPair(f); Edit(f + Suffix, "\"ObjectId\":11", "\"ObjectId\":22"); }, "wrong object prefab");
        InvalidPair(f => { ObjectPair(f); Edit(f + Suffix, State, State + "," + State); }, "duplicate presentation object");
        InvalidPair(f => { ObjectPair(f); Edit(f + Suffix, "\"BarFill\":0.5", "\"BarFill\":2"); }, "invalid health ratio");
        InvalidPair(f => { ObjectPair(f); Edit(f + Suffix, "\"X\":-1", "\"X\":1e39"); }, "position out of finite single range");
        foreach (string name in new[] { "Spells", "Commands", "Campaign" })
            InvalidPair(f => Edit(f + Suffix, "\"" + name + "\":\"", "\"" + name + "\":\"?"), "corrupt " + name);
        InvalidPair(f => File.AppendAllText(f + Suffix, "{}"), "trailing replica data");
        InvalidPair(f => File.AppendAllText(f, "{}"), "trailing world data");
        InvalidPair(f => File.WriteAllBytes(f, new byte[] { 0xff, 0xfe }), "malformed UTF-8");
        InvalidPair(f => File.WriteAllBytes(f, new byte[0]), "empty world");
        InvalidPair(f => {
            using (var handle = File.OpenWrite(f + Suffix)) handle.SetLength(BootstrapWire.MaxFileBytes + 1L);
        }, "oversized replica");
    }

    static void Lifetime()
    {
        string source = Pair();
        CrewPair(source);
        var m = Manifest(source);
        string output;
        var selection = Selection();
        var identity = Identity();
        using (var batch = new WorldFiles(Root, selection, identity, Save, Fog, Adapter))
        {
            output = batch.WorldPath;
            selection.Map = 0;
            identity.SchemaHash = "";
            Reject<InvalidOperationException>(() => batch.VerifyForLoad(m), "cannot load before validation");
            batch.StageHost(source);
            Check(m.Matches(Manifest(output)), "host stages exact copies of a valid crew and presentation pair");
            Reject<InvalidOperationException>(() => batch.StageHost(source), "cannot stage twice");
            batch.Validate(output, m);
            batch.VerifyForLoad(m);
            Check(accepted == 1 && m.Map == -119, "frozen inputs, isolated callback and identical pair reuse");
            var wrong = Manifest(source);
            wrong.Epoch++;
            Reject<InvalidDataException>(() => batch.VerifyForLoad(wrong), "stale session epoch");
            wrong = Manifest(source);
            wrong.ContentHash = new string('F', 64);
            Reject<InvalidDataException>(() => batch.VerifyForLoad(wrong), "wrong content fingerprint");
            Reject<InvalidDataException>(() => batch.Validate(source, m), "host rejects original path as staging path");
            File.AppendAllText(output, " ");
            Reject<InvalidDataException>(() => batch.VerifyForLoad(m), "file changed between validation and load");
            Reject<InvalidDataException>(() => batch.VerifyForLoad(Manifest(output)), "cannot repin changed file");
            File.WriteAllBytes(output, File.ReadAllBytes(source));
            File.WriteAllText(output + ".other", "unrelated");
        }
        Check(!File.Exists(output) && !File.Exists(output + Suffix) && File.ReadAllText(output + ".other") == "unrelated",
            "host removes only owned files");
        using (var batch = Open())
        {
            batch.StageHost(source);
            output = batch.WorldPath;
            File.WriteAllText(output, "foreign");
        }
        Check(File.ReadAllText(output) == "foreign", "external replacement is not deleted on host exit");
        using (var batch = Open())
        {
            Check(output != batch.WorldPath, "same epoch gets independent paths");
            File.WriteAllText(batch.WorldPath + Suffix, "foreign");
            Reject<IOException>(() => batch.StageHost(source), "refuse overwrite");
            Check(!File.Exists(batch.WorldPath) && File.ReadAllText(batch.WorldPath + Suffix) == "foreign",
                "partial host copy cleanup preserves collision");
        }
        using (var batch = new WorldFiles(Root, Selection(), Identity(), Save, Fog,
            (path, local) => { throw new InvalidDataException("Unknown native field"); }))
        {
            Reject<InvalidDataException>(() => batch.StageHost(source), "local native schema check can veto host");
            Check(!File.Exists(batch.WorldPath) && !File.Exists(batch.WorldPath + Suffix), "no failed host files");
        }
        Check(Manifest(source).Matches(m), "source pair untouched after all lifetime tests");
        var previous = Open();
        File.WriteAllText(previous.WorldPath, "prior run");
        using (var next = Open()) next.StageHost(source);
        Check(File.ReadAllText(previous.WorldPath) == "prior run", "unknown old generation untouched");
        previous.Dispose();
        previous.Dispose();
        Check(File.ReadAllText(previous.WorldPath) == "prior run", "unverified path is never cleaned");
        Reject<ObjectDisposedException>(() => previous.VerifyForLoad(m), "disposed verifier cannot be reused");
    }

    // Exercise Core's exact .partial-GUID rename and receipt code. Delivery
    // here uses in-memory packet queues, without a native game process.
    static void Transfer(bool reject,bool binary=false)
    {
        string source = Pair();
        if(binary)WorldFixture.AsBinary(source,Selection());
        else ObjectPair(source);
        string guestPath;
        var m = Manifest(source);
        var wire = new Queue<Action>();
        bool guestChecked = false;
        var reader=binary?new BinaryFixture():null;
        WorldFiles target=null;
        using (var host = binary?new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader):Open())
        using (var guest = new WorldFiles(Root, Selection(), Identity(), Save, Fog, (path, manifest) => {
            guestChecked = Path.GetFileName(path).StartsWith("world.json.partial-", StringComparison.Ordinal);
            if (reject) throw new InvalidDataException("Endpoint-specific schema failure");
            if(binary)
            {
                Check(target.OfferedDirectory(path,manifest,false,730)==target.DirectoryFacts,
                    "the locked partial owns the offer");
                Reject<InvalidOperationException>(()=>target.OfferedDirectory(path,manifest,true,730),"wrong side");
                Reject<InvalidOperationException>(()=>target.OfferedDirectory(path,manifest,false,731),"wrong capture tick");
                Reject<InvalidOperationException>(()=>target.OfferedDirectory(source,manifest,false,730),"wrong pair path");
                var stale=Manifest(source);
                stale.Epoch++;
                Reject<InvalidOperationException>(()=>target.OfferedDirectory(path,stale,false,730),"foreign map epoch");
                Reject<InvalidOperationException>(()=>target.Validate(path,manifest),"nested offer");
            }
            Adapter(path, manifest);
        },reader))
        {
            target=guest;
            host.StageHost(source);
            guestPath = guest.WorldPath;
            Reject<InvalidDataException>(() => guest.Validate(source, m), "guest rejects arbitrary source");
            Reject<InvalidDataException>(() => guest.Validate(guestPath + ".partial-..", m), "guest rejects unowned partial path");
            BootstrapExchange sender = null, receiver = null;
            double now = 0;
            using (sender = new BootstrapExchange(true, m, host.WorldPath, host.Validate,
                (channel, bytes) => wire.Enqueue(() => receiver.Receive(channel, bytes, now)), () => 0))
            using (receiver = new BootstrapExchange(false, Identity(), guestPath, guest.Validate,
                (channel, bytes) => wire.Enqueue(() => sender.Receive(channel, bytes, now)), () => 0))
            {
                sender.Connected(now);
                receiver.Connected(now);
                Action run = () => {
                    for (int i = 0; i < 200 && (!sender.Complete || !receiver.Complete); ++i)
                    {
                        now += 0.02;
                        sender.Tick(now);
                        receiver.Tick(now);
                        while (wire.Count > 0) wire.Dequeue()();
                    }
                };
                if (reject) Reject<InvalidDataException>(run, "validator vetoes remote offer before receipt");
                else
                {
                    run();
                    Check(sender.Complete && receiver.Complete && guestChecked, "p103 paired transfer and staging confirmed");
                    guest.VerifyForLoad(receiver.Manifest);
                    host.VerifyForLoad(sender.Manifest);
                    Check(Manifest(guestPath).Matches(m), "guest published exact pair");
                    string receipt = File.ReadAllText(guestPath + ".received");
                    if(binary)
                    {
                        var view=guest.Baseline;
                        var facts=guest.DirectoryFacts;
                        Reject<InvalidOperationException>(()=>guest.OfferedDirectory(guestPath,m,false,730),"expired offer");
                        Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(730,view,facts),"no read locks");
                        guest.WithVerifiedPair(m,(file,tick)=>{
                            guest.CheckGuestLoad(tick,view,facts);
                            Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(tick,host.Baseline,facts),"foreign display");
                            Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(tick,view,host.DirectoryFacts),"foreign directory");
                            Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(tick+1,view,facts),"wrong load tick");
                            Reject<InvalidOperationException>(()=>guest.WithVerifiedPair(m,(p,t)=>{}),"nested load");
                            File.WriteAllText(file+".received","stale");
                            Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(tick,view,facts),"receipt changed while rebuilding");
                            File.WriteAllText(file+".received",receipt);
                            guest.CheckGuestLoad(tick,view,facts);
                        });
                        Reject<InvalidOperationException>(()=>guest.CheckGuestLoad(730,view,facts),"released load");
                    }
                    File.WriteAllText(guestPath + ".received", "stale");
                    Reject<InvalidDataException>(() => guest.VerifyForLoad(m), "guest rejects stale receipt");
                    File.WriteAllText(guestPath + ".received", receipt);
                    guest.VerifyForLoad(m);
                }
            }
            if (reject)
            {
                Check(guestChecked && Directory.GetFiles(Path.GetDirectoryName(guestPath)).Length == 0,
                    "Core cleaned failed guest partial without receipt");
                Reject<InvalidOperationException>(() => guest.VerifyForLoad(m), "rejected world never becomes loadable");
            }
        }
        Check(!Directory.Exists(Path.GetDirectoryName(guestPath)) && m.Matches(Manifest(source)),
            "only this transfer's scratch directory and files released");
    }

    sealed class BinaryFixture : INativeWorldReader
    {
        internal int Fault;
        public NativeSaveFacts ReadVerifiedWorld(Stream input,SessionManifest manifest,int[] frozenExplored,
            Action<int,float,float,float,float> unit)
        {
            if(input.CanWrite || input.Position!=0 || manifest.Epoch!=42)throw new Exception("decoder contract");
            manifest.Map=123;
            if(Fault!=12)unit(42,Fault==13?3.25f:3,Fault==14?0:1,Fault==15?5:4,Fault==16?99:100);
            if(Fault==17 || Fault==18)unit(Fault==17?42:73,3,1,4,100);
            return WorldFixture.Read(input,Selection().Options.Perks,Fault);
        }
    }
    static void BinaryPairs()
    {
        string source=Pair();
        WorldFixture.AsBinary(source,Selection());
        var reader=new BinaryFixture();
        using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
        {
            Reject<InvalidOperationException>(()=>{var value=files.FrozenTick;},"no frame before verification");
            files.StageHost(source);
            files.VerifyForLoad(Manifest(source));
            Check(files.FrozenTick==730,"verified frame bound to binary pair");
            files.WithVerifiedPair(Manifest(source),(path,tick)=>{
                Check(path==files.WorldPath && tick==730,"verified pair consumption");
                foreach(string file in new[]{path,path+Suffix})
                    Reject<IOException>(()=>{using(File.OpenWrite(file)){}}, "pair remains locked during load");
            });
            Check(WorldFixture.Hash(files.WorldPath)==WorldFixture.Hash(source),"binary world and replica staged unchanged");
        }
        foreach(string bad in new[]{"-1","1.5","18446744073709551615","18446744073709551616","null","\"730\"",
            "730,\"FrozenTick\":730","730,\"Extra\":2"})
        {
            string path=Pair();
            WorldFixture.AsBinary(path,Selection());
            Edit(path+Suffix,"\"FrozenTick\":730","\"FrozenTick\":"+bad);
            using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
                Reject<InvalidDataException>(()=>files.StageHost(path),"invalid tick "+bad);
        }
        foreach(string key in new[]{"\"Format\":6","\"Epoch\":42","\"Revision\":19","\"FrozenTick\":730"})
        {
            string path=Pair();
            WorldFixture.AsBinary(path,Selection());
            Edit(path+Suffix,key,key.Contains("Tick") ? "\"Wrong\":730" : key+"1");
            using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
                Reject<InvalidDataException>(()=>files.StageHost(path),"wrong frozen envelope "+key);
        }
        for(int i=1;i<=18;i++)
        {
            reader.Fault=i;
            using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
                Reject<InvalidDataException>(()=>files.StageHost(source),"native contract mismatch "+i);
        }
        using(var files=Open())Reject<InvalidDataException>(()=>files.StageHost(source),"no binary fallback for JSON reader");
        reader.Fault=0;
        using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
            Reject<InvalidDataException>(()=>files.StageHost(Pair()),"no JSON fallback for binary reader");
    }

    static void FrozenPairs()
    {
        var reader=new BinaryFixture();
        var bytes=WorldFixture.Binary();
        NativeSaveFacts facts;
        using(var input=new MemoryStream(bytes))facts=WorldFixture.Read(input,Selection().Options.Perks,0);
        foreach(ulong tick in new[]{0UL,730UL,ulong.MaxValue-1})
        {
            using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
            {
                var baseline=WorldFixture.Baseline();
                baseline.Objects[0].BarFill=null;
                baseline.Objects[0].Disabled=true;
                baseline.Objects[0].AttackTimer=1.25f;
                files.StageFrozen(bytes,facts,baseline,tick);
                baseline.Objects[0].Health=1;
                baseline.Visible[2]=0;
                var value=files.Baseline;
                Check(files.FrozenTick==tick && files.DirectoryFacts.Same(facts) && value.Objects[0].Health==100 &&
                    value.Objects[0].Disabled && value.Objects[0].AttackTimer==1.25f && !value.Objects[0].BarFill.HasValue &&
                    value.Visible[2]==1 && value.Explored[0]==1 && value.Commands.PickableCount==0 && value.Spells!=null,
                    "frozen native pair roundtrip "+tick);
                Reject<InvalidOperationException>(()=>files.StageFrozen(bytes,facts,baseline,tick),"no second generation");
            }
        }
        foreach(string fault in new[]{"unit","duplicate","health","negative","position","bar","commands","grid","spells","pickups","id","side"})
        {
            using(var files=new WorldFiles(Root,Selection(),Identity(),Save,Fog,Adapter,reader))
            {
                var baseline=WorldFixture.Baseline();
                var captured=facts;
                if(fault=="unit")baseline.Objects=new MapReplica.Visual[0];
                if(fault=="duplicate")baseline.Objects=new[]{baseline.Objects[0],baseline.Objects[0]};
                if(fault=="health")baseline.Objects[0].Health=float.NaN;
                if(fault=="negative")baseline.Objects[0].Health=-1;
                if(fault=="position")baseline.Objects[0].X=10001;
                if(fault=="bar")baseline.Objects[0].BarFill=1.01f;
                if(fault=="commands")baseline.Commands=null;
                if(fault=="grid")baseline.Explored=new int[3];
                if(fault=="spells")baseline.Spells=null;
                if(fault=="pickups")baseline.Commands.PickableCount=1;
                if(fault=="id")baseline.Objects[0].ObjectId++;
                if(fault=="side")captured=new NativeSaveFacts(Save,-119,5,381,Fog,false,Selection().Options.Perks,
                    new int[0],new[]{new NativeSaveFacts.Entity(42,"units",17,true,1)});
                int before=accepted;
                Action stage=()=>files.StageFrozen(bytes,captured,baseline,730);
                if(fault=="health")Reject<ArgumentException>(stage,"non-finite baseline");
                else Reject<InvalidDataException>(stage,"bad frozen baseline "+fault);
                Check(accepted==before && !File.Exists(files.WorldPath) && !File.Exists(files.WorldPath+Suffix),
                    "no publication or leftover "+fault);
            }
        }
    }

    static void Main()
    {
        Console.WriteLine("Runtime " + Environment.Version);
        Lifetime();
        BinaryPairs();
        FrozenPairs();
        Validation();
        Transfer(false);
        Transfer(true);
        Transfer(false,true);
        Console.WriteLine("Checks passed " + checks);
    }
}

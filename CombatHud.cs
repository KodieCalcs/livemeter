using System.Globalization;
using System.Text.RegularExpressions;

namespace LiveMeter;

/// <summary>Major move counts are animator activations joined to known skill IDs, not damage-hit counts.</summary>
sealed class CombatHud
{
    sealed class Entry
    {
        public string Owner, Name = ""; public double T; public bool LiveSwitch, LiveAction;
        public OverlayCatalog.Skill Early;
        public int ConfigSkill;
        public Dictionary<int, int> Hits = new();
    }
    sealed record HitRow(string Owner, string Target, string Agent, int Skill, double T, string Tags, string Sequence, string Element, double ForcedDisorder);
    sealed record Anchor(string Target, double T);
    readonly Dictionary<string, SortedDictionary<double, Entry>> entries = new(StringComparer.OrdinalIgnoreCase);
    readonly List<HitRow> hits = new();
    readonly Dictionary<string,string> ownerAgents=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,(string owner,int skill,double t)> hints = new();
    Dictionary<string,int> hintColumns;
    readonly HashSet<string> hitKeys = new();
    readonly Dictionary<string, Anchor> anchors = new();
    Dictionary<string, int> eventColumns;
    readonly SortedDictionary<double,(string owner,string previous)> control = new();
    long revision, built = -1;
    List<(Entry entry, string agent, OverlayCatalog.Skill skill, int id)> casts = new();
    List<OverlayFeed.Row> counters = new();
    HashSet<string> extraCounters=new();
    public void ConfigureCounters(IEnumerable<string> keys)
    {
        keys??=Array.Empty<string>();if(extraCounters.SetEquals(keys))return;
        var next=keys.Where(OverlayCatalog.AvailableCounters.ContainsKey).ToHashSet();
        if(!extraCounters.SetEquals(next)){extraCounters=next;revision++;}
    }
    public void Clear() { control.Clear(); entries.Clear(); ownerAgents.Clear(); hits.Clear(); hints.Clear(); hintColumns=null; hitKeys.Clear(); anchors.Clear(); casts.Clear(); counters.Clear(); eventColumns = null; revision++; built = -1; }
    static bool Number(string s, out double n) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n);

    public void Event(string line)
    {
        var f = line.Split('\t');
        if (f[0] == "elapsed_ms") { eventColumns = f.Select((n,i)=>(n,i)).ToDictionary(x=>x.n,x=>x.i); return; }
        if (eventColumns == null) return;
        string Cell(string name) => eventColumns.TryGetValue(name,out int i) && i < f.Length ? f[i] : "";
        bool parry = Cell("trigger") == "2" && Cell("name") == "-AidAttack_Parry_Avatar_Multi";
        bool knownZeroInput=Cell("trigger")=="0" && OverlayCatalog.AnimatorAliases.Keys.Any(code=>Cell("name").StartsWith(code+"_",StringComparison.Ordinal));
        if ((Cell("trigger") != "1" && !parry && !knownZeroInput) || !Number(Cell("elapsed_ms"), out var ms)) return;
        string owner = Cell("owner").ToLowerInvariant(); double t = ms / 1000;
        if (!entries.TryGetValue(owner,out var timeline)) entries[owner] = timeline = new();
        if(Cell("name").Length>0 && timeline.Values.Any(e=>e.LiveAction && e.Name==Cell("name") && Math.Abs(e.T-t)<.05))return;
        if (!timeline.TryGetValue(t,out var entry)) { timeline[t] = entry = new Entry { Owner=owner, T=t }; revision++; }
        // A first Ultimate bullet can share the root event's exact timestamp.
        // Keep the activation marker rather than overwriting it with its phase name.
        if(entry.Name.EndsWith("_ExQTE",StringComparison.Ordinal) && Cell("name").StartsWith(entry.Name+"_",StringComparison.Ordinal))return;
        if (Cell("name").Length > 0 && entry.Name != Cell("name")) { entry.Name = Cell("name"); entry.Early=EarlyInput(entry.Name); revision++; }
    }
    public void Config(string line)
    {
        var f=line.Split('\t');
        if(f[0]=="elapsed_ms") {hintColumns=f.Select((n,i)=>(n,i)).ToDictionary(p=>p.n,p=>p.i);return;}
        if(hintColumns==null)return;
        string Cell(string name)=>hintColumns.TryGetValue(name,out int i) && i<f.Length?f[i]:"";
        if(!Number(Cell("elapsed_ms"),out var ms) || !int.TryParse(Cell("skillId"),out int id) ||
           !OverlayCatalog.Skills.TryGetValue(id,out var skill))return;
        AddConfig(Cell("arg2"),id,ms);
    }
    void AddConfig(string rawOwner,int id,double ms)
    {
        if(!OverlayCatalog.Skills.TryGetValue(id,out var skill))return;
        string owner=rawOwner.ToLowerInvariant();if(owner.Length==0 || owner=="0x0")return;
        string key=owner+":"+ms.ToString("R",CultureInfo.InvariantCulture)+":"+id;
        if(hints.TryAdd(key,(owner,id,ms/1000)))revision++;
        // A valid direct-input config can be the first record for this owner. Do not require an animator name.
        double t=ms/1000;
        if(skill.InputMode=="direct"){
            if(!entries.TryGetValue(owner,out var timeline))entries[owner]=timeline=new();
            if(!timeline.Values.Any(e=>e.Name!="@ConfigInputStart" && e.Name.Length>0 && e.T<=t+.05 && t-e.T<5)){
                var previous=timeline.Values.LastOrDefault(e=>e.Name=="@ConfigInputStart" && e.ConfigSkill==id && e.T<=t && t-e.T<1);
                if(previous!=null)timeline.Remove(previous.T);
                timeline[t]=new Entry{Owner=owner,T=t,Name="@ConfigInputStart",Early=skill,ConfigSkill=id};revision++;
            }
        }
    }
    void AddParry(string owner,double t,bool live)
    {
        if(!entries.TryGetValue(owner,out var timeline))entries[owner]=timeline=new();
        var existing=timeline.Values.FirstOrDefault(e=>e.Name=="@DefensiveAssistStart" && Math.Abs(e.T-t)<.25);
        foreach(var old in timeline.Values.Where(e=>e.Name=="@SwitchStart" && Math.Abs(e.T-t)<.25).ToList()) {timeline.Remove(old.T);revision++;}
        if(existing!=null && (!live || existing.LiveSwitch))return;
        if(existing!=null)timeline.Remove(existing.T);
        timeline[t]=new Entry{Owner=owner,T=t,Name="@DefensiveAssistStart",LiveSwitch=live};revision++;
    }
    public void State(string[] f)
    {
        if(f.Length<12)return;
        if(f[1]=="identity_live" && int.TryParse(f[5],out var identityId) && OverlayCatalog.Agents.TryGetValue(identityId,out var identityProfile))
        {ownerAgents[f[2].ToLowerInvariant()]=identityProfile.Name;revision++;return;}
        if(f[1]=="config_live" && Number(f[0],out var configMs) && int.TryParse(f[5],out var configId)){AddConfig(f[2],configId,configMs);return;}
        if(f[1]=="ultimate_live" && Number(f[0],out var ultimateMs))
        {
            string owner=f[2].ToLowerInvariant();double t=ultimateMs/1000;
            if(!entries.TryGetValue(owner,out var timeline))entries[owner]=timeline=new();
            if(!timeline.Values.Any(e=>e.Name=="@UltimateStart" && Math.Abs(e.T-t)<.05))
            {timeline[t]=new Entry{Owner=owner,T=t,Name="@UltimateStart",LiveAction=true};revision++;}
            return;
        }
        if(f[1]=="action_live" && Number(f[0],out var actionMs))
        {
            string owner=f[2].ToLowerInvariant();double t=actionMs/1000;
            if(!entries.TryGetValue(owner,out var timeline))entries[owner]=timeline=new();
            foreach(var old in timeline.Values.Where(e=>e.Name==f[11] && Math.Abs(e.T-t)<.05).ToList())timeline.Remove(old.T);
            timeline[t]=new Entry{Owner=owner,T=t,Name=f[11],Early=EarlyInput(f[11]),LiveAction=true};revision++;return;
        }
        if(f[1]=="ztag" && f[5]=="add" && EarlyInput(f[11]+"_Normal") is {} identity)
        { if(ownerAgents.GetValueOrDefault(f[2])!=identity.Agent){ownerAgents[f[2]]=identity.Agent;revision++;} }
        if((f[1] is "swin" or "swin_live" or "parry_live") && Number(f[0],out var switchMs))
        {
            string owner=f[2].ToLowerInvariant();double t=switchMs/1000;
            bool live=f[1]!="swin";
            bool hasAid=int.TryParse(f[5],out var aid);
            // CoAttackStartAction (e.g. Yuzuha_MapleScar index70) summons a teammate,
            // not a transfer of player control. A null outgoing owner is a return/cleanup callback.
            string typeCell=f[11].Split(' ').FirstOrDefault(v=>v.StartsWith("switchtype="));
            bool hasType=int.TryParse(typeCell?.Split('=')[1] ?? (f[1]=="swin"?f[6]:""),out int switchType);
            bool coAttack=hasType ? switchType==4 : hasAid && aid==70;
            string other=f[3].ToLowerInvariant();
            if(coAttack && control.Count==0 && other.Length>0 && other!="0x0")
            {control[t]=(other,other);revision++;}
            if(!coAttack && other.Length>0 && other!="0x0")
            {if(!control.TryGetValue(t,out var oldControl) || oldControl!=(owner,other)){control[t]=(owner,other);revision++;}}
            bool parry=!coAttack && (f[1]=="parry_live" || (hasAid && aid is 50 or 51));
            if(parry){AddParry(owner,t,live);return;}
            if(coAttack || other.Length==0 || other=="0x0" || (hasAid && aid>=0))return;
            if(!f[11].Split(' ').Contains("qte=0") || !f[11].Split(' ').Contains("special=0") || !f[11].Split(' ').Contains("mode=0"))return;
            if(!entries.TryGetValue(owner,out var timeline))entries[owner]=timeline=new();
            if(timeline.Values.Any(e=>e.Name=="@DefensiveAssistStart" && Math.Abs(e.T-t)<.25))return;
            var duplicate=timeline.Values.FirstOrDefault(e=>e.Name=="@SwitchStart" && Math.Abs(e.T-t)<.25);
            if(duplicate!=null && (!live || duplicate.LiveSwitch))return;
            if(duplicate!=null)timeline.Remove(duplicate.T);
            if(!timeline.ContainsKey(t)){timeline[t]=new Entry{Owner=owner,T=t,Name="@SwitchStart",LiveSwitch=live};revision++;}
        }
        if(f[1]=="modA" && f[11]=="WitchModifier_ParryAid" && Number(f[0],out var startMs))
            AddParry(f[3].ToLowerInvariant(),startMs/1000,false);

        if (f.Length < 12 || f[1] != "modA" || !Regex.IsMatch(f[11], @"^AbnormalBuff_\d+$") || !Number(f[0],out var ms)) return;
        // Native anomaly attachments corroborate a DoT's first proc; later damage ticks do not count again.
        anchors[f[2]+":"+f[0]] = new(f[3].ToLowerInvariant(), ms/1000); revision++;
    }
    public void Hit(string agent, string owner, string target, string property, int skill, string tags, double capture, string sequence, string element = "", double forcedDisorder = 0)
    {
        if (!hitKeys.Add(sequence)) return;
        if (skill <= 0) skill = OverlayCatalog.PropertyId(property);
        hits.Add(new(owner.ToLowerInvariant(),target.ToLowerInvariant(),agent,skill,capture,tags,sequence,element,forcedDisorder)); revision++;
    }
    bool ControlledAt(string owner,double t)
    {
        var previous=control.LastOrDefault(p=>p.Key<=t+.001);
        if(previous.Value.owner!=null)return previous.Value.owner==owner;
        // The first actual control transfer also identifies who was controlled before it.
        return control.Count==0 || control.First().Value.previous==owner;
    }
    void Rebuild()
    {
        if (built == revision) return; built = revision;
        casts.Clear(); counters.Clear();
        foreach(var timeline in entries.Values)
            foreach(var e in timeline.Values.Where(e=>e.Name=="@ConfigInputStart" && timeline.Values.Any(other=>other.Name.Length>0 && !other.Name.StartsWith("@Config") && other.T<=e.T+.05 && e.T-other.T<5)).ToList())timeline.Remove(e.T);

        foreach (var timeline in entries.Values) foreach (var e in timeline.Values) e.Hits.Clear();
        // Successful parries can have no damage/config row; the native parry marker is sufficient.
        foreach(var timeline in entries.Values)
        {
            string owner=timeline.Values.First().Owner;
            string agent=ownerAgents.GetValueOrDefault(owner) ?? hits.Where(h=>h.Owner==owner).Select(h=>OverlayCatalog.Skills.GetValueOrDefault(h.Skill)?.Agent)
                .Concat(hints.Values.Where(h=>h.owner==owner).Select(h=>OverlayCatalog.Skills[h.skill].Agent))
                .Concat(timeline.Values.Where(e=>e.Name is not ("-AidAttack_Parry_Avatar_Multi" or "@DefensiveAssistStart")).Select(e=>e.Early?.Agent))
                .Concat(hits.Where(h=>h.Owner==owner).Select(h=>h.Agent))
                .FirstOrDefault(a=>!string.IsNullOrEmpty(a) && OverlayCatalog.Agents.Values.Any(p=>p.Name==a));
            foreach(var e in timeline.Values.Where(e=>e.Name is "-AidAttack_Parry_Avatar_Multi" or "@DefensiveAssistStart"))
                e.Early=new("Defensive Assist","DefensiveAssist",agent ?? "",false,"direct");
            foreach(var e in timeline.Values.Where(e=>e.Name=="@UltimateStart"))
                e.Early=new("Ultimate","Ultimate",agent ?? "",false,"direct");
            foreach(var e in timeline.Values.Where(e=>e.Name=="@SwitchStart"))
                e.Early=new("Switch","Switch",agent ?? "",false,"direct");
        }
        var timelines = entries.ToDictionary(k=>k.Key,k=>k.Value.Values.ToArray(),StringComparer.OrdinalIgnoreCase);
        var hitTimelines=timelines.ToDictionary(p=>p.Key,p=>p.Value.Where(e=>e.Name!="@ConfigInputStart").ToArray(),StringComparer.OrdinalIgnoreCase);
        var namedTimelines=timelines.ToDictionary(p=>p.Key,p=>p.Value.Where(e=>e.Name.Length>0).ToArray(),StringComparer.OrdinalIgnoreCase);
        Entry NamedAt(string owner,double t)
        {
            if(!namedTimelines.TryGetValue(owner,out var states))return null;
            int lo=0,hi=states.Length-1,found=-1;
            while(lo<=hi) {int mid=(lo+hi)/2;if(states[mid].T<=t){found=mid;lo=mid+1;}else hi=mid-1;}
            if(found+1<states.Length && states[found+1].T-t<=.05)return states[found+1];
            return found>=0 && t-states[found].T<5 ? states[found] : null;
        }
        foreach (var hit in hits)
        {
            if (hit.Tags.Split('|').Contains("Buff") || hit.Tags.Split('|').Contains("Abloom") || hit.Skill <= 0 || !hitTimelines.TryGetValue(hit.Owner,out var states)) continue;
            int lo=0, hi=states.Length-1, found=-1;
            while (lo<=hi) { int mid=(lo+hi)/2; if (states[mid].T<=hit.T) { found=mid;lo=mid+1; } else hi=mid-1; }
            if (found>=0) { var e=states[found];e.Hits[hit.Skill]=e.Hits.GetValueOrDefault(hit.Skill)+1; }
        }
        var activeTeam=hits.Select(h=>h.Skill/1000).Concat(hits.Select(h=>OverlayCatalog.Agents.Values.FirstOrDefault(a=>a.Name.Equals(h.Agent,StringComparison.OrdinalIgnoreCase))?.Id ?? 0));
        var allowedMoves=OverlayCatalog.MovesForTeam(activeTeam);
        allowedMoves=allowedMoves.Concat(extraCounters).ToHashSet();
        var counterById=allowedMoves.Where(OverlayCatalog.AvailableCounters.ContainsKey).Select(k=>OverlayCatalog.AvailableCounters[k])
            .SelectMany(m=>m.Ids.Select(id=>(id,move:m))).GroupBy(p=>p.id).ToDictionary(g=>g.Key,g=>g.Select(p=>p.move).ToArray());
        var count = new Dictionary<string,(string agent,OverlayCatalog.Move move,int n)>();
        var countedMoves=new HashSet<(string key,string owner,double start)>();
        var pyroisSequences=new Dictionary<string,Entry>();
        foreach (var profile in hits.Select(h=>h.Skill/1000).Distinct().Where(id=>OverlayCatalog.Agents.ContainsKey(id)).Select(id=>OverlayCatalog.Agents[id]))
            foreach (var move in profile.Major.Where(m=>allowedMoves.Contains(m.Key))) count[move.Key]=(profile.Name,move,0);
        var left=new Dictionary<(string owner,double t),(Entry entry,OverlayCatalog.Skill fallback,Dictionary<int,int> skills)>();
        foreach(var timeline in entries.Values)
        foreach(var entry in timeline.Values.Where(e=>e.Name.Length>0))
            if(ControlledAt(entry.Owner,entry.T) && entry.Early is { } early && !(entry.Name=="-AidAttack_Parry_Avatar_Multi" &&
                timeline.Values.Any(e=>e.Name=="@DefensiveAssistStart" && e.T<=entry.T && entry.T-e.T<10)))
                left[(entry.Owner,entry.T)]=(entry,early,new());
        foreach (var timeline in entries.Values)
        foreach (var entry in timeline.Values)
        {
            int id=entry.Hits.Where(p=>OverlayCatalog.Skills.TryGetValue(p.Key,out var candidate) && candidate.InputMode=="direct").OrderByDescending(k=>k.Value).Select(k=>k.Key).FirstOrDefault();
            if (ControlledAt(entry.Owner,entry.T) && OverlayCatalog.Skills.TryGetValue(id,out var skill))
            {
                var named=NamedAt(entry.Owner,entry.T) ?? entry;
                var key=(named.Owner,named.T);
                if(!left.TryGetValue(key,out var action))left[key]=action=(named,skill,new());
                foreach(var pair in entry.Hits.Where(p=>OverlayCatalog.Skills.TryGetValue(p.Key,out var s) && s.InputMode=="direct"))
                    action.skills[pair.Key]=action.skills.GetValueOrDefault(pair.Key)+pair.Value;
            }
            foreach (var move in entry.Hits.Keys.Where(id=>entry.Name!="@ConfigInputStart").Where(counterById.ContainsKey).SelectMany(id=>counterById[id]).DistinctBy(m=>m.Key))
            {
                // Internal gameplay notifications split hit attribution, not player activations.
                bool internalCallback=entry.Name.EndsWith("_BulletTypeDispatcher",StringComparison.Ordinal) || entry.Name.EndsWith("_ApplyMod",StringComparison.Ordinal);
                var activation=internalCallback
                    ? timeline.Values.LastOrDefault(e=>e.T<=entry.T && e.Early!=null) ?? entry : entry;
                int ultimatePhase=entry.Name.IndexOf("_ExQTE_",StringComparison.Ordinal);
                if(ultimatePhase>=0 && move.Icon=="Ultimate")
                {
                    string root=entry.Name[..(ultimatePhase+6)]; // alias_ExQTE
                    activation=timeline.Values.LastOrDefault(e=>e.Name==root && e.T<=entry.T) ?? activation;
                }
                if(move.Icon=="Ultimate")
                    activation=timeline.Values.LastOrDefault(e=>e.Name=="@UltimateStart" && e.T<=entry.T && entry.T-e.T<10) ?? activation;
                if(move.Key=="1551:Basic Attack: Celestial Light")
                {
                    // Pyrois's final Normal state continues the same EBA (1551007).
                    // The bullet dispatcher and trailing 1551006 hits are not new sequences.
                    if(entry.Hits.ContainsKey(1551007) && pyroisSequences.TryGetValue(entry.Owner,out var start)){activation=start;pyroisSequences.Remove(entry.Owner);}
                    else if(entry.Name=="Pyrois_EnhanceNormal03_BulletTypeDispatcher" && pyroisSequences.TryGetValue(entry.Owner,out start))activation=start;
                    else if(entry.Name=="Pyrois_Normal")pyroisSequences[entry.Owner]=activation;
                }
                if(!countedMoves.Add((move.Key,entry.Owner,activation.T)))continue;
                string agent = OverlayCatalog.Skills.GetValueOrDefault(move.Ids.FirstOrDefault())?.Agent ?? "";
                var old=count.GetValueOrDefault(move.Key,(agent,move,0));count[move.Key]=(old.agent,move,old.Item3+1);
            }
        }
        foreach(var hint in hints.Values)
        {
            var skill=OverlayCatalog.Skills[hint.skill];
            if(!ControlledAt(hint.owner,hint.t) || !entries.TryGetValue(hint.owner,out var timeline))continue;
            var named=NamedAt(hint.owner,hint.t);
            if(named==null)continue;
            var key=(named.Owner,named.T);
            if(skill.InputMode!="direct") { if(left.TryGetValue(key,out var provisional) && provisional.skills.Count==0 && !provisional.entry.Name.EndsWith("_QTE") && !provisional.entry.Name.EndsWith("_ExQTE") && !provisional.entry.Name.StartsWith("@"))left.Remove(key);continue; }
            if(!left.TryGetValue(key,out var action))left[key]=action=(named,skill,new());
            if(action.skills.Count==0)action.skills[hint.skill]=1;
        }
        foreach(var action in left.Values)
        {
            if(!ControlledAt(action.entry.Owner,action.entry.T))continue;
            if(action.entry.Name=="@SwitchStart" && entries[action.entry.Owner].Values.Any(e=>
                e.Early?.Icon=="Chain" && Math.Abs(e.T-action.entry.T)<.25))continue;
            if(action.entry.Name=="-AidAttack_Parry_Avatar_Multi" && entries[action.entry.Owner].Values.Any(e=>
                e.Name=="@DefensiveAssistStart" && e.T<=action.entry.T && action.entry.T-e.T<10))continue;
            if(action.entry.Name!="@UltimateStart" && action.fallback.Icon=="Ultimate" && entries[action.entry.Owner].Values.Any(e=>
                e.Name=="@UltimateStart" && e.T<=action.entry.T && action.entry.T-e.T<10))continue;
            int id=action.skills.OrderByDescending(p=>p.Value).Select(p=>p.Key).FirstOrDefault();
            var skill=OverlayCatalog.Skills.GetValueOrDefault(id) ?? action.fallback;
            if(action.entry.Name is "-AidAttack_Parry_Avatar_Multi" or "@DefensiveAssistStart")skill=action.fallback;
            else if(action.entry.Name is "@SwitchStart" or "@UltimateStart" || action.entry.Name.EndsWith("_QTE") || (action.fallback.Icon=="Ultimate" && action.entry.Name!="@UltimateStart"))skill=action.fallback;
            else if(skill.Name.StartsWith("Defensive Assist:",StringComparison.Ordinal))skill=skill with {Icon="DefensiveAssist"};
            else if(skill.Name.StartsWith("Evasive Assist:",StringComparison.Ordinal))skill=skill with {Icon="EvasiveAssist"};
            casts.Add((action.entry,skill.Agent,skill,id));
        }
        // Explicitly added counters can include nondamaging inputs such as an
        // assist. Count the same native activation once, with or without a hit.
        foreach(var key in extraCounters){
            var move=OverlayCatalog.AvailableCounters[key];
            foreach(var cast in casts.Where(c=>c.agent==OverlayCatalog.Agents.GetValueOrDefault(move.Ids[0]/1000)?.Name&&
                (move.Ids.Contains(c.id)||(c.id==0&&c.skill.Name==move.Name)))){
                if(!countedMoves.Add((key,cast.entry.Owner,cast.entry.T)))continue;
                var old=count.GetValueOrDefault(key,(cast.agent,move,0));count[key]=(old.agent,move,old.Item3+1);
            }
        }
        foreach (var pair in count.Values.Where(p=>p.n>0)) counters.Add(new(pair.move.Key,pair.agent,pair.move.Label,pair.n,null,null,0,pair.move.Icon));

        var procs = new Dictionary<string,(string label,string agent,string target,double t,string element)>();
        foreach (var hit in hits)
        {
            var tags=hit.Tags.Split('|');
            if (!tags.Contains("Buff") && !tags.Contains("Abloom")) continue;
            string label=Anomaly(tags);
            if (label.Length==0) continue;
            if (label=="Disorder" && hit.ForcedDisorder!=0)
            {
                // Native value 1 is Polarity (shared by Nangong Yu and Yanagi).
                // Other forced modes are not ordinary elemental reactions; do not invent a pair.
                if (hit.ForcedDisorder!=1) continue;
                label="Polarity Disorder";
            }
            bool dot=label is "Burn" or "Shock" or "Corruption" or "Windswept";
            var anchor=anchors.Values.Where(a=>a.Target==hit.Target && a.T<=hit.T+.02 && hit.T-a.T<=.25).OrderByDescending(a=>a.T).FirstOrDefault();
            if (dot && anchor==null) continue; // never reinterpret every DoT tick as another proc
            bool extra=label is "Abloom" or "Luminize" or "Disorder" or "Polarity Disorder";
            string key=anchor!=null && !extra ? hit.Target+":"+anchor.T.ToString("R",CultureInfo.InvariantCulture) : "result:"+hit.Sequence;
            // Vortex and its base anomaly belong to the same native trigger. Vortex wins that slot.
            if (procs.TryGetValue(key,out var old) && old.label=="Vortex") continue;
            if (!procs.ContainsKey(key) || label=="Vortex") procs[key]=(label,hit.Agent,hit.Target,hit.T,label=="Disorder"?DisorderPair(hit):hit.Element);
        }
        // Some captures emit separate attachments within the same frame for the transformed base proc.
        var resolved=procs.Values.Where(p=>p.label is not ("Burn" or "Shock" or "Corruption" or "Windswept" or "Shatter" or "Assault") || !procs.Values.Any(v=>v.label=="Vortex" && v.target==p.target && Math.Abs(v.t-p.t)<=.05)).ToList();
        foreach (var group in resolved.Where(p=>p.label!="Disorder" || !p.element.Contains('?')).GroupBy(p=>(label:p.label, element:p.label is "Vortex" or "Disorder" or "Abloom" or "Luminize"?p.element:"")).OrderBy(p=>p.Key.label).ThenBy(p=>p.Key.element))
            counters.Add(new("anomaly:"+group.Key.label+":"+group.Key.element,"",group.Key.label,group.Count(),null,null,0,group.Key.label is "Vortex" or "Disorder" or "Abloom" or "Luminize" && group.Key.element.Length>0 ? group.Key.label+":"+group.Key.element : group.Key.label=="Polarity Disorder"?"Polarity":group.Key.label));
    }
    static bool KnownElement(string element) => element is "Physical" or "Fire" or "Ice" or "Electric" or "Wind" or "Ether";
    static bool DisorderElement(string element) => KnownElement(element) && element!="Wind";
    string DisorderPair(HitRow disorder)
    {
        // Wind participates in Vortex, not ordinary two-element Disorder.
        string outgoing=DisorderElement(disorder.Element)?disorder.Element:"?";
        if(outgoing=="?")return "?/?";
        // Only another native anomaly proc on this target in the same reaction window can
        // supply the second element. Ordinary hits, other enemies and forced Disorder do not.
        var incoming=hits.Where(h=>h.Target==disorder.Target && Math.Abs(h.T-disorder.T)<=.05 && DisorderElement(h.Element) && h.Element!=outgoing)
            .Where(h=> {var tags=h.Tags.Split('|');var kind=Anomaly(tags);return tags.Contains("Buff") && kind is "Burn" or "Shock" or "Corruption" or "Windswept" or "Shatter" or "Assault" or "Frostburn";})
            .Where(h=>anchors.Values.Any(a=>a.Target==h.Target && Math.Abs(a.T-h.T)<=.03))
            .Select(h=>h.Element).Distinct().ToList();
        if(incoming.Count!=1)return outgoing+"/?";
        // A counter represents the unordered element pair, regardless of which anomaly came first.
        string[] order={"Physical","Fire","Ice","Electric","Ether"};
        return Array.IndexOf(order,outgoing)<Array.IndexOf(order,incoming[0])
            ? outgoing+"/"+incoming[0] : incoming[0]+"/"+outgoing;
    }
    static string Anomaly(string[] tags)
    {
        if (tags.Contains("Disorder")) return "Disorder";
        if (tags.Contains("Abloom")) return "Abloom";
        // Alice's passive repeats physical anomaly damage without inflicting another Assault.
        // Battle 49's native results distinguish these ticks with both extra-attack tags.
        if (tags.Contains("Strike") && tags.Contains("Alice_TriggerBuffAttack") && tags.Contains("ExtraElementAbnormalAttack")) return "";
        foreach (var (tag,name) in new[]{("Catalysis","Vortex"),("Luminize","Luminize"),("Burn","Burn"),("Ignite","Burn"),("Electric","Shock"),("Overload","Shock"),("Erosion","Corruption"),("Chaos","Corruption"),("Wind","Windswept"),("Strike","Assault"),("Frozen","Shatter"),("Frostbite","Shatter"),("Frost","Frostburn"),("Disorder","Disorder")})
            if(tags.Contains(tag))return name;
        return "";
    }
    static OverlayCatalog.Skill EarlyInput(string name)
    {
        string code=OverlayCatalog.AnimatorAliases.Keys.Where(k=>name.StartsWith(k+"_",StringComparison.Ordinal)).OrderByDescending(k=>k.Length).FirstOrDefault();
        if(code==null || !OverlayCatalog.Agents.TryGetValue(OverlayCatalog.AnimatorAliases[code],out var profile))return null;
        string suffix=name[(code.Length+1)..];
        string icon=suffix switch { "Normal"=>"Normal", "ExSp"=>"EX", "ExSp02" when code=="Pheony"=>"EX", "ExSp_Enhance" when code=="Pheony"=>"Special", "Sp"=>"Special", "QTE"=>"Chain", "ExQTE"=>"Ultimate", _ when suffix.StartsWith("ExQTE_",StringComparison.Ordinal)=>"Ultimate", "ChainAttack"=>code=="Yuzuha"?"":"Chain", "Evade"=>"Dodge", "AssaultAid"=>"Normal", "BeHitAid"=>"Switch", "Rush" or "Counter"=>"Normal", "Burst" or "Burst_Ex" when code=="RemielleOrigin"=>"Normal", "Brust" when code=="Pheony"=>"Normal", _=>"" };
        bool requiredHold=(code=="Pheony" && suffix=="Brust") || (code=="RemielleOrigin" && suffix is "Burst" or "Burst_Ex");
        return icon.Length==0?null:new("",icon,profile.Name,requiredHold,"direct");
    }
    public static string InputLabel(string icon) => icon switch {
        "Normal" or "Hold" => "Basic Attack", "EX" => "EX Special Attack", "Special" => "Special Attack",
        "Ultimate" => "Ultimate", "Chain" => "Chain Attack", "Switch" => "Switch",
        "DefensiveAssist" => "Defensive Assist", "EvasiveAssist" => "Evasive Assist", "Dash" => "Dash", "Dodge" => "Dodge", _ => "" };
    public List<OverlayFeed.Row> Actions(Func<double,double> map,double now,int maxRows=4,double historySeconds=3)
    {
        Rebuild();
        var rows = new List<OverlayFeed.Row>();
        string owner = null, previousInput = null; bool previousHeld = false; double last = double.NegativeInfinity;
        foreach (var c in casts.OrderBy(c=>c.entry.T))
        {
            double time = map(c.entry.T);
            string input = InputLabel(c.skill.Icon);
            bool repeat = input.Length > 0 && input == previousInput && c.skill.Hold == previousHeld && c.entry.Owner == owner && time-last < 3;
            if (repeat && rows.Count > 0)
            {
                var row = rows[^1];
                rows[^1] = row with { Stacks = (row.Stacks ?? 1)+1, Age = Math.Max(0,now-time) };
            }
            else rows.Add(new OverlayFeed.Row("cast:"+c.entry.Owner+":"+c.entry.T.ToString("R",CultureInfo.InvariantCulture),
                c.agent,InputLabel(c.skill.Icon),1,null,null,Math.Max(0,now-time),c.skill.Icon,c.skill.Hold));
            owner=c.entry.Owner; previousInput=input; previousHeld=c.skill.Hold; last=time;
        }
        return rows.Where(r=>r.Age<historySeconds && r.Label.Length>0).Reverse().Take(Math.Clamp(maxRows,1,20)).ToList();
    }
    public List<OverlayFeed.Row> Effects(Func<double,double> map,double now,Func<string,string> holder) { Rebuild(); return counters.ToList(); }
    public object Evidence()
    {
        Rebuild();
        return entries.Values.SelectMany(t=>t.Values).Where(e=>e.Hits.Keys.Any(OverlayCatalog.MajorById.ContainsKey)).Select(e=>new { owner=e.Owner,capture=e.T,name=e.Name,skills=e.Hits }).ToList();
    }
}

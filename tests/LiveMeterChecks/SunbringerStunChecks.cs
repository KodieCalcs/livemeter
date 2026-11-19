using System.Text.Json;
namespace LiveMeter;
static class SunbringerStunChecks {
 public static void Run() {
  var engine=new Engine();
  engine.Feed("1\t1000\ta\tb\t15\t0\t0\t0\tPlayer_Effect\tPlayer_AttackProperty");
  foreach(var (name,damage) in new[]{("Sunbringer",50),("Lindverne",100),("CampusLead",30)})engine.Feed($"2\t2000\ta\tb\t{damage}\t0\t1\t2\t{name}_Normal\t{name}_AttackProperty");
  var rows=engine.Damage().rows;
  if(rows.Count(r=>r.Name!="Team"&&r.Damage>0)!=1 || rows.Single(r=>r.Name=="Sunbringer").Damage!=195 || engine.Team.Damage!=195 || engine.Agents.ContainsKey("Lindverne") || engine.Agents.ContainsKey("CampusLead"))throw new Exception("Sunbringer forms split or lose damage");
  if(ReportData.AgentIdByName("Lindverne")!=1601||ReportData.AgentIdByName("CampusLead")!=1601||Names.Canonical("LindverneOther")!="LindverneOther")throw new Exception("Sunbringer alias scope");
  var folder=Path.Combine(Path.GetTempPath(),"sunbringer-report-"+Guid.NewGuid());Directory.CreateDirectory(folder);
  try {
   File.WriteAllText(Path.Combine(folder,"combat-log.json"),JsonSerializer.Serialize(new{
    durationSeconds=10,startingStats=new[]{new{member="Sunbringer"},new{member="CampusLead"},new{member="Lindverne"}},
    hits=new{columns=new[]{"time_s","attacker","target","damage","daze","ability"},rows=new object[][]{new object[]{1,"Sunbringer","Boss",50,1,"Sunbringer_Normal"},new object[]{2,"Lindverne","Boss",100,2,"Lindverne_Normal"},new object[]{3,"CampusLead","Boss",30,3,"CampusLead_Normal"}}}}));
   var report=ReportData.Load(folder,"Settled");
   if(report.Members.Count!=1 || report.Members[0].Name!="Sunbringer" || report.TotalDamage!=180 || report.Members[0].Damage!=180 || report.Members[0].Daze!=6 || report.Skills.Any(s=>s.Agent!="Sunbringer"))throw new Exception("Settled report forms split");
   var chart=report.DamageTimeline();double width=chart[1].time-chart[0].time;
   if(chart.Length!=20||Math.Abs(chart.Sum(p=>p.dps*width)-180)>.001)throw new Exception("Report timeline loses damage or uses a different duration");
   File.Delete(Path.Combine(folder,"combat-log.json"));
   File.WriteAllText(Path.Combine(folder,"damage-live-forms.tsv"),"1\t1000\ta\tb\t100\t0\t1\t2\tLindverne_Normal\tLindverne_AttackProperty\n2\t2000\ta\tb\t30\t0\t1\t2\tCampusLead_Normal\tCampusLead_AttackProperty\n");
   report=ReportData.Load(folder,"Unsettled");
   if(report.Members.Count!=1||report.Members[0].Name!="Sunbringer"||report.TotalDamage!=130)throw new Exception("Unsettled report forms split");
  } finally{Directory.Delete(folder,true);}
  Console.WriteLine("PASS Sunbringer/CampusLead/Lindverne merge in live, settled and unsettled stats; total damage and skill evidence preserved");
  var stun=new Engine();stun.Clock("0\t1\tupdate\t0");stun.Clock("10000\t1\tupdate\t10");
  stun.Feed("1\t1000\ta\tb\t100\t0\t0\t0\tSunbringer_Normal\tSunbringer_AttackProperty");
  stun.Feed("2\t10000\ta\tb\t100\t0\t0\t0\tSunbringer_Normal\tSunbringer_AttackProperty");
  void State(int ms,string kind,string instance,string holder)=>stun.State($"{ms}\t{kind}\t{instance}\t{holder}\t\t\t\t1\t0\t\t\tStunBuffModifier");
  State(2000,"modA","a","boss");State(2500,"modA","a","boss");State(3000,"modA","b","boss");State(4000,"modD","a","boss");State(4500,"modA","other","boss2");State(5000,"modD","b","boss");State(5020,"modA","c","boss");State(6000,"modD","c","boss");State(8000,"modD","other","boss2");State(9000,"modA","d","boss");
  var windows=stun.StunTimeline();
  if(windows.Count!=2||windows[0]!=(1d,7d)||windows[1]!=(8d,9d))throw new Exception("Native stun windows: duplicate attach, multiple instances, refresh, union or open-end clipping");
  stun.Reset();if(stun.StunTimeline().Count!=0)throw new Exception("Stun windows survive reset");
  Console.WriteLine("PASS native stun modifier windows: combat-clock alignment, duplicate/multi-instance handling, refresh, multi-enemy union, open-end clipping and reset");
  var hud=new CombatHud();hud.Event("elapsed_ms\towner\ttrigger\tname");
  hud.Event("1000\ta\t1\tSunbringer_ExQTE");
  hud.Hit("Sunbringer","a","boss","",1601111,"",1.1,"ult1");hud.Hit("Sunbringer","a","boss","",1601111,"",1.2,"ult2");
  hud.Event("2000\ta\t1\tSunbringer_ExQTE_2");hud.Hit("Sunbringer","a","boss","",1601011,"",2.1,"wish");
  hud.Event("3000\ta\t0\tSunbringer_ExSp");hud.Hit("Sunbringer","a","boss","",1601107,"",3.1,"ex1");hud.Hit("Sunbringer","a","boss","",1601107,"",3.2,"ex2");
  hud.Event("3100\ta\t0\tSunbringer_ApplyMod");hud.Hit("Sunbringer","a","boss","",1601107,"",3.3,"callback");
  hud.Event("4000\ta\t0\tLindverne_ExSp");hud.Hit("Sunbringer","a","boss","",1601107,"",4.1,"newex");
  var counters=hud.Effects(t=>t,5,_=>"").Where(r=>r.Agent=="Sunbringer").ToList();
  int Count(int id)=>counters.Single(r=>r.Key==OverlayCatalog.MajorById[id].Key).Stacks??0;
  if(counters.Count!=3||Count(1601111)!=1||Count(1601011)!=1||Count(1601107)!=2)throw new Exception("Sunbringer right-pane counters missing or inflated by multi-hit callbacks");
  Console.WriteLine("PASS Sunbringer right-pane wiki-selected major counters, both Ultimates, form alias, multi-hit and internal-callback deduplication");
 }
}
